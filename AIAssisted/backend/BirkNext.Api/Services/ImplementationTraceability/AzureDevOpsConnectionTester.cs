using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BirkNext.Api.Models.Admin;
using BirkNext.Api.Services.SourceControl;
using Microsoft.Extensions.Logging;

namespace BirkNext.Api.Services.ImplementationTraceability;

/// <summary>
/// «Check project and repository» (System Settings › Azure DevOps › Connection › Work items and code): reads the organization's projects, then the
/// project and the default repository through the shared connection. GET only; the token stays in the Authorization header and is never logged.
/// </summary>
public sealed class AzureDevOpsConnectionTester
{
    private readonly HttpClient _http;
    private readonly ISourceControlConnections _connections;
    private readonly ILogger<AzureDevOpsConnectionTester> _logger;
    private SourceControlAccess _access = null!;

    public AzureDevOpsConnectionTester(
        HttpClient http,
        ISourceControlConnections connections,
        ILogger<AzureDevOpsConnectionTester> logger)
    {
        _http        = http;
        _connections = connections;
        _logger      = logger;
    }

    public async Task<AzureDevOpsConnectionTestResult> TestAsync(CancellationToken ct = default)
    {
        var resolution = _connections.Resolve();
        if (resolution.Access is not { } access)
        {
            return new AzureDevOpsConnectionTestResult
            {
                OverallSuccess = false,
                ErrorMessage   = resolution.Reason,
                Checks =
                [
                    new() { Name = "Configuration", Success = false, Detail = resolution.Reason },
                ],
            };
        }
        _access = access;

        var checks = new List<AzureDevOpsCheckResult>();

        // ── Check 1: PAT auth + org reachable ──────────────────────────────
        var (authOk, projects, authDetail) = await CheckOrgAsync(ct);
        checks.Add(new AzureDevOpsCheckResult
        {
            Name    = "PAT Authentication & Organization",
            Success = authOk,
            Detail  = authDetail,
        });

        if (!authOk)
        {
            return new AzureDevOpsConnectionTestResult
            {
                OverallSuccess = false,
                ErrorMessage   = authDetail,
                Checks         = checks,
            };
        }

        // ── Check 2: Project exists ─────────────────────────────────────────
        var (projectOk, projectDetail) = CheckProject(projects);
        checks.Add(new AzureDevOpsCheckResult
        {
            Name    = "Project",
            Success = projectOk,
            Detail  = projectDetail,
        });

        // ── Check 3: Repository exists ──────────────────────────────────────
        var (repoOk, repoDetail) = await CheckRepositoryAsync(ct);
        checks.Add(new AzureDevOpsCheckResult
        {
            Name    = "Repository",
            Success = repoOk,
            Detail  = repoDetail,
        });

        var allOk = checks.All(c => c.Success);
        return new AzureDevOpsConnectionTestResult
        {
            OverallSuccess = allOk,
            ErrorMessage   = allOk ? null : checks.FirstOrDefault(c => !c.Success)?.Detail,
            Checks         = checks,
        };
    }

    // ── Check implementations ───────────────────────────────────────────────

    private HttpRequestMessage Get(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = _access.Authorization();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private async Task<(bool Ok, List<string> ProjectNames, string Detail)> CheckOrgAsync(CancellationToken ct)
    {
        var url = $"{_access.OrganizationUrl}/_apis/projects?api-version=7.1&$top=100";
        try
        {
            using var request  = Get(url);
            using var response = await _http.SendAsync(request, ct);

            // Azure DevOps answers an invalid PAT with 203 and a sign-in page.
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NonAuthoritativeInformation)
            {
                _logger.LogWarning("ADO test-connection: auth failed ({StatusCode})", (int)response.StatusCode);
                return (false, [], $"Authentication failed (HTTP {(int)response.StatusCode}). Check that the PAT is valid and has Read access.");
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("ADO test-connection: org check returned {StatusCode}", (int)response.StatusCode);
                return (false, [], $"Organization not reachable (HTTP {(int)response.StatusCode}).");
            }

            var json     = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var names    = new List<string>();

            if (doc.RootElement.TryGetProperty("value", out var items))
            {
                foreach (var item in items.EnumerateArray())
                {
                    if (item.TryGetProperty("name", out var n))
                        names.Add(n.GetString() ?? "");
                }
            }

            return (true, names, $"Organization reachable. {names.Count} project(s) visible.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("ADO test-connection: org unreachable — {Message}", ex.Message);
            return (false, [], "The organization is not reachable. Check the network access.");
        }
        catch (TaskCanceledException)
        {
            return (false, [], "Request timed out reaching the organization.");
        }
        catch (JsonException)
        {
            return (false, [], "The organization answered with something that is not Azure DevOps project data.");
        }
    }

    private (bool Ok, string Detail) CheckProject(List<string> visibleProjects)
    {
        var found = visibleProjects.Any(p =>
            string.Equals(p, _access.Project, StringComparison.OrdinalIgnoreCase));

        return found
            ? (true, $"Project '{_access.Project}' found.")
            : (false, $"Project '{_access.Project}' not found in the organization. Check the project name and PAT permissions.");
    }

    private async Task<(bool Ok, string Detail)> CheckRepositoryAsync(CancellationToken ct)
    {
        if (_access.Repository is not { } repository)
            return (false, "No default repository is set (System Settings › Azure DevOps › Connection › Work items and code).");

        var url = $"{_access.OrganizationUrl}/{Uri.EscapeDataString(_access.Project)}" +
                  $"/_apis/git/repositories/{Uri.EscapeDataString(repository)}?api-version=7.1";
        try
        {
            using var request  = Get(url);
            using var response = await _http.SendAsync(request, ct);

            if (response.StatusCode == HttpStatusCode.NotFound)
                return (false, $"Repository '{repository}' not found in project '{_access.Project}'.");

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("ADO test-connection: repo check returned {StatusCode}", (int)response.StatusCode);
                return (false, $"Repository check failed (HTTP {(int)response.StatusCode}).");
            }

            var json     = await response.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var name     = doc.RootElement.TryGetProperty("name", out var n) ? n.GetString() : null;

            return (true, $"Repository '{name ?? repository}' found.");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning("ADO test-connection: repo check failed — {Message}", ex.Message);
            return (false, "Repository request failed. Check network access.");
        }
        catch (JsonException)
        {
            return (false, "The repository answer could not be read.");
        }
    }
}
