using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

namespace ZiggyCreatures.Caching.Fusion.Benchmarks;

/// <summary>
/// Default job, in process, with allocation tracking. Allocated bytes are measured process-wide,
/// so background work that FusionCache starts during an operation is counted when it finishes before the measurement ends.
/// </summary>
internal sealed class InProcessMemoryConfig : ManualConfig
{
	public InProcessMemoryConfig()
	{
		AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance));
		AddDiagnoser(MemoryDiagnoser.Default);
	}
}
