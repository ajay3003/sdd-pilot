using Xunit;

namespace BirkNext.Api.Tests.TestInfrastructure;

/// <summary>What an <see cref="EnvironmentFactAttribute"/> variable must name for the test to run.</summary>
public enum EnvironmentFactTarget { Value, File, Directory }

/// <summary>
/// A fact that needs a resource named by an environment variable (a real archive, a translation bundle, a server). Without it the test is
/// reported as SKIPPED with the reason, never as passed (2026-12-02 closure: such tests used to return early and count as passed).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class EnvironmentFactAttribute : FactAttribute
{
    public EnvironmentFactAttribute(string variable, EnvironmentFactTarget target = EnvironmentFactTarget.Value, string? needs = null, [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null, [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1) : base(sourceFilePath, sourceLineNumber)
    {
        if (!IsAvailable(variable, target))
            Skip = $"Needs {variable}{(needs is null ? "" : $" ({needs})")}: not set{(target == EnvironmentFactTarget.Value ? "" : $" to an existing {target.ToString().ToLowerInvariant()}")} in this run.";
    }

    public static bool IsAvailable(string variable, EnvironmentFactTarget target = EnvironmentFactTarget.Value)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(value)) return false;
        return target switch { EnvironmentFactTarget.File => System.IO.File.Exists(value), EnvironmentFactTarget.Directory => System.IO.Directory.Exists(value), _ => true };
    }
}
