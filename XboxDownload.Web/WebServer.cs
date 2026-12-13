using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace XboxDownload.Web;

public sealed class WebServer
{
    private sealed class HttpRequest
    {
        public string Method { get; init; } = "";
        public string Path { get; init; } = "";
        public string QueryString { get; init; } = "";
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public byte[] Body { get; set; } = [];

        public string? Query(string key)
        {
            foreach (var pair in QueryString.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = pair.IndexOf('=');
                var name = separator < 0 ? pair : pair[..separator];
                if (!string.Equals(Unescape(name), key, StringComparison.Ordinal)) continue;
                return separator < 0 ? "" : Unescape(pair[(separator + 1)..]);
            }

            return null;
        }
    }

    private static readonly Dictionary<string, byte[]> StaticCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object StaticGate = new();

    private readonly Runtime _runtime;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public WebServer(Runtime runtime)
    {
        _runtime = runtime;
    }

    public string Error { get; private set; } = "";

    public string Start()
    {
        var port = _runtime.Config.Web.Port;

        try
        {
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start(128);
        }
        catch (Exception ex)
        {
            Error = $"网页服务端口 {port} 绑定失败：{ex.Message}";
            return Error;
        }

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));
        return "";
    }

    public void Stop()
    {
        _cts?.Cancel();
        try
        {
            _listener?.Stop();
        }
        catch
        {
            // ignored
        }

        _listener = null;
        _cts?.Dispose();
        _cts = null;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (token.IsCancellationRequested) break;
                continue;
            }

            _ = Task.Run(() => HandleAsync(client, token), CancellationToken.None);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 15000;
                client.SendTimeout = 15000;

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));

                var stream = client.GetStream();
                var request = await ReadRequestAsync(stream, timeout.Token);
                if (request == null) return;

                await RouteAsync(stream, request, timeout.Token);
            }
            catch
            {
                // client disconnected or timed out
            }
        }
    }

    private async Task RouteAsync(Stream stream, HttpRequest request, CancellationToken token)
    {
        if (request.Path == "/healthz")
        {
            await WriteAsync(stream, 200, "OK", "text/plain; charset=utf-8", "ok", token: token);
            return;
        }

        if (!IsAuthorized(request))
        {
            await WriteAsync(stream, 401, "Unauthorized", "text/plain; charset=utf-8",
                "需要网页访问密码", "WWW-Authenticate: Basic realm=\"XboxDownload\"\r\n", token);
            return;
        }

        if (request.Method == "GET" && (request.Path == "/" || request.Path == "/index.html"))
        {
            await WriteStaticAsync(stream, "index.html", "text/html; charset=utf-8", token);
            return;
        }

        if (request.Method == "GET" && request.Path == "/app.js")
        {
            await WriteStaticAsync(stream, "app.js", "application/javascript; charset=utf-8", token);
            return;
        }

        if (request.Method == "GET" && request.Path == "/style.css")
        {
            await WriteStaticAsync(stream, "style.css", "text/css; charset=utf-8", token);
            return;
        }

        switch (request.Path)
        {
            case "/api/status" when request.Method == "GET":
                await WriteJsonAsync(stream, 200, "OK", StatusJson, token);
                return;

            case "/api/config" when request.Method == "GET":
                await WriteAsync(stream, 200, "OK", "application/json; charset=utf-8",
                    ConfigJson.Serialize(_runtime.Config), token: token);
                return;

            case "/api/config" when request.Method is "PUT" or "POST":
                await SaveConfigAsync(stream, request, token);
                return;

            case "/api/service" when request.Method == "POST":
                await ControlServiceAsync(stream, request, token);
                return;

            case "/api/logs" when request.Method == "GET":
                await WriteJsonAsync(stream, 200, "OK", writer => LogsJson(writer, request), token);
                return;

            case "/api/logs" when request.Method == "DELETE":
                _runtime.Logs.Clear();
                await WriteJsonAsync(stream, 200, "OK", writer => OkJson(writer), token);
                return;

            case "/api/links" when request.Method == "GET":
                await WriteJsonAsync(stream, 200, "OK", LinksJson, token);
                return;

            case "/api/links" when request.Method == "DELETE":
                _runtime.Links.Clear();
                await WriteJsonAsync(stream, 200, "OK", writer => OkJson(writer), token);
                return;

            default:
                await WriteJsonAsync(stream, 404, "Not Found",
                    writer => ErrorJson(writer, "接口不存在"), token);
                return;
        }
    }

    private async Task SaveConfigAsync(Stream stream, HttpRequest request, CancellationToken token)
    {
        AppConfig config;
        try
        {
            config = ConfigJson.Deserialize(Encoding.UTF8.GetString(request.Body));
        }
        catch (Exception ex)
        {
            await WriteJsonAsync(stream, 400, "Bad Request",
                writer => ErrorJson(writer, "配置解析失败：" + ex.Message), token);
            return;
        }

        var error = ConfigValidator.Validate(config);
        if (error != null)
        {
            await WriteJsonAsync(stream, 400, "Bad Request", writer => ErrorJson(writer, error), token);
            return;
        }

        var previousWebPort = _runtime.Config.Web.Port;
        _runtime.Apply(config);

        await WriteJsonAsync(stream, 200, "OK", writer =>
        {
            writer.WriteStartObject();
            writer.WriteBoolean("ok", true);
            if (_runtime.SaveError.Length > 0) writer.WriteString("saveError", _runtime.SaveError);
            if (config.Web.Port != previousWebPort)
                writer.WriteString("warning", "网页端口已修改，需要重启容器后生效");
            writer.WriteEndObject();
        }, token);
    }

    private async Task ControlServiceAsync(Stream stream, HttpRequest request, CancellationToken token)
    {
        string action;
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            action = document.RootElement.TryGetProperty("action", out var element)
                ? element.GetString() ?? ""
                : "";
        }
        catch
        {
            action = "";
        }

        switch (action)
        {
            case "start":
                _runtime.Start();
                break;
            case "stop":
                _runtime.Stop();
                break;
            case "restart":
                _runtime.Restart();
                break;
            default:
                await WriteJsonAsync(stream, 400, "Bad Request",
                    writer => ErrorJson(writer, "action 必须是 start / stop / restart"), token);
                return;
        }

        await WriteJsonAsync(stream, 200, "OK", writer => OkJson(writer), token);
    }

    private void StatusJson(Utf8JsonWriter writer)
    {
        var config = _runtime.Config;
        var dns = _runtime.Dns;
        var http = _runtime.Http;

        writer.WriteStartObject();
        writer.WriteString("version", typeof(WebServer).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
        writer.WriteNumber("uptime", (long)(DateTime.UtcNow - _runtime.StartedAt).TotalSeconds);
        writer.WriteString("configPath", _runtime.ConfigPath);
        writer.WriteString("detectedIp", _runtime.DetectedIp);
        writer.WriteString("redirectIp", NetworkHelper.ResolveRedirectIp(config));
        writer.WriteString("saveError", _runtime.SaveError);
        writer.WriteNumber("links", _runtime.Links.Count);

        writer.WriteStartObject("dns");
        writer.WriteBoolean("enabled", config.Dns.Enabled);
        writer.WriteBoolean("running", dns != null && _runtime.DnsError.Length == 0);
        writer.WriteNumber("port", config.Dns.Port);
        writer.WriteString("listen", config.Dns.Listen);
        writer.WriteNumber("queries", dns?.Queries ?? 0);
        writer.WriteString("error", _runtime.DnsError);
        writer.WriteString("answerIp", dns?.AnswerIp ?? "");
        writer.WriteEndObject();

        writer.WriteStartObject("http");
        writer.WriteBoolean("enabled", config.Http.Enabled);
        writer.WriteBoolean("running", http != null && _runtime.HttpError.Length == 0);
        writer.WriteNumber("port", config.Http.Port);
        writer.WriteNumber("requests", http?.Requests ?? 0);
        writer.WriteNumber("redirects", http?.Redirects ?? 0);
        writer.WriteString("error", _runtime.HttpError);
        writer.WriteEndObject();

        writer.WriteStartObject("web");
        writer.WriteNumber("port", config.Web.Port);
        writer.WriteEndObject();

        writer.WriteEndObject();
    }

    private void LogsJson(Utf8JsonWriter writer, HttpRequest request)
    {
        var after = long.TryParse(request.Query("after"), out var value) ? value : 0;
        var entries = _runtime.Logs.GetAfter(after);

        writer.WriteStartObject();
        writer.WriteNumber("lastId", _runtime.Logs.LastId);
        writer.WriteStartArray("items");

        foreach (var entry in entries)
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", entry.Id);
            writer.WriteString("time", entry.Time.ToString("HH:mm:ss"));
            writer.WriteString("category", entry.Category);
            writer.WriteString("message", entry.Message);
            writer.WriteString("client", entry.Client);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private void LinksJson(Utf8JsonWriter writer)
    {
        var links = _runtime.Links.Snapshot();

        writer.WriteStartObject();
        writer.WriteStartArray("items");

        foreach (var link in links)
        {
            writer.WriteStartObject();
            writer.WriteString("url", link.Url);
            writer.WriteNumber("hits", link.Hits);
            writer.WriteString("firstSeen", link.FirstSeen.ToString("MM-dd HH:mm"));
            writer.WriteString("lastSeen", link.LastSeen.ToString("MM-dd HH:mm"));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void OkJson(Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        writer.WriteBoolean("ok", true);
        writer.WriteEndObject();
    }

    private static void ErrorJson(Utf8JsonWriter writer, string message)
    {
        writer.WriteStartObject();
        writer.WriteString("error", message);
        writer.WriteEndObject();
    }

    private bool IsAuthorized(HttpRequest request)
    {
        var password = _runtime.Config.Web.Password;
        if (string.IsNullOrEmpty(password)) return true;

        if (!request.Headers.TryGetValue("Authorization", out var authorization)) return false;
        if (!authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return false;

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorization[6..].Trim()));
            var separator = decoded.IndexOf(':');
            return separator >= 0 && string.Equals(decoded[(separator + 1)..], password, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static async Task WriteStaticAsync(Stream stream, string name, string contentType, CancellationToken token)
    {
        var bytes = GetResource(name);
        if (bytes == null)
        {
            await WriteAsync(stream, 404, "Not Found", "text/plain; charset=utf-8", "Not Found", token: token);
            return;
        }

        await WriteAsync(stream, 200, "OK", contentType, bytes, token: token);
    }

    private static byte[]? GetResource(string name)
    {
        lock (StaticGate)
        {
            if (StaticCache.TryGetValue(name, out var cached)) return cached;

            var assembly = typeof(WebServer).Assembly;
            var resource = assembly.GetManifestResourceNames()
                .FirstOrDefault(x => x.EndsWith(".wwwroot." + name, StringComparison.OrdinalIgnoreCase));

            if (resource == null) return null;

            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream == null) return null;

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var bytes = memory.ToArray();
            StaticCache[name] = bytes;
            return bytes;
        }
    }

    private static async Task WriteAsync(
        Stream stream,
        int status,
        string reason,
        string contentType,
        string body,
        string? extraHeaders = null,
        CancellationToken token = default)
    {
        await WriteAsync(stream, status, reason, contentType, Encoding.UTF8.GetBytes(body), extraHeaders, token);
    }

    private static async Task WriteAsync(
        Stream stream,
        int status,
        string reason,
        string contentType,
        byte[] body,
        string? extraHeaders = null,
        CancellationToken token = default)
    {
        var header = new StringBuilder();
        header.Append($"HTTP/1.1 {status} {reason}\r\n");
        header.Append($"Content-Type: {contentType}\r\n");
        header.Append($"Content-Length: {body.Length}\r\n");
        header.Append("Cache-Control: no-store\r\n");
        header.Append("Connection: close\r\n");
        if (!string.IsNullOrEmpty(extraHeaders)) header.Append(extraHeaders);
        header.Append("\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(header.ToString()), token);
        if (body.Length > 0) await stream.WriteAsync(body, token);
        await stream.FlushAsync(token);
    }

    private static async Task WriteJsonAsync(
        Stream stream,
        int status,
        string reason,
        Action<Utf8JsonWriter> write,
        CancellationToken token)
    {
        using var memory = new MemoryStream();
        using (var writer = new Utf8JsonWriter(memory, new JsonWriterOptions
               {
                   Indented = false,
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
               }))
        {
            write(writer);
        }

        await WriteAsync(stream, status, reason, "application/json; charset=utf-8", memory.ToArray(), token: token);
    }

    private static async Task<(string Headers, byte[] Remaining)?> ReadHeadersAsync(Stream stream, CancellationToken token)
    {
        var buffer = new byte[4096];
        using var collected = new MemoryStream(8192);

        while (collected.Length <= 1024 * 1024)
        {
            var read = await stream.ReadAsync(buffer, token);
            if (read <= 0) return null;

            collected.Write(buffer, 0, read);

            var bytes = collected.GetBuffer();
            var length = (int)collected.Length;
            for (var i = Math.Max(0, length - read - 3); i <= length - 4; i++)
            {
                if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
                {
                    var headers = Encoding.ASCII.GetString(bytes, 0, i);
                    var rest = new byte[length - (i + 4)];
                    Array.Copy(bytes, i + 4, rest, 0, rest.Length);
                    return (headers, rest);
                }
            }
        }

        return null;
    }

    private static async Task<HttpRequest?> ReadRequestAsync(Stream stream, CancellationToken token)
    {
        var head = await ReadHeadersAsync(stream, token);
        if (head == null) return null;

        var headers = head.Value.Headers;
        var rest = head.Value.Remaining;

        var lines = headers.Split("\r\n");
        if (lines.Length == 0) return null;

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length < 2) return null;

        var method = requestLine[0].ToUpperInvariant();
        var target = requestLine[1];
        var index = target.IndexOf('?');
        var path = index < 0 ? target : target[..index];
        var queryString = index < 0 ? "" : target[(index + 1)..];

        var request = new HttpRequest
        {
            Method = method,
            Path = Unescape(path),
            QueryString = queryString
        };

        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':');
            if (separator <= 0) continue;
            request.Headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        var contentLength = 0;
        if (request.Headers.TryGetValue("Content-Length", out var lengthText))
            int.TryParse(lengthText, out contentLength);

        var body = new byte[Math.Clamp(contentLength, 0, 4 * 1024 * 1024)];
        var offset = Math.Min(rest.Length, body.Length);
        if (offset > 0) Array.Copy(rest, body, offset);

        while (offset < body.Length)
        {
            var read = await stream.ReadAsync(body.AsMemory(offset), token);
            if (read <= 0) break;
            offset += read;
        }

        request.Body = body;
        return request;
    }

    private static string Unescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch
        {
            return value;
        }
    }
}
