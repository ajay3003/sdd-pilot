using BirkNext.Api.Models.Admin;
using BirkNext.Api.Services.ImplementationTraceability;
using BirkNext.Api.Services.SourceControl;
using Microsoft.AspNetCore.Mvc;

namespace BirkNext.Api.Controllers;

[ApiController]
[Route("api/implementation-traceability")]
public class ImplementationTraceabilityController : ControllerBase
{
    private readonly IImplementationEvidenceProvider _provider;
    private readonly AzureDevOpsConnectionTester _tester;
    private readonly ISourceControlConnections _connections;
    private readonly bool _usingMock;
    private readonly ILogger<ImplementationTraceabilityController> _logger;

    public ImplementationTraceabilityController(
        IImplementationEvidenceProvider provider,
        AzureDevOpsConnectionTester tester,
        ISourceControlConnections connections,
        ILogger<ImplementationTraceabilityController> logger)
    {
        _provider   = provider;
        _tester     = tester;
        _connections = connections;
        _usingMock  = provider is MockImplementationEvidenceProvider;
        _logger     = logger;
    }

    [HttpGet("status")]
    public IActionResult GetStatus()
    {
        // 2026-12-15: the shared connection (System Settings › Azure DevOps › Connection). Configured only with a connection, a readable token and a
        // project; a connection without a project says what is missing — never a pass.
        var resolution = _connections.Resolve();
        var configured = resolution.Configured && _provider is AzureDevOpsImplementationEvidenceProvider;
        var response = new ProviderStatusResponse
        {
            Configured = configured,
            UsingMock  = _usingMock,
            Message    = _usingMock
                ? "Developer demo evidence (AzureDevOps:DemoEvidence) — not this project's change provenance. Azure DevOps is not configured."
                : !configured
                ? resolution.ConnectionName is null ? NotConfiguredImplementationEvidenceProvider.Message : $"Azure DevOps is not configured for this project. {resolution.Reason}"
                : $"Azure DevOps is configured: {resolution.Access!.Organization} / {resolution.Access.Project} (System Settings › Azure DevOps › Connection).",
        };
        return Ok(response);
    }

    [HttpPost("fetch")]
    public async Task<IActionResult> Fetch(
        [FromBody] FetchEvidenceRequest request,
        CancellationToken ct)
    {
        var correlationId = HttpContext.Request.Headers["X-Correlation-Id"].FirstOrDefault() ?? "unknown";
        _logger.LogInformation(
            "Implementation traceability fetch requested. WorkItemIds: [{WorkItemIds}] CorrelationId: {CorrelationId}",
            string.Join(", ", request.WorkItemIds),
            correlationId);

        try
        {
            var report = await _provider.FetchAsync(
                request.WorkItemIds,
                request.RepositoryId,
                request.Branch,
                ct);

            return Ok(report);
        }
        catch (OperationCanceledException)
        {
            return StatusCode(499);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Implementation traceability fetch failed. CorrelationId: {CorrelationId}",
                correlationId);

            return StatusCode(500, new
            {
                message = "Failed to retrieve implementation evidence. Please try again.",
                correlationId,
            });
        }
    }

    [HttpPost("test-connection")]
    public async Task<IActionResult> TestConnection(CancellationToken ct)
    {
        _logger.LogInformation("Azure DevOps connection test requested");
        try
        {
            var result = await _tester.TestAsync(ct);
            return Ok(result);
        }
        catch (OperationCanceledException)
        {
            return StatusCode(499);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Azure DevOps connection test failed unexpectedly");
            return StatusCode(500, new AzureDevOpsConnectionTestResult
            {
                OverallSuccess = false,
                ErrorMessage   = "Connection test failed unexpectedly. Check the backend logs.",
                Checks         = [],
            });
        }
    }
}
