using BirkNext.LocalHttpsProxy;

namespace BirkNext.Api.Services.LocalHttpsProxy;

internal static partial class ObservedCallBuilder
{
    /// <summary>
    /// 2026-12-10: an exchange BirkNext sent itself (an API case from the case) as the same call view a captured call gets — request and
    /// response headers and bodies, GraphQL query, variables and errors, timing — so «Request &amp; response» looks like Endpoint Discovery.
    /// The credential is already replaced in <paramref name="sent"/>.
    /// </summary>
    public static ObservedCall FromInspection(InspectionExchange sent, bool showValues, bool bearerSent, DateTimeOffset at, string id)
    {
        static HttpHead Head(string startLine, IEnumerable<KeyValuePair<string, string>> headers)
        {
            var raw = System.Text.Encoding.Latin1.GetBytes(startLine + "\r\n" + string.Concat(headers.Select(h => $"{h.Key}: {h.Value.Replace("\r", " ").Replace("\n", " ")}\r\n")) + "\r\n");
            return HttpHead.TryParse(raw, out var head) ? head : throw new InvalidOperationException("Could not record the call.");
        }
        var requestHead = Head(sent.RequestLine, sent.RequestHeaders);
        var responseHead = Head($"HTTP/1.1 {sent.StatusCode} {sent.ReasonPhrase}".TrimEnd(), sent.ResponseHeaders);
        var requestTap = new BodyTap(MaxRequestCaptureBytes);
        requestTap.Append(sent.RequestBody);
        requestTap.Complete = true;
        var responseTap = new BodyTap(ResponseCaptureLimit(responseHead.Header("Content-Type"), responseHead.StatusCode));
        responseTap.Append(sent.ResponseBody);
        responseTap.Complete = sent.ResponseComplete && sent.ResponseBody.Length >= sent.ResponseBytes;
        var (operation, operationName, document) = sent.RequestBody.Length > 0
            ? GraphQlBodyInspector.ClassifyWithDocument(System.Text.Encoding.UTF8.GetString(sent.RequestBody)) : (GraphQlOperationType.None, null, null);
        var exchange = new ProxyExchange
        {
            Host = sent.Host, Port = sent.Port, Method = requestHead.Method, StatusCode = sent.StatusCode, Path = requestHead.Target,
            RequestContentType = requestHead.Header("Content-Type"), ResponseContentType = responseHead.Header("Content-Type"),
            GraphQlOperationType = operation, GraphQlOperationName = operationName, GraphQlDocument = document?.Document,
            Provenance = RequestProvenance.BirkNextDiagnostic, DurationMs = sent.TotalMs,
        };
        var capture = new ExchangeCapture
        {
            RequestHead = requestHead, ResponseHead = responseHead, RequestBody = requestTap, ResponseBody = responseTap,
            ConnectionReused = true, WaitMs = sent.WaitMs, DownloadMs = sent.DownloadMs,
        };
        return Build(exchange, capture, showValues, bearerSent, at, id);
    }
}
