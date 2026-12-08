using System.Runtime.CompilerServices;

namespace BirkNext.Api.Tests.TestInfrastructure;

/// <summary>
/// 2026-12-08 (full backend run: five in-process host tests hit HttpClient's 100 s timeout at 2–3 minutes each, and all passed alone):
/// many test classes start ASP.NET hosts in parallel, and test helpers poll with blocking waits, so the thread pool grows one thread at a
/// time while requests queue. A higher minimum lets the pool start enough threads at once. Test process only; the product is unchanged.
/// </summary>
internal static class ThreadPoolHeadroom
{
    [ModuleInitializer]
    internal static void Raise()
    {
        ThreadPool.GetMinThreads(out var workers, out var io);
        var wanted = Math.Max(workers, Environment.ProcessorCount * 8);
        ThreadPool.SetMinThreads(wanted, Math.Max(io, wanted));
    }
}
