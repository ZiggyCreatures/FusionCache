using System.Collections.Immutable;
using MemoryPack;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;
using ZiggyCreatures.Caching.Fusion;
using ZiggyCreatures.Caching.Fusion.Analyzers;

namespace FusionCacheAnalyzerTests;

public class MemoryPackableAnalyzerTests
{
	[Theory]
	[InlineData("cache.Set(\"key\", new Model())", "class Model { }", "Model")]
	[InlineData("cache.SetAsync(\"key\", new Model())", "class Model { }", "Model")]
	[InlineData("cache.GetOrDefault<Model>(\"key\")", "class Model { }", "Model")]
	[InlineData("cache.GetOrDefaultAsync<Model>(\"key\")", "class Model { }", "Model")]
	[InlineData("cache.TryGet<Model>(\"key\")", "class Model { }", "Model")]
	[InlineData("cache.TryGetAsync<Model>(\"key\")", "class Model { }", "Model")]
	[InlineData("cache.GetOrSet<Model>(\"key\", _ => new Model())", "class Model { }", "Model")]
	[InlineData("cache.GetOrSetAsync<Model>(\"key\", _ => Task.FromResult(new Model()))", "class Model { }", "Model")]
	[InlineData("cache.Set(\"key\", new List<Model>())", "class Model { }", "Model")]
	[InlineData("cache.Set(\"key\", new Dictionary<string, Model[]>())", "class Model { }", "Model")]
	[InlineData("cache.Set(\"key\", new Model[0])", "class Model { }", "Model")]
	[InlineData("cache.Set<Model?>(\"key\", null)", "struct Model { public string Name; }", "Model")]
	[InlineData("cache.Set(\"key\", new Model())", "record Model;", "Model")]
	[InlineData("cache.Set(\"key\", new Model())", "[MemoryPackable] partial class Model { }", null)]
	[InlineData("cache.Set(\"key\", new List<Model>())", "[MemoryPackable] partial class Model { }", null)]
	[InlineData("cache.Set(\"key\", new Model())", "struct Model { public int X; }", null)]
	[InlineData("cache.Set(\"key\", new List<int>())", "", null)]
	[InlineData("cache.Set(\"key\", new int[0])", "", null)]
	[InlineData("cache.Set(\"key\", 42)", "", null)]
	[InlineData("cache.Set(\"key\", \"value\")", "", null)]
	[InlineData("cache.Set(\"key\", new Uri(\"https://example.com\"))", "", null)]
	[InlineData("cache.Set<T>(\"key\", default!)", "", null)]
	[InlineData("cache.Set(\"key\", new { Name = \"value\" })", "", null)]
	[InlineData("cache.Set(\"key\", Model.First)", "enum Model { First }", null)]
	[InlineData("cache.Set(\"key\", new Model())", "class Model : Base { } [MemoryPackable] partial class Base { }", "Model")]
	[InlineData("cache.Set(\"key\", (Model)null!)", "interface Model { }", null)]
	[InlineData("cache.Set(\"key\", EqualityComparer<Model>.Default)", "class Model { }", null)]
	public async Task ChecksCacheValueTypes(string call, string declarations, string? missing)
	{
		var source = Source(call, declarations);
		var diagnostics = await Analyze(source, "memorypack");
		if (missing is null)
		{
			Assert.Empty(diagnostics);
			return;
		}
		var diagnostic = Assert.Single(diagnostics);
		Assert.Equal("FC0001", diagnostic.Id);
		Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
		Assert.Contains("'" + missing + "'", diagnostic.GetMessage());
		Assert.Equal(call, source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("systemtextjson")]
	public async Task DoesNotInferSerializerFromReferences(string? serializer)
	{
		Assert.Empty(await Analyze(Source("cache.Set(\"key\", new Model())", "class Model { }"), serializer));
	}

	[Fact]
	public async Task DoesNotAnalyzeUnrelatedMethods()
	{
		var source = Source("new OtherCache().Set(new Model())", "class Model { } class OtherCache { public void Set<T>(T value) { } }");
		Assert.Empty(await Analyze(source, "memorypack"));
	}

	[Fact]
	public async Task RecognizesQualifiedAttributes()
	{
		Assert.Empty(await Analyze(Source("cache.Set(\"key\", new Model())", "[global::MemoryPack.MemoryPackable] partial class Model { }"), "MEMORYPACK"));
	}

	[Fact]
	public async Task RecognizesAttributeAliases()
	{
		var source = "using MP = MemoryPack.MemoryPackableAttribute; " + Source("cache.Set(\"key\", new Model())", "[MP] partial class Model { }");
		Assert.Empty(await Analyze(source, "memorypack"));
	}

	[Fact]
	public async Task HonorsDiagnosticSuppression()
	{
		Assert.Empty(await Analyze("#pragma warning disable FC0001\n" + Source("cache.Set(\"key\", new Model())", "class Model { }"), "memorypack"));
	}

	[Fact]
	public async Task SkipsGeneratedCode()
	{
		Assert.Empty(await Analyze(Source("cache.Set(\"key\", new Model())", "class Model { }"), "memorypack", path: "Example.g.cs"));
	}

	[Fact]
	public async Task DoesNotRequireAMemoryPackReference()
	{
		var source = Source("cache.Set(\"key\", new Model())", "class Model { }").Replace("using MemoryPack;", "");
		Assert.Empty(await Analyze(source, "memorypack", includeMemoryPack: false));
	}

	private static string Source(string call, string declarations) =>
		"using System; using System.Collections.Generic; using System.Threading.Tasks; using MemoryPack; using ZiggyCreatures.Caching.Fusion; " +
		"class Example { void Run<T>(IFusionCache cache) { " + call + "; } } " + declarations;

	private static async Task<ImmutableArray<Diagnostic>> Analyze(string source, string? serializer, string path = "Example.cs", bool includeMemoryPack = true)
	{
		var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
			.Append(typeof(IFusionCache).Assembly.Location).Append(typeof(MemoryPackableAttribute).Assembly.Location)
			.Distinct().Where(file => includeMemoryPack || !Path.GetFileName(file).StartsWith("MemoryPack", StringComparison.Ordinal))
			.Select(file => MetadataReference.CreateFromFile(file));
		var tree = CSharpSyntaxTree.ParseText(source, path: path);
		var compilation = CSharpCompilation.Create("Consumer", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
		Assert.Empty(compilation.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error));
		var options = new AnalyzerOptions(ImmutableArray<AdditionalText>.Empty, new ConfigProvider(serializer));
		return await compilation.WithAnalyzers([new MemoryPackableAnalyzer()], options).GetAnalyzerDiagnosticsAsync();
	}

	private sealed class ConfigProvider(string? serializer) : AnalyzerConfigOptionsProvider
	{
		private readonly AnalyzerConfigOptions _options = new Config(serializer);
		public override AnalyzerConfigOptions GlobalOptions => _options;
		public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;
		public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
	}

	private sealed class Config(string? serializer) : AnalyzerConfigOptions
	{
		public override bool TryGetValue(string key, out string value)
		{
			value = serializer!;
			return key == "fusioncache_serializer" && serializer is not null;
		}
	}
}
