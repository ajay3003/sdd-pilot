using System.Runtime.CompilerServices;
using Bunit;

namespace BirkNext.Web.Tests.TestInfrastructure;

/// <summary>
/// 2026-12-13: the time a bUnit wait (WaitForAssertion, WaitForElement, WaitForState) may take before it fails, for every test in this assembly.
/// bUnit's default is 1 second. The waits that failed in full runs (API Quality Review pre-run/workflow/landing, Frontend Quality Review engines,
/// Delivery reporting) reached their state in 5–100 ms on a warm, quiet host, and failed only when the whole run (24 test classes in parallel,
/// plus other builds on the machine) kept the renderer from running even its first check within the second: «Check count: 0». A wait still
/// ends as soon as its state is reached, and a state that is never reached still fails, so no assertion is weaker; only a busy host no longer
/// decides the result. Real causes found on the way were fixed where they were (the AQR refresh render storm, a Task polled through renders,
/// an element clicked outside the dispatcher), not with this budget.
/// </summary>
internal static class WaitBudget
{
    public static readonly TimeSpan Default = TimeSpan.FromSeconds(10);

    [ModuleInitializer]
    internal static void Apply() => BunitContext.DefaultWaitTimeout = Default;
}
