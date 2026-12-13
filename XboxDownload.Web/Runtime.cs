namespace XboxDownload.Web;

public sealed class Runtime
{
    private readonly object _gate = new();
    private readonly ConfigStore _store;

    public Runtime(ConfigStore store)
    {
        _store = store;
        Config = store.Load();
        DetectedIp = NetworkHelper.DetectLocalIpv4();
    }

    public AppConfig Config { get; private set; }
    public LogStore Logs { get; } = new();
    public LinkStore Links { get; } = new();

    public DnsService? Dns { get; private set; }
    public HttpService? Http { get; private set; }
    public string DnsError { get; private set; } = "";
    public string HttpError { get; private set; } = "";
    public string SaveError { get; private set; } = "";
    public string ConfigPath => _store.Path;
    public DateTime StartedAt { get; } = DateTime.UtcNow;
    public string DetectedIp { get; private set; }

    public void Start()
    {
        lock (_gate) StartCore();
    }

    public void Stop()
    {
        lock (_gate) StopCore();
    }

    public void Restart()
    {
        lock (_gate) StartCore();
    }

    public void Apply(AppConfig config)
    {
        lock (_gate)
        {
            Config = config;
            SaveError = _store.Save(config) ?? "";
            if (SaveError.Length > 0) Logs.Add("配置", "保存配置失败：" + SaveError);
            StartCore();
        }
    }

    private void StartCore()
    {
        StopCore();

        DetectedIp = NetworkHelper.DetectLocalIpv4();

        if (Config.Dns.Enabled)
        {
            Dns = new DnsService(Config, Logs);
            DnsError = Dns.Start();
            if (DnsError.Length > 0) Logs.Add("DNS", DnsError);
        }

        if (Config.Http.Enabled)
        {
            Http = new HttpService(Config, Logs, Links);
            HttpError = Http.Start();
            if (HttpError.Length > 0) Logs.Add("HTTP", HttpError);
        }

        Logs.Add("服务", $"服务已启动（本机 IPv4：{(DetectedIp.Length > 0 ? DetectedIp : "未检测到")}）");
    }

    private void StopCore()
    {
        Dns?.Stop();
        Dns = null;
        DnsError = "";

        Http?.Stop();
        Http = null;
        HttpError = "";
    }
}
