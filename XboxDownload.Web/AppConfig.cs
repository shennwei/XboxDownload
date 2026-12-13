using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace XboxDownload.Web;

public sealed class AppConfig
{
    public WebSettings Web { get; set; } = new();
    public DnsSettings Dns { get; set; } = new();
    public HttpSettings Http { get; set; } = new();
    public AccelerateSettings Accelerate { get; set; } = new();
    public string CustomHosts { get; set; } = "";
    public bool ShowDownloadLinks { get; set; } = true;
    public bool FilterIpv6 { get; set; } = true;
    public bool Logging { get; set; } = true;
}

public sealed class WebSettings
{
    public int Port { get; set; } = 8080;
    public string Password { get; set; } = "";
}

public sealed class DnsSettings
{
    public bool Enabled { get; set; } = true;
    public int Port { get; set; } = 53;
    public string Listen { get; set; } = "0.0.0.0";
    /// <summary>Comma separated upstream DNS servers. Empty = auto (read /etc/resolv.conf).</summary>
    public string Upstream { get; set; } = "";
}

public sealed class HttpSettings
{
    public bool Enabled { get; set; } = true;
    public int Port { get; set; } = 80;
    /// <summary>Optional directory that is exposed to the console for local upload.</summary>
    public string LocalUploadPath { get; set; } = "";
}

public sealed class AccelerateSettings
{
    /// <summary>redirect = DNS points Xbox COM domains to this host, HTTP 302 to CN domain. direct = DNS answers COM domains with the CDN IP directly.</summary>
    public string XboxMode { get; set; } = "redirect";

    /// <summary>IP handed out for redirect mode. Empty = use the address the DNS request was received on.</summary>
    public string RedirectIp { get; set; } = "";

    public string XboxGlobalIp { get; set; } = "";
    public string XboxCnIp { get; set; } = "";
    public string XboxAppIp { get; set; } = "";
    public string PsIp { get; set; } = "";
    public string NsIp { get; set; } = "";
    public string EaIp { get; set; } = "";
    public string BattleIp { get; set; } = "";
}

[JsonSerializable(typeof(AppConfig))]
internal partial class ConfigJsonContext : JsonSerializerContext
{
}

internal static class ConfigJson
{
    private static readonly ConfigJsonContext Context = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });

    public static AppConfig Deserialize(string json) =>
        JsonSerializer.Deserialize(json, Context.AppConfig) ?? new AppConfig();

    public static string Serialize(AppConfig config) =>
        JsonSerializer.Serialize(config, Context.AppConfig);
}

public sealed class ConfigStore(string path)
{
    public string Path { get; } = path;

    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(Path)) return new AppConfig();
            var config = ConfigJson.Deserialize(File.ReadAllText(Path));
            ConfigValidator.Normalize(config);
            var error = ConfigValidator.Validate(config);
            if (error != null)
                Console.Error.WriteLine($"配置文件校验未通过：{error}（仍会尝试启动，可在网页中修正）");
            return config;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"读取配置失败，使用默认配置: {ex.Message}");
            return new AppConfig();
        }
    }

    public string? Save(AppConfig config)
    {
        try
        {
            var directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var temporary = Path + ".tmp";
            File.WriteAllText(temporary, ConfigJson.Serialize(config));
            File.Move(temporary, Path, true);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}

public static class ConfigValidator
{
    public static void Normalize(AppConfig config)
    {
        config.Accelerate.XboxMode = string.Equals(config.Accelerate.XboxMode, "direct", StringComparison.OrdinalIgnoreCase)
            ? "direct"
            : "redirect";
        config.Dns.Listen = string.IsNullOrWhiteSpace(config.Dns.Listen) ? "0.0.0.0" : config.Dns.Listen.Trim();
        config.CustomHosts ??= "";
        config.Web.Password ??= "";
        config.Dns.Upstream ??= "";
        config.Http.LocalUploadPath ??= "";
        config.Accelerate.RedirectIp = (config.Accelerate.RedirectIp ?? "").Trim();
    }

    public static string? Validate(AppConfig config)
    {
        Normalize(config);

        if (config.Web.Port is < 1 or > 65535) return "网页端口必须在 1-65535 之间";
        if (config.Dns.Port is < 1 or > 65535) return "DNS 端口必须在 1-65535 之间";
        if (config.Http.Port is < 1 or > 65535) return "HTTP 端口必须在 1-65535 之间";
        if (config.Http.Port == config.Web.Port) return "HTTP 端口不能和网页端口相同";

        if (!IPAddress.TryParse(config.Dns.Listen, out _)) return "DNS 监听地址无效";

        foreach (var upstream in SplitList(config.Dns.Upstream))
            if (!IPAddress.TryParse(upstream, out _)) return $"上游 DNS 无效：{upstream}";

        if (config.Accelerate.RedirectIp.Length > 0)
        {
            if (!IPAddress.TryParse(config.Accelerate.RedirectIp, out var redirect) ||
                redirect.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                return "跳转 IP 必须是 IPv4 地址";
        }

        var ipFields = new (string Name, string Value)[]
        {
            ("Xbox 全球 CDN", config.Accelerate.XboxGlobalIp),
            ("Xbox 国内 CDN", config.Accelerate.XboxCnIp),
            ("微软商店", config.Accelerate.XboxAppIp),
            ("PlayStation", config.Accelerate.PsIp),
            ("Nintendo Switch", config.Accelerate.NsIp),
            ("EA", config.Accelerate.EaIp),
            ("战网", config.Accelerate.BattleIp)
        };

        foreach (var (name, value) in ipFields)
        {
            foreach (var ip in SplitList(value))
                if (!IPAddress.TryParse(ip, out _)) return $"{name} IP 无效：{ip}";
        }

        return null;
    }

    public static string[] SplitList(string value) =>
        value.Split([',', '，', ';', '；', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
