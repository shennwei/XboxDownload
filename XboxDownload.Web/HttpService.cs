using System.Net;
using System.Net.Sockets;
using System.Text;

namespace XboxDownload.Web;

public sealed class HttpService
{
    private readonly AppConfig _config;
    private readonly LogStore _logs;
    private readonly LinkStore _links;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private long _requests;
    private long _redirects;

    public string Error { get; private set; } = "";
    public long Requests => Interlocked.Read(ref _requests);
    public long Redirects => Interlocked.Read(ref _redirects);

    public HttpService(AppConfig config, LogStore logs, LinkStore links)
    {
        _config = config;
        _logs = logs;
        _links = links;
    }

    public string Start()
    {
        try
        {
            _listener = new TcpListener(IPAddress.Any, _config.Http.Port);
            _listener.Start(512);
        }
        catch (Exception ex)
        {
            Error = $"TCP 0.0.0.0:{_config.Http.Port} 绑定失败：{ex.Message}";
            return Error;
        }

        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));

        _logs.Add("HTTP", $"已监听 TCP 0.0.0.0:{_config.Http.Port}" +
            (string.IsNullOrWhiteSpace(_config.Http.LocalUploadPath) ? "" : $"，本地上传目录：{_config.Http.LocalUploadPath}"));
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
                client.ReceiveTimeout = 20000;
                client.SendTimeout = 20000;

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));

                var stream = client.GetStream();
                var headers = await ReadHeadersAsync(stream, timeout.Token);
                if (headers == null) return;

                var lines = headers.Split("\r\n");
                if (lines.Length == 0) return;

                var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (requestLine.Length < 2) return;

                var method = requestLine[0].ToUpperInvariant();
                var target = requestLine[1];

                string? host = null;
                var range = "";
                foreach (var line in lines.Skip(1))
                {
                    var separator = line.IndexOf(':');
                    if (separator <= 0) continue;

                    var key = line[..separator].Trim();
                    var value = line[(separator + 1)..].Trim();

                    if (key.Equals("Host", StringComparison.OrdinalIgnoreCase)) host = value;
                    else if (key.Equals("Range", StringComparison.OrdinalIgnoreCase)) range = value;
                }

                if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    if (Uri.TryCreate(target, UriKind.Absolute, out var absolute))
                    {
                        host ??= absolute.Host;
                        target = absolute.PathAndQuery;
                    }
                }

                if (string.IsNullOrWhiteSpace(host))
                {
                    await WriteResponseAsync(stream, 400, "Bad Request", "text/plain; charset=utf-8",
                        "缺少 Host 请求头", token: timeout.Token);
                    return;
                }

                var hostName = host.Trim().TrimEnd('.');
                var colon = hostName.IndexOf(':');
                if (colon > 0) hostName = hostName[..colon];
                hostName = hostName.ToLowerInvariant();

                Interlocked.Increment(ref _requests);

                var pathOnly = target.Split('?')[0];

                if (!string.IsNullOrWhiteSpace(_config.Http.LocalUploadPath) &&
                    TryGetLocalFile(pathOnly, out var localFile))
                {
                    await ServeFileAsync(stream, localFile, method == "HEAD", range, timeout.Token);
                    if (_config.Logging)
                        _logs.Add("本地上传", localFile, ClientAddress(client));
                    return;
                }

                if (DomainRules.TryGetRedirectTarget(hostName, _config.ShowDownloadLinks, out var newHost))
                {
                    var location = $"http://{newHost}{target}";
                    await WriteResponseAsync(stream, 302, "Moved Temporarily", "text/html; charset=utf-8", "",
                        $"Location: {location}\r\n", timeout.Token);

                    Interlocked.Increment(ref _redirects);
                    if (DomainRules.IsXboxComHost(hostName)) _links.Add($"http://{hostName}{target}");

                    if (_config.Logging)
                        _logs.Add("HTTP 302", location, ClientAddress(client));
                    return;
                }

                await WriteResponseAsync(stream, 404, "Not Found", "text/html; charset=utf-8",
                    "<h1>404</h1><p>Xbox 下载助手 Web 服务运行中，但该域名没有可跳转的规则。</p>" +
                    "<p>请确认设备的 DNS 已指向本机，且域名属于 Xbox / 微软商店 / PS / NS / EA / 战网。</p>",
                    token: timeout.Token);
            }
            catch
            {
                // client disconnected or timed out
            }
        }
    }

    private bool TryGetLocalFile(string requestPath, out string localPath)
    {
        localPath = "";

        try
        {
            var root = Path.GetFullPath(_config.Http.LocalUploadPath);
            var relative = Uri.UnescapeDataString(requestPath).TrimStart('/');
            if (relative.Length == 0) return false;

            var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            var candidate = Path.GetFullPath(Path.Combine(root, relative));

            if (candidate.StartsWith(rootPrefix, StringComparison.Ordinal) && File.Exists(candidate))
            {
                localPath = candidate;
                return true;
            }

            var byFileName = Path.Combine(root, Path.GetFileName(relative));
            if (File.Exists(byFileName))
            {
                localPath = byFileName;
                return true;
            }
        }
        catch
        {
            // invalid path
        }

        return false;
    }

    private static async Task ServeFileAsync(Stream stream, string filePath, bool headOnly, string rangeHeader, CancellationToken token)
    {
        await using var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);

        var length = file.Length;
        long start = 0, end = length;
        var partial = false;

        if (rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var spec = rangeHeader[6..].Split(',')[0].Trim();
            var dash = spec.IndexOf('-');
            if (dash >= 0)
            {
                var startText = spec[..dash].Trim();
                var endText = spec[(dash + 1)..].Trim();

                if (startText.Length == 0 && long.TryParse(endText, out var suffixLength))
                {
                    start = Math.Max(0, length - suffixLength);
                    partial = true;
                }
                else if (long.TryParse(startText, out var startPosition))
                {
                    start = startPosition;
                    if (long.TryParse(endText, out var endPosition)) end = endPosition + 1;
                    end = Math.Min(end, length);
                    partial = true;
                }
            }

            if (start >= length || start >= end)
            {
                await WriteResponseAsync(stream, 416, "Range Not Satisfiable", "text/html; charset=utf-8", "",
                    $"Content-Range: bytes */{length}\r\n", token);
                return;
            }
        }

        var header = new StringBuilder();
        header.Append(partial ? "HTTP/1.1 206 Partial Content\r\n" : "HTTP/1.1 200 OK\r\n");
        header.Append($"Content-Type: {ContentTypes.Get(filePath)}\r\n");
        header.Append($"Content-Length: {end - start}\r\n");
        header.Append("Accept-Ranges: bytes\r\n");
        if (partial) header.Append($"Content-Range: bytes {start}-{end - 1}/{length}\r\n");
        header.Append("Cache-Control: no-store\r\n");
        header.Append("Connection: close\r\n\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(header.ToString()), token);

        if (headOnly) return;

        file.Position = start;
        var buffer = new byte[81920];
        var remaining = end - start;

        while (remaining > 0 && !token.IsCancellationRequested)
        {
            var read = await file.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), token);
            if (read <= 0) break;

            await stream.WriteAsync(buffer.AsMemory(0, read), token);
            remaining -= read;
        }

        await stream.FlushAsync(token);
    }

    private static async Task WriteResponseAsync(
        Stream stream,
        int status,
        string reason,
        string contentType,
        string body,
        string? extraHeaders = null,
        CancellationToken token = default)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var header = new StringBuilder();
        header.Append($"HTTP/1.1 {status} {reason}\r\n");
        header.Append($"Content-Type: {contentType}\r\n");
        header.Append($"Content-Length: {bytes.Length}\r\n");
        header.Append("Cache-Control: no-store\r\n");
        header.Append("Connection: close\r\n");
        if (!string.IsNullOrEmpty(extraHeaders)) header.Append(extraHeaders);
        header.Append("\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(header.ToString()), token);
        if (bytes.Length > 0) await stream.WriteAsync(bytes, token);
        await stream.FlushAsync(token);
    }

    private static async Task<string?> ReadHeadersAsync(Stream stream, CancellationToken token)
    {
        var buffer = new byte[4096];
        using var collected = new MemoryStream(8192);

        while (collected.Length <= 64 * 1024)
        {
            var read = await stream.ReadAsync(buffer, token);
            if (read <= 0) return null;

            collected.Write(buffer, 0, read);

            var bytes = collected.GetBuffer();
            var length = (int)collected.Length;
            for (var i = Math.Max(0, length - read - 3); i <= length - 4; i++)
            {
                if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n')
                    return Encoding.ASCII.GetString(bytes, 0, i);
            }
        }

        return null;
    }

    private static string ClientAddress(TcpClient client)
    {
        try
        {
            return (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }
}

internal static class ContentTypes
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "video/mp4",
        [".mkv"] = "video/x-matroska",
        [".avi"] = "video/x-msvideo",
        [".mov"] = "video/quicktime",
        [".wmv"] = "video/x-ms-wmv",
        [".zip"] = "application/zip",
        [".rar"] = "application/vnd.rar",
        [".7z"] = "application/x-7z-compressed",
        [".bin"] = "application/octet-stream",
        [".dat"] = "application/octet-stream",
        [".exe"] = "application/octet-stream",
        [".msi"] = "application/x-msi",
        [".appx"] = "application/vnd.ms-appx",
        [".xvc"] = "application/octet-stream",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".json"] = "application/json"
    };

    public static string Get(string path)
    {
        var extension = Path.GetExtension(path);
        return Map.TryGetValue(extension, out var value) ? value : "application/octet-stream";
    }
}
