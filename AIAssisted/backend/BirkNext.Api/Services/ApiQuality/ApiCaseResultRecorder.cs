using BirkNext.TestPlanning;

namespace BirkNext.Api.Services.ApiQuality;

/// <summary>2026-12-11 (Kode 6/7 → API Quality Review): writes an API case run's Passed or Failed back to its testplan case.</summary>
public interface IApiCaseResultRecorder
{
    /// <summary>True when the result was written to the case in the plan's current round.</summary>
    Task<bool> RecordAsync(Guid planId, ApiCaseRunResult run, CancellationToken ct);
}

/// <summary>The run service is a singleton; the testplan service is scoped, so each write gets its own scope. A failed write never fails the run.</summary>
public sealed class ApiCaseResultRecorder(IServiceScopeFactory scopes, ILogger<ApiCaseResultRecorder> logger) : IApiCaseResultRecorder
{
    public async Task<bool> RecordAsync(Guid planId, ApiCaseRunResult run, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<BirkNext.Api.Services.TestPlanning.TestPlanSuggestionService>().RecordApiCaseRunAsync(planId, run, ct);
        }
        catch (Exception e) when (e is InvalidOperationException or Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            logger.LogWarning("The API case result could not be written to its testplan: {Reason}", e.GetType().Name);
            return false;
        }
    }
}
