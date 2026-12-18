using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace S1Studio;

internal static class Proxy
{
    private const string Gemini = "generativelanguage.googleapis.com";
    private const string FoundryPath = "/providers/microsoft/v1/systemone";
    private const string Images = "TypeSafe-Danger-Zone-Images";
    private static readonly HashSet<string> Hosts = new(
        (Environment.GetEnvironmentVariable("S1_PROXY_HOSTS") ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
        StringComparer.OrdinalIgnoreCase) { Gemini, "api.typesafe.ai", "ollama.com", "api.cloudflare.com" };

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(12),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    });

    public static async Task<IActionResult> Handle(HttpRequest request, CancellationToken cancellation)
    {
        var headers = request.Headers;
        var response = request.HttpContext.Response;
        response.Headers.AccessControlAllowOrigin = "*";
        response.Headers.AccessControlExposeHeaders = "X-S1-Upstream-Latency";
        response.Headers.CacheControl = "no-store";
        if (HttpMethods.IsOptions(request.Method))
        {
            response.Headers.AccessControlAllowMethods = "POST, OPTIONS";
            response.Headers.AccessControlAllowHeaders =
                "Content-Type, Authorization, x-s1-target-url, x-s1-proxy-action, x-goog-api-key, api-key, " + Images;
            return new NoContentResult();
        }
        if (!HttpMethods.IsPost(request.Method)) return new StatusCodeResult(405);

        var target = headers["x-s1-target-url"].ToString().Trim().TrimEnd('/');
        if (target.Length == 0) return new BadRequestObjectResult(new { error = "Missing x-s1-target-url header in proxy request." });
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "" || uri.IsLoopback ||
            uri.HostNameType != UriHostNameType.Dns || !uri.IsDefaultPort)
            return new BadRequestObjectResult(new { error = "請使用公開的 HTTPS 端點。本機 Ollama 請使用 Direct Mode。" });

        var path = uri.AbsolutePath.TrimEnd('/');
        var foundry = Regex.IsMatch(uri.IdnHost, @"^[a-z0-9-]+\.(services\.ai|cognitiveservices)\.azure\.com$") &&
            path is "" or FoundryPath;
        if (!foundry && !Hosts.Contains(uri.IdnHost))
            return new BadRequestObjectResult(new { error = "此主機未列入 Azure 代理允許清單。請使用 Direct Mode 或設定 S1_PROXY_HOSTS。" });

        var action = headers["x-s1-proxy-action"].ToString();
        var root = Regex.Replace(path, "/v1(/systemone)?$", "", RegexOptions.IgnoreCase).TrimEnd('/');
        var auth = headers.Authorization.ToString().Trim();
        try
        {
            if (action == "models")
                return await Discover(uri, root, auth, cancellation);

            var pull = action == "ollama-pull";
            var endpoint = pull ? root + "/api/pull" : DecisionPath(uri, path, foundry);
            using var message = CreateMessage(HttpMethod.Post, uri, endpoint);
            if (!pull && uri.IdnHost == Gemini)
            {
                var key = headers["x-goog-api-key"].ToString().Trim();
                Add(message, "x-goog-api-key", key.Length != 0 ? key : Regex.Replace(auth, @"^Bearer\s+", "", RegexOptions.IgnoreCase));
            }
            else if (!pull && foundry && !string.IsNullOrWhiteSpace(headers["api-key"]))
                Add(message, "api-key", headers["api-key"].ToString());
            else
                Add(message, "Authorization", auth);
            if (!pull) Add(message, Images, headers[Images].ToString());

            message.Content = pull && request.ContentLength == 0
                ? new StringContent("""{"model":"clef","stream":true}""", Encoding.UTF8)
                : new StreamContent(request.Body);
            message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            if (request.ContentLength > 0) message.Content.Headers.ContentLength = request.ContentLength;

            var start = Stopwatch.GetTimestamp();
            using var upstream = await Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellation);
            if ((int)upstream.StatusCode is >= 300 and < 400)
                return Error(502, "Unexpected upstream redirect.");
            if (!pull)
                response.Headers["X-S1-Upstream-Latency"] = Math.Max(1, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds).ToString();
            response.StatusCode = (int)upstream.StatusCode;
            response.ContentType = upstream.Content.Headers.ContentType?.ToString() ??
                (pull ? "application/x-ndjson" : "application/json");
            response.Headers.XContentTypeOptions = "nosniff";
            response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            await upstream.Content.CopyToAsync(response.Body, cancellation);
            return new EmptyResult();
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && !response.HasStarted)
        {
            return Error(504, "Upstream request timed out.");
        }
        catch (HttpRequestException) when (!response.HasStarted)
        {
            return Error(502, "Unable to reach the upstream service.");
        }
    }

    private static ObjectResult Error(int status, string error) => new(new { error }) { StatusCode = status };

    private static string DecisionPath(Uri uri, string path, bool foundry)
    {
        if (uri.IdnHost == Gemini) return "/v1beta/decisions";
        if (foundry) return FoundryPath;
        if (path.EndsWith("/v1/systemone", StringComparison.OrdinalIgnoreCase) || path.Contains("/ai/run/")) return path;
        return path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? path + "/systemone" : path + "/v1/systemone";
    }

    private static HttpRequestMessage CreateMessage(HttpMethod method, Uri uri, string path)
    {
        // Construct the path separately so a path beginning with // cannot replace the approved host.
        var message = new HttpRequestMessage(method, new UriBuilder("https", uri.IdnHost) { Path = path }.Uri);
        message.Headers.Accept.ParseAdd("application/json");
        return message;
    }

    private static void Add(HttpRequestMessage message, string name, string value)
    {
        if (!string.IsNullOrWhiteSpace(value)) message.Headers.TryAddWithoutValidation(name, value.Trim());
    }

    private static async Task<IActionResult> Discover(Uri uri, string root, string auth, CancellationToken cancellation)
    {
        var typeSafe = uri.IdnHost == "typesafe.ai" || uri.IdnHost.EndsWith(".typesafe.ai", StringComparison.Ordinal);
        string[] paths = typeSafe ? ["/v1/models"] : ["/v1/models", "/models", "/api/tags"];
        var models = new List<string>();
        foreach (var path in paths)
        {
            using var message = CreateMessage(HttpMethod.Get, uri, root + path);
            Add(message, "Authorization", auth);
            try
            {
                using var response = await Client.SendAsync(message, cancellation);
                if (!response.IsSuccessStatusCode) continue;
                using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellation),
                    cancellationToken: cancellation);
                models = ExtractModels(json.RootElement, typeSafe).Distinct().ToList();
                if (models.Count > 0) break;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException)
            {
                // Some providers only implement the next discovery path.
            }
        }
        return new JsonResult(new { models });
    }

    private static IEnumerable<string> ExtractModels(JsonElement json, bool typeSafe)
    {
        string[] arrays = typeSafe ? ["models"] : ["data", "models", "result"];
        string[] fields = typeSafe ? ["name"] : ["id", "name", "model"];
        var list = !typeSafe && json.ValueKind == JsonValueKind.Array ? json :
            arrays.Select(key => Property(json, key)).FirstOrDefault(item => item.ValueKind == JsonValueKind.Array);
        if (list.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in list.EnumerateArray())
        {
            var value = item.ValueKind == JsonValueKind.String ? item :
                fields.Select(key => Property(item, key)).FirstOrDefault(field => field.ValueKind == JsonValueKind.String);
            if (value.ValueKind != JsonValueKind.String) continue;
            var name = value.GetString()!.Trim();
            if (name.Length > 0 && (typeSafe || Regex.IsMatch(name, "clef|jev", RegexOptions.IgnoreCase))) yield return name;
        }
    }

    private static JsonElement Property(JsonElement json, string key) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(key, out var value) ? value : default;
}
