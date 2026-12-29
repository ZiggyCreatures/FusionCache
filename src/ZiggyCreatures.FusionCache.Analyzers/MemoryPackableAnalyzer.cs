using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ZiggyCreatures.Caching.Fusion.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MemoryPackableAnalyzer : DiagnosticAnalyzer
{
	public const string DiagnosticId = "FC0001";
	private static readonly DiagnosticDescriptor Rule = new(
		DiagnosticId,
		"Review MemoryPack serialization for cached type",
		"Type '{0}' has no [MemoryPackable] attribute; add it or provide a MemoryPack formatter",
		"Serialization",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true,
		description: "MemoryPack requires generated serialization or a formatter for managed custom types used as cache values.");

	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

	public override void Initialize(AnalysisContext context)
	{
		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
		context.EnableConcurrentExecution();
		context.RegisterCompilationStartAction(start =>
		{
			var attribute = start.Compilation.GetTypeByMetadataName("MemoryPack.MemoryPackableAttribute");
			if (attribute is null)
				return;
			start.RegisterOperationAction(operation => AnalyzeInvocation(operation, attribute), OperationKind.Invocation);
		});
	}

	private static void AnalyzeInvocation(OperationAnalysisContext context, INamedTypeSymbol attribute)
	{
		var options = context.Options.AnalyzerConfigOptionsProvider.GetOptions(context.Operation.Syntax.SyntaxTree);
		if (!options.TryGetValue("fusioncache_serializer", out var serializer) || !string.Equals(serializer, "memorypack", StringComparison.OrdinalIgnoreCase))
			return;
		var invocation = (IInvocationOperation)context.Operation;
		var method = invocation.TargetMethod;
		var owner = (method.ReducedFrom ?? method).ContainingType;
		if (owner.ContainingAssembly.Identity.Name != "ZiggyCreatures.FusionCache" || owner.ContainingNamespace.ToDisplayString() != "ZiggyCreatures.Caching.Fusion" ||
			(owner.Name != "IFusionCache" && owner.Name != "FusionCache" && owner.Name != "FusionCacheExtMethods"))
			return;
		if (method.Name != "Set" && method.Name != "SetAsync" && method.Name != "GetOrSet" && method.Name != "GetOrSetAsync" &&
			method.Name != "GetOrDefault" && method.Name != "GetOrDefaultAsync" && method.Name != "TryGet" && method.Name != "TryGetAsync")
			return;
		if (method.TypeArguments.Length != 1)
			return;
		var type = FindMissingAttribute(method.TypeArguments[0], attribute);
		if (type is not null)
			context.ReportDiagnostic(Diagnostic.Create(Rule, invocation.Syntax.GetLocation(), type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
	}

	private static ITypeSymbol? FindMissingAttribute(ITypeSymbol type, INamedTypeSymbol attribute)
	{
		if (type.TypeKind == TypeKind.Error || type is ITypeParameterSymbol || type.IsUnmanagedType || type.SpecialType == SpecialType.System_String)
			return null;
		if (type is IArrayTypeSymbol array)
			return FindMissingAttribute(array.ElementType, attribute);
		if (type is not INamedTypeSymbol named)
			return null;
		foreach (var item in named.GetAttributes())
		{
			if (SymbolEqualityComparer.Default.Equals(item.AttributeClass, attribute))
				return null;
		}
		foreach (var contract in named.AllInterfaces)
		{
			if (contract.Name == "IMemoryPackable" && contract.Arity == 1 && contract.ContainingNamespace.ToDisplayString() == "MemoryPack")
				return null;
		}
		if (IsBuiltInContainer(named))
		{
			foreach (var argument in named.TypeArguments)
			{
				var missing = FindMissingAttribute(argument, attribute);
				if (missing is not null)
					return missing;
			}
			return null;
		}
		// External types may have formatters registered by their owning library.
		if (named.DeclaringSyntaxReferences.IsEmpty || named.IsAnonymousType || named.TypeKind == TypeKind.Interface)
			return null;
		return named;
	}

	private static bool IsBuiltInContainer(INamedTypeSymbol type)
	{
		var ns = type.ContainingNamespace.ToDisplayString();
		var assembly = type.ContainingAssembly.Identity.Name;
		if (assembly != "System.Private.CoreLib" && assembly != "mscorlib" && !assembly.StartsWith("System.", StringComparison.Ordinal))
			return false;
		if (ns == "System")
			return type.Name == "Nullable" || type.Name == "Memory" || type.Name == "ReadOnlyMemory" || type.Name == "ArraySegment" || type.Name == "Lazy" || type.Name == "Tuple" || type.Name == "ValueTuple";
		if (ns == "System.Collections.Generic")
			return type.Name is "KeyValuePair" or "List" or "LinkedList" or "Queue" or "Stack" or "HashSet" or "SortedSet" or "PriorityQueue" or
				"Dictionary" or "SortedList" or "SortedDictionary" or "IEnumerable" or "ICollection" or "IList" or "IReadOnlyCollection" or "IReadOnlyList" or "ISet" or "IDictionary" or "IReadOnlyDictionary";
		if (ns == "System.Collections.Concurrent")
			return type.Name is "ConcurrentBag" or "ConcurrentQueue" or "ConcurrentStack" or "ConcurrentDictionary" or "BlockingCollection";
		if (ns == "System.Collections.Immutable")
			return type.Name is "ImmutableArray" or "ImmutableList" or "ImmutableHashSet" or "ImmutableSortedSet" or "ImmutableDictionary" or "ImmutableSortedDictionary" or
				"ImmutableQueue" or "ImmutableStack" or "IImmutableList" or "IImmutableSet" or "IImmutableDictionary" or "IImmutableQueue" or "IImmutableStack";
		if (ns == "System.Collections.ObjectModel")
			return type.Name is "Collection" or "ReadOnlyCollection" or "ObservableCollection" or "ReadOnlyObservableCollection" or "ReadOnlyDictionary";
		return (ns == "System.Buffers" && type.Name == "ReadOnlySequence") || (ns == "System.Linq" && (type.Name == "ILookup" || type.Name == "IGrouping"));
	}
}
