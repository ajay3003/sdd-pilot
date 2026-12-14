using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BirkNext.E2E.Runtime;

/// <summary>One Altinn answer reduced to safe facts: the HTTP status and a plain sentence — never the body.</summary>
public sealed record E2eAltinnCall(bool Success, HttpStatusCode Status, string Detail);

/// <summary>An Altinn instance reduced to what a stage needs: its ids and process state. <see cref="Reference"/> is the short form shown in output.</summary>
public sealed record E2eAltinnInstance(long PartyId, Guid InstanceGuid, Guid? FormDataGuid, string? CurrentTask, DateTimeOffset? Ended, string? EndEvent,
    IReadOnlyList<E2eAltinnConfirmation>? Confirmations = null)
{
    /// <summary>The download confirmation of <paramref name="org"/> (the app owner, e.g. «buf»), or null.</summary>
    public E2eAltinnConfirmation? ConfirmedBy(string org) => Confirmations?.FirstOrDefault(c => string.Equals(c.StakeholderId, org, StringComparison.OrdinalIgnoreCase));

    public string Reference => $"inst-{InstanceGuid.ToString("N")[..8]}";
}

/// <summary>One entry of an Altinn instance's <c>completeConfirmations</c>: who confirmed the download (an org such as «buf») and when.</summary>
public sealed record E2eAltinnConfirmation(string StakeholderId, DateTimeOffset? ConfirmedOn);

/// <summary>The Altinn TT02 App API calls of an integration run. The library's own implementation; BirkNext's <c>AltinnAppApiClient</c> is not used.</summary>
public interface IE2eAltinnApi
{
    /// <summary>
    /// The app's form data model, read before anything is sent: the application metadata (which data type is the form) and that data type's
    /// JSON schema. Two anonymous GETs, the same public reads BirkNext's Skolenærvær pack makes; nothing is created or changed.
    /// </summary>
    Task<(E2eAltinnCall Call, E2eFormModel? Model)> ReadFormModelAsync(Uri appBase, CancellationToken ct);
    Task<(E2eAltinnCall Call, long? PartyId)> CurrentPartyAsync(Uri appBase, string token, CancellationToken ct);
    Task<(E2eAltinnCall Call, E2eAltinnInstance? Instance)> CreateInstanceAsync(Uri appBase, string token, long partyId, string formDataType, CancellationToken ct);
    Task<(E2eAltinnCall Call, Guid? DataGuid)> PutFormDataAsync(Uri appBase, string token, E2eAltinnInstance instance, string formDataType, string body, string contentType, CancellationToken ct);
    Task<(E2eAltinnCall Call, int Errors, IReadOnlyList<string> Codes)> ValidateAsync(Uri appBase, string token, E2eAltinnInstance instance, CancellationToken ct);
    Task<E2eAltinnCall> ProcessNextAsync(Uri appBase, string token, E2eAltinnInstance instance, CancellationToken ct);
    Task<(E2eAltinnCall Call, E2eAltinnInstance? Instance)> GetInstanceAsync(Uri appBase, string token, E2eAltinnInstance instance, string formDataType, CancellationToken ct);
}

/// <summary>
/// The Altinn 3 App API in TT02 (the app-lib routes every Altinn app has): resolve the reporter's party, create an instance, store the form,
/// validate, advance the process once (never retried) and read the instance back. Addresses are built only from the approved app's base and
/// numeric/GUID ids; every request goes through the guarded client (<see cref="E2eAltinnGuardHandler"/>). Bodies are read for ids and process
/// state only and are never written to output.
/// </summary>
public sealed class E2eAltinnTt02Client(HttpClient guarded) : IE2eAltinnApi
{
    public async Task<(E2eAltinnCall Call, E2eFormModel? Model)> ReadFormModelAsync(Uri appBase, CancellationToken ct)
    {
        using var metadata = await SendAsync(HttpMethod.Get, new Uri(appBase, "api/v1/applicationmetadata"), null, null, ct);
        if (!metadata.IsSuccessStatusCode) return (Fail(metadata, "leste appens metadata"), null);
        string? dataType, problem;
        try { (dataType, problem) = E2eAltinnFormSchema.FormDataType(await metadata.Content.ReadAsStringAsync(ct)); }
        catch (JsonException) { return (new(false, metadata.StatusCode, "Appens metadata kunne ikke leses."), null); }
        if (dataType is null) return (new(false, metadata.StatusCode, $"Fant ikke skjemaets datatype: {problem}."), null);
        using var schema = await SendAsync(HttpMethod.Get, new Uri(appBase, $"api/jsonschema/{Uri.EscapeDataString(dataType)}"), null, null, ct);
        if (!schema.IsSuccessStatusCode) return (Fail(schema, $"leste datamodellen til {dataType}"), null);
        try
        {
            var model = E2eAltinnFormSchema.FromJsonSchema(await schema.Content.ReadAsStringAsync(ct), dataType);
            return model.Fields.Count == 0
                ? (new(false, schema.StatusCode, $"Datamodellen til {dataType} har ingen felt."), null)
                : (new(true, schema.StatusCode, $"Datamodellen til {dataType} er lest."), model);
        }
        catch (JsonException) { return (new(false, schema.StatusCode, $"Datamodellen til {dataType} kunne ikke leses."), null); }
    }

    public async Task<(E2eAltinnCall Call, long? PartyId)> CurrentPartyAsync(Uri appBase, string token, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, new Uri(appBase, "api/authorization/parties/current?returnPartyObject=true"), token, null, ct);
        if (!response.IsSuccessStatusCode) return (Fail(response, "slo opp innsenderens part"), null);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return json.RootElement.TryGetProperty("partyId", out var party) && party.TryGetInt64(out var id) && id > 0
            ? (new(true, response.StatusCode, "Altinn godtok TEST-tokenet og fant innsenderens part."), id)
            : (new(false, response.StatusCode, "Altinn svarte uten part-id."), null);
    }

    public async Task<(E2eAltinnCall Call, E2eAltinnInstance? Instance)> CreateInstanceAsync(Uri appBase, string token, long partyId, string formDataType, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, new Uri(appBase, $"instances?instanceOwnerPartyId={partyId.ToString(CultureInfo.InvariantCulture)}"), token, null, ct);
        if (!response.IsSuccessStatusCode) return (Fail(response, "opprettet instansen"), null);
        var instance = Parse(await response.Content.ReadAsStringAsync(ct), formDataType);
        return instance is null ? (new(false, response.StatusCode, "Altinn svarte uten en instans-id som kan leses."), null) : (new(true, response.StatusCode, "Instansen er opprettet."), instance);
    }

    public async Task<(E2eAltinnCall Call, Guid? DataGuid)> PutFormDataAsync(Uri appBase, string token, E2eAltinnInstance instance, string formDataType, string body, string contentType, CancellationToken ct)
    {
        var path = instance.FormDataGuid is { } data
            ? $"{InstancePath(instance)}/data/{data:D}"
            : $"{InstancePath(instance)}/data?dataType={Uri.EscapeDataString(formDataType)}";
        using var response = await SendAsync(instance.FormDataGuid is null ? HttpMethod.Post : HttpMethod.Put, new Uri(appBase, path), token,
            new StringContent(body, Encoding.UTF8, contentType), ct);
        if (!response.IsSuccessStatusCode) return (Fail(response, "lagret skjemadataene"), null);
        Guid? id = instance.FormDataGuid;
        if (id is null)
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            id = (json.RootElement.TryGetProperty("id", out var element) || json.RootElement.TryGetProperty("newDataElementId", out element))
                && element.ValueKind == JsonValueKind.String && Guid.TryParse(element.GetString(), out var created) ? created : null;
        }
        return (new(true, response.StatusCode, "Skjemadataene er lagret."), id);
    }

    public async Task<(E2eAltinnCall Call, int Errors, IReadOnlyList<string> Codes)> ValidateAsync(Uri appBase, string token, E2eAltinnInstance instance, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, new Uri(appBase, $"{InstancePath(instance)}/validate"), token, null, ct);
        if (!response.IsSuccessStatusCode) return (Fail(response, "validerte instansen"), 0, []);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var issues = json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.EnumerateArray().ToArray() : [];
        // Severity 1 = Error (Altinn ValidationIssueSeverity). Only codes are kept — never descriptions, values or paths.
        var errors = issues.Where(i => i.TryGetProperty("severity", out var s) && s.TryGetInt32(out var v) && v == 1).ToArray();
        var codes = errors.Select(i => i.TryGetProperty("code", out var c) ? c.GetString() : null).OfType<string>().Distinct(StringComparer.Ordinal).Take(10).ToArray();
        return (new(true, response.StatusCode, "Valideringen svarte."), errors.Length, codes);
    }

    public async Task<E2eAltinnCall> ProcessNextAsync(Uri appBase, string token, E2eAltinnInstance instance, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Put, new Uri(appBase, $"{InstancePath(instance)}/process/next"), token, null, ct);
        return response.IsSuccessStatusCode ? new(true, response.StatusCode, "Prosessen gikk videre.")
            : response.StatusCode == HttpStatusCode.Conflict ? new(false, response.StatusCode, "Altinn ville ikke føre prosessen videre (HTTP 409): oppgaven validerte ikke.")
            : Fail(response, "førte prosessen videre");
    }

    public async Task<(E2eAltinnCall Call, E2eAltinnInstance? Instance)> GetInstanceAsync(Uri appBase, string token, E2eAltinnInstance instance, string formDataType, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, new Uri(appBase, InstancePath(instance)), token, null, ct);
        if (!response.IsSuccessStatusCode) return (Fail(response, "leste instansen"), null);
        var read = Parse(await response.Content.ReadAsStringAsync(ct), formDataType);
        return read is null ? (new(false, response.StatusCode, "Altinn svarte uten en instans som kan leses."), null) : (new(true, response.StatusCode, "Instansen er lest."), read);
    }

    private static string InstancePath(E2eAltinnInstance instance) => $"instances/{instance.PartyId.ToString(CultureInfo.InvariantCulture)}/{instance.InstanceGuid:D}";

    /// <summary>An Altinn instance document → ids and process state; null when the id is not «partyId/guid».</summary>
    public static E2eAltinnInstance? Parse(string text, string formDataType)
    {
        using var json = JsonDocument.Parse(text);
        var root = json.RootElement;
        var parts = (root.TryGetProperty("id", out var idElement) ? idElement.GetString() : null)?.Split('/');
        if (parts is not { Length: 2 } || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var party) || !Guid.TryParse(parts[1], out var guid)) return null;
        Guid? data = null;
        if (root.TryGetProperty("data", out var elements) && elements.ValueKind == JsonValueKind.Array)
            foreach (var element in elements.EnumerateArray())
                if (element.TryGetProperty("dataType", out var type) && type.GetString() == formDataType && element.TryGetProperty("id", out var dataId) && Guid.TryParse(dataId.GetString(), out var parsed))
                { data = parsed; break; }
        string? task = null, endEvent = null;
        DateTimeOffset? ended = null;
        if (root.TryGetProperty("process", out var process) && process.ValueKind == JsonValueKind.Object)
        {
            if (process.TryGetProperty("currentTask", out var current) && current.ValueKind == JsonValueKind.Object && current.TryGetProperty("elementId", out var element) && element.ValueKind == JsonValueKind.String)
                task = element.GetString();
            if (process.TryGetProperty("ended", out var end) && end.ValueKind == JsonValueKind.String && end.TryGetDateTimeOffset(out var at)) ended = at;
            if (process.TryGetProperty("endEvent", out var ev) && ev.ValueKind == JsonValueKind.String) endEvent = ev.GetString();
        }
        var confirmations = new List<E2eAltinnConfirmation>();
        if (root.TryGetProperty("completeConfirmations", out var confirmed) && confirmed.ValueKind == JsonValueKind.Array)
            foreach (var item in confirmed.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("stakeholderId", out var who) && who.ValueKind == JsonValueKind.String && who.GetString() is { Length: > 0 } stakeholder)
                    confirmations.Add(new(stakeholder, item.TryGetProperty("confirmedOn", out var on) && on.ValueKind == JsonValueKind.String && on.TryGetDateTimeOffset(out var at2) ? at2 : null));
        return new E2eAltinnInstance(party, guid, data, task, ended, endEvent, confirmations);
    }

    private static E2eAltinnCall Fail(HttpResponseMessage response, string action) => new(false, response.StatusCode, response.StatusCode switch
    {
        HttpStatusCode.Unauthorized => $"Altinn avviste TEST-tokenet da testen {action} (HTTP 401).",
        HttpStatusCode.Forbidden => $"Den syntetiske innsenderen har ikke lov til dette da testen {action} (HTTP 403).",
        _ => $"Altinn svarte HTTP {(int)response.StatusCode} da testen {action}.",
    });

    /// <summary>Sends through the guarded client; <paramref name="token"/> null = an anonymous read (the app's public metadata and schema).</summary>
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri, string? token, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, uri) { Content = content };
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return await guarded.SendAsync(request, ct);
    }
}
