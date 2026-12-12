using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BirkNext.Web.PlaywrightTests.Fixtures;

/// <summary>
/// 2026-12-09 (user: the US 52881 testplan «should be run in AQR»): a stand-in for M2LB's GraphQL <c>reportMonth</c> on this machine only, reached
/// the way a real DEV host is — through BirkNext's Local HTTPS proxy — so the seeded testplan runs end to end in API Quality Review.
/// <para>
/// The proxy never intercepts loopback names and checks the upstream certificate the normal Windows way, and nothing may leave the machine, so the
/// stand-in is two things on one loopback port: the isolated backend's <c>LocalHttpsProxy:UpstreamProxy</c> (an HTTP CONNECT tunnel, so no DNS is
/// asked for <see cref="Host"/>), and behind the tunnel an HTTPS server for <see cref="Host"/> with a certificate the tester trusts for that name
/// (scripts/run-workflow-tests.ps1 explains the one-time setup). Synthetic children only; no real person.
/// </para>
/// <para>
/// <c>POST /graphql</c>: a query only (a mutation is refused), a Bearer token whose <c>exp</c> lies ahead (401 without it — never an answer to
/// pass), <c>reportMonth(barnRegistreringId, period)</c> answered from <see cref="Answers"/>: readable, LOCKED and the child's expectedToReport.
/// An unknown child is a GraphQL error. <c>GET /</c>: a small page whose script sends one <c>GetReportMonth</c> with the token, as the M2LB app does.
/// </para>
/// </summary>
public sealed class ReportMonthStandIn : IAsyncDisposable
{
    public const string Host = "aqr-standin.birknext.test";
    public const string Period = "2026-12";
    /// <summary>Only in answer bodies: a stored run that contains it stored a body.</summary>
    public const string BodyMarker = "pw-standin-body-only-7f3c";

    private readonly TcpListener _listener;
    private readonly X509Certificate2 _certificate;
    private readonly CancellationTokenSource _stop = new();
    private int _answered, _unauthorized, _refused;

    public ReportMonthStandIn(int port, X509Certificate2 certificate, IReadOnlyDictionary<string, bool> answers, string bearerToken, string pageChildId)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _certificate = certificate;
        Answers = answers;
        BearerToken = bearerToken;
        PageChildId = pageChildId;
    }

    /// <summary>barnRegistreringId → expectedToReport (synthetic ids).</summary>
    public IReadOnlyDictionary<string, bool> Answers { get; }
    public string BearerToken { get; }
    /// <summary>The child the page asks for (its call is the one the proxy captures).</summary>
    public string PageChildId { get; }
    public string PageUrl => $"https://{Host}/";
    /// <summary>reportMonth answers given with a valid token.</summary>
    public int Answered => Volatile.Read(ref _answered);
    /// <summary>GraphQL requests without a valid token (answered 401).</summary>
    public int Unauthorized => Volatile.Read(ref _unauthorized);
    /// <summary>Mutations or other requests refused (400/404).</summary>
    public int Refused => Volatile.Read(ref _refused);

    /// <summary>A JWT without a signature (the stand-in only reads <c>exp</c>): enough for the proxy to see a bearer and its expiry.</summary>
    public static string UnsignedToken(DateTimeOffset expires)
    {
        static string B64(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{B64("""{"alg":"none","typ":"JWT"}""")}.{B64($$"""{"sub":"pw-us52881-tester","name":"Playwright tester","exp":{{expires.ToUnixTimeSeconds()}}}""")}.";
    }

    public void Start()
    {
        _listener.Start();
        _ = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
            catch (Exception) when (_stop.IsCancellationRequested) { return; }
            catch (SocketException) { continue; }
            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var raw = client.GetStream();
                var reader = new Reader(raw);
                // 1. The tunnel: «CONNECT host:port» from the backend (proxy upstream or the resend's HttpClient). Only this one host.
                var head = await reader.HeadAsync(_stop.Token);
                if (head is null) return;
                var first = head.Split("\r\n")[0].Split(' ');
                if (first.Length < 2 || !first[0].Equals("CONNECT", StringComparison.OrdinalIgnoreCase)
                    || !first[1].Split(':')[0].Equals(Host, StringComparison.OrdinalIgnoreCase))
                {
                    Interlocked.Increment(ref _refused);
                    await raw.WriteAsync("HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token);
                    return;
                }
                await raw.WriteAsync("HTTP/1.1 200 Connection Established\r\n\r\n"u8.ToArray(), _stop.Token);
                // 2. TLS for the host, then HTTP/1.1 requests until the connection closes.
                await using var tls = new SslStream(reader.Rest(), leaveInnerStreamOpen: false);
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate, ClientCertificateRequired = false,
                    ApplicationProtocols = [SslApplicationProtocol.Http11],
                }, _stop.Token);
                var https = new Reader(tls);
                while (!_stop.IsCancellationRequested)
                {
                    var request = await https.HeadAsync(_stop.Token);
                    if (request is null) return;
                    var body = await https.BodyAsync(request, _stop.Token);
                    var (status, type, content) = Answer(request, body);
                    var bytes = Encoding.UTF8.GetBytes(content);
                    var response = $"HTTP/1.1 {status} {(status == 200 ? "OK" : status == 401 ? "Unauthorized" : status == 404 ? "Not Found" : "Bad Request")}\r\n"
                        + $"Content-Type: {type}\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\n"
                        + (status == 401 ? "WWW-Authenticate: Bearer\r\n" : "") + "\r\n";
                    await tls.WriteAsync(Encoding.ASCII.GetBytes(response), _stop.Token);
                    await tls.WriteAsync(bytes, _stop.Token);
                    await tls.FlushAsync(_stop.Token);
                }
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or System.Security.Authentication.AuthenticationException or ObjectDisposedException) { }
        }
    }

    private (int Status, string Type, string Content) Answer(string head, byte[] body)
    {
        var lines = head.Split("\r\n");
        var start = lines[0].Split(' ');
        var (method, path) = (start[0].ToUpperInvariant(), start.Length > 1 ? start[1].Split('?')[0] : "/");
        if (method == "GET" && path == "/") return (200, "text/html; charset=utf-8", Page());
        // 2026-12-12: also M2LB's own per-service path (/api/skole/graphql/), which a seeded case names since 0760f21f (2026-12-10).
        if (method != "POST" || path is not ("/graphql" or "/api/skole/graphql" or "/api/skole/graphql/")) { Interlocked.Increment(ref _refused); return (404, "text/plain", "not found"); }

        var authorization = lines.Skip(1).FirstOrDefault(l => l.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))?[14..].Trim();
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) || !Valid(authorization[7..].Trim()))
        {
            Interlocked.Increment(ref _unauthorized);
            return (401, "application/json", """{"errors":[{"message":"Not authenticated"}]}""");
        }
        JsonObject request;
        try { request = JsonNode.Parse(body)?.AsObject() ?? throw new JsonException(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { Interlocked.Increment(ref _refused); return (400, "application/json", """{"errors":[{"message":"Not JSON"}]}"""); }
        var query = request["query"]?.GetValue<string>() ?? "";
        if (query.TrimStart().StartsWith("mutation", StringComparison.OrdinalIgnoreCase) || !query.Contains("reportMonth", StringComparison.Ordinal))
        { Interlocked.Increment(ref _refused); return (400, "application/json", """{"errors":[{"message":"Only the reportMonth query is answered here"}]}"""); }
        var id = request["variables"]?["barnRegistreringId"]?.GetValue<string>();
        var period = request["variables"]?["period"]?.GetValue<string>();
        if (id is null || !Answers.TryGetValue(id, out var expected) || period != Period)
            return (200, "application/json", """{"data":{"reportMonth":null},"errors":[{"message":"Ukjent barn eller periode"}]}""");
        Interlocked.Increment(ref _answered);
        // Pretty-printed, as M2LB answers («"readable": true»).
        return (200, "application/json", $$"""
            {
              "data": {
                "reportMonth": {
                  "readable": true,
                  "periodState": "LOCKED",
                  "expectedToReport": {{(expected ? "true" : "false")}}
                }
              },
              "extensions": { "standIn": "{{BodyMarker}}" }
            }
            """);
    }

    private static bool Valid(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return false;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var exp = JsonNode.Parse(Convert.FromBase64String(payload))?["exp"]?.GetValue<long>();
            return exp is { } e && DateTimeOffset.FromUnixTimeSeconds(e) > DateTimeOffset.UtcNow;
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidOperationException) { return false; }
    }

    private string Page() => $$"""
        <!DOCTYPE html>
        <html lang="nb"><head><meta charset="utf-8"><title>Månedsrapport (stand-in)</title></head>
        <body><h1>Månedsrapport</h1><p id="state">Henter …</p>
        <script>
          fetch('/graphql', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'Authorization': 'Bearer {{BearerToken}}' },
            body: JSON.stringify({
              operationName: 'GetReportMonth',
              query: 'query GetReportMonth($barnRegistreringId: String!, $period: String!) { reportMonth(barnRegistreringId: $barnRegistreringId, period: $period) { readable periodState expectedToReport } }',
              variables: { barnRegistreringId: '{{PageChildId}}', period: '{{Period}}' }
            })
          }).then(r => r.json()).then(j => { document.getElementById('state').textContent = j.data && j.data.reportMonth ? 'Lest' : 'Feil'; document.body.dataset.done = 'true'; })
            .catch(() => { document.getElementById('state').textContent = 'Feil'; document.body.dataset.done = 'true'; });
        </script></body></html>
        """;

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        _stop.Dispose();
    }

    /// <summary>Reads an HTTP head and body from a stream, keeping bytes read past the head for the next read (or the TLS handshake).</summary>
    internal sealed class Reader(Stream stream)
    {
        private byte[] _buffer = new byte[16384];
        private int _start, _end;

        public Stream Rest() => _start == _end ? stream : new PrefixedStream(_buffer[_start.._end], stream);

        public async Task<string?> HeadAsync(CancellationToken ct)
        {
            while (true)
            {
                var index = IndexOf(_buffer.AsSpan(_start, _end - _start), "\r\n\r\n"u8);
                if (index >= 0)
                {
                    var head = Encoding.ASCII.GetString(_buffer, _start, index);
                    _start += index + 4;
                    return head;
                }
                if (_end - _start > 65536) throw new IOException("Head too large.");
                if (!await FillAsync(ct)) return null;
            }
        }

        public async Task<byte[]> BodyAsync(string head, CancellationToken ct)
        {
            var headers = head.Split("\r\n").Skip(1).ToList();
            if (headers.Any(h => h.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase) && h.Contains("chunked", StringComparison.OrdinalIgnoreCase)))
            {
                using var body = new MemoryStream();
                while (true)
                {
                    var sizeLine = await LineAsync(ct) ?? throw new IOException("Chunk expected.");
                    var size = Convert.ToInt32(sizeLine.Split(';')[0].Trim(), 16);
                    if (size == 0) { await LineAsync(ct); return body.ToArray(); }
                    body.Write(await ExactAsync(size, ct));
                    await LineAsync(ct);
                }
            }
            var length = headers.FirstOrDefault(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) is { } cl && int.TryParse(cl[15..].Trim(), out var n) ? n : 0;
            return length == 0 ? [] : await ExactAsync(length, ct);
        }

        private async Task<string?> LineAsync(CancellationToken ct)
        {
            while (true)
            {
                var index = IndexOf(_buffer.AsSpan(_start, _end - _start), "\r\n"u8);
                if (index >= 0) { var line = Encoding.ASCII.GetString(_buffer, _start, index); _start += index + 2; return line; }
                if (!await FillAsync(ct)) return null;
            }
        }

        private async Task<byte[]> ExactAsync(int count, CancellationToken ct)
        {
            if (count > 1_000_000) throw new IOException("Body too large.");
            while (_end - _start < count) if (!await FillAsync(ct)) throw new IOException("Connection closed in the body.");
            var bytes = _buffer[_start..(_start + count)];
            _start += count;
            return bytes;
        }

        private async Task<bool> FillAsync(CancellationToken ct)
        {
            if (_start > 0) { Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start); _end -= _start; _start = 0; }
            if (_end == _buffer.Length) Array.Resize(ref _buffer, _buffer.Length * 2);
            var read = await stream.ReadAsync(_buffer.AsMemory(_end), ct);
            if (read == 0) return false;
            _end += read;
            return true;
        }

        private static int IndexOf(ReadOnlySpan<byte> span, ReadOnlySpan<byte> value) => span.IndexOf(value);
    }

    /// <summary>A stream that first returns bytes already read (e.g. the start of a TLS ClientHello sent right after CONNECT).</summary>
    internal sealed class PrefixedStream(byte[] prefix, Stream inner) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position < prefix.Length)
            {
                var n = Math.Min(buffer.Length, prefix.Length - _position);
                prefix.AsMemory(_position, n).CopyTo(buffer);
                _position += n;
                return n;
            }
            return await inner.ReadAsync(buffer, cancellationToken);
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => inner.WriteAsync(buffer, cancellationToken);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.WriteAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
