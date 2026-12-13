using System.Net;
using System.Net.Sockets;
using XboxDownload.Web.Dns;

namespace XboxDownload.Web;

public sealed class DnsService
{
    private sealed class WildcardRule
    {
        public required string Suffix { get; init; }
        public required IPAddress[] V4 { get; init; }
        public required IPAddress[] V6 { get; init; }
    }

    private readonly AppConfig _config;
    private readonly LogStore _logs;

    private readonly Dictionary<string, IPAddress[]> _v4 = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IPAddress[]> _v6 = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<WildcardRule> _wildcards = [];
    private readonly HashSet<string> _blacklist = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _blockedSrv = new(DomainRules.BlockedSrv, StringComparer.OrdinalIgnoreCase);
    private readonly List<IPAddress> _upstreams = [];

    private Socket? _socket;
    private CancellationTokenSource? _cts;
    private long _queries;
    private string _answerIp = "";

    public string Error { get; private set; } = "";
    public long Queries => Interlocked.Read(ref _queries);
    public string AnswerIp => _answerIp;

    public DnsService(AppConfig config, LogStore logs)
    {
        _config = config;
        _logs = logs;
    }

    public string Start()
    {
        BuildRules();
        BuildUpstreams();

        if (!IPAddress.TryParse(_config.Dns.Listen, out var listen))
        {
            Error = $"DNS 监听地址无效：{_config.Dns.Listen}";
            return Error;
        }
        var socket = new Socket(listen.AddressFamily, SocketType.Dgram, ProtocolType.Udp);

        try
        {
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
        }
        catch
        {
            // Packet information is only used to answer with the address the client contacted us on.
        }

        try
        {
            socket.Bind(new IPEndPoint(listen, _config.Dns.Port));
        }
        catch (Exception ex)
        {
            socket.Dispose();
            Error = $"UDP {listen}:{_config.Dns.Port} 绑定失败：{ex.Message}";
            return Error;
        }

        _socket = socket;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => LoopAsync(socket, _cts.Token));

        var mode = _config.Accelerate.XboxMode == "direct" ? "直连 IP" : "HTTP 跳转";
        _logs.Add("DNS", $"已监听 UDP {listen}:{_config.Dns.Port}，Xbox 模式：{mode}" +
            (mode == "HTTP 跳转" ? $"，跳转 IP：{(_answerIp.Length > 0 ? _answerIp : "未确定（请在网页手动填写）")}" : "") +
            $"，上游：{string.Join(", ", _upstreams)}");
        return "";
    }

    public void Stop()
    {
        _cts?.Cancel();
        var socket = Interlocked.Exchange(ref _socket, null);
        try
        {
            socket?.Dispose();
        }
        catch
        {
            // ignored
        }

        _cts?.Dispose();
        _cts = null;
    }

    private void BuildRules()
    {
        _v4.Clear();
        _v6.Clear();
        _wildcards.Clear();
        _blacklist.Clear();
        _answerIp = "";

        var acc = _config.Accelerate;

        if (acc.XboxMode == "direct")
        {
            if (TryParseIps(acc.XboxGlobalIp, out var ips))
            {
                AddRange(DomainRules.XboxGlobalHosts, ips);
                AddRange(DomainRules.XboxGlobalRedirects, ips);
            }
        }
        else
        {
            var candidate = NetworkHelper.ResolveRedirectIp(_config);
            if (IPAddress.TryParse(candidate, out var redirect) &&
                redirect.AddressFamily == AddressFamily.InterNetwork)
            {
                _answerIp = candidate;
                AddRange(DomainRules.XboxGlobalHosts, [redirect]);
                AddRange(DomainRules.XboxGlobalRedirects, [redirect]);
            }
            else if (_config.Logging)
            {
                _logs.Add("DNS", "跳转模式未找到可用的本机 IPv4，Xbox 加速当前未生效；请在网页中手动填写“跳转 IP”");
            }
        }

        AddRangeIfConfigured(DomainRules.XboxCnHosts, acc.XboxCnIp);
        AddRangeIfConfigured(DomainRules.XboxAppHosts, acc.XboxAppIp);
        AddRangeIfConfigured(DomainRules.PsHosts, acc.PsIp);
        AddRangeIfConfigured(DomainRules.NsHosts, acc.NsIp);
        AddRangeIfConfigured(DomainRules.EaHosts, acc.EaIp);
        AddRangeIfConfigured(DomainRules.BattleHosts, acc.BattleIp);
        AddRangeIfConfigured(DomainRules.BattleRedirects, acc.BattleIp);

        foreach (var host in DomainRules.NsBlacklist) _blacklist.Add(host);
        foreach (var host in DomainRules.EaBlacklist) _blacklist.Add(host);

        ParseCustomHosts();

        _wildcards.Sort((a, b) => b.Suffix.Length.CompareTo(a.Suffix.Length));
    }

    private void AddRangeIfConfigured(string[] hosts, string ipList)
    {
        if (TryParseIps(ipList, out var ips)) AddRange(hosts, ips);
    }

    private void AddRange(string[] hosts, List<IPAddress> ips)
    {
        foreach (var host in hosts) Add(host, ips);
    }

    private void Add(string host, List<IPAddress> ips)
    {
        var v4 = ips.Where(x => x.AddressFamily == AddressFamily.InterNetwork).ToArray();
        var v6 = ips.Where(x => x.AddressFamily == AddressFamily.InterNetworkV6).ToArray();

        if (v4.Length > 0) _v4[host] = v4;
        if (v6.Length > 0) _v6[host] = v6;
    }

    private void AddWildcard(string suffix, List<IPAddress> ips)
    {
        if (!suffix.StartsWith('.')) suffix = "." + suffix;

        _wildcards.Add(new WildcardRule
        {
            Suffix = suffix,
            V4 = ips.Where(x => x.AddressFamily == AddressFamily.InterNetwork).ToArray(),
            V6 = ips.Where(x => x.AddressFamily == AddressFamily.InterNetworkV6).ToArray()
        });
    }

    private void ParseCustomHosts()
    {
        foreach (var rawLine in _config.CustomHosts.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var commentIndex = line.IndexOf('#');
            if (commentIndex >= 0) line = line[..commentIndex].Trim();
            if (line.Length == 0) continue;

            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2) continue;

            if (!TryParseIps(parts[0], out var ips)) continue;

            foreach (var rawHost in parts.Skip(1))
            {
                var host = rawHost.Trim().TrimEnd('.').ToLowerInvariant();
                if (host.Length == 0) continue;

                if (host.StartsWith('*'))
                {
                    var suffix = host.TrimStart('*');
                    if (suffix.StartsWith('.'))
                    {
                        AddWildcard(suffix, ips);
                    }
                    else
                    {
                        Add(suffix, ips);
                        AddWildcard("." + suffix, ips);
                    }
                }
                else if (host.StartsWith('.'))
                {
                    AddWildcard(host, ips);
                }
                else
                {
                    Add(host, ips);
                }
            }
        }
    }

    private static bool TryParseIps(string? value, out List<IPAddress> ips)
    {
        ips = [];
        foreach (var item in ConfigValidator.SplitList(value ?? ""))
            if (IPAddress.TryParse(item, out var ip))
                ips.Add(ip);
        return ips.Count > 0;
    }

    private void BuildUpstreams()
    {
        _upstreams.Clear();

        foreach (var item in ConfigValidator.SplitList(_config.Dns.Upstream))
            if (IPAddress.TryParse(item, out var ip))
                _upstreams.Add(ip);

        if (_upstreams.Count > 0) return;

        foreach (var ip in ReadResolvConf())
        {
            if (IPAddress.IsLoopback(ip)) continue;
            if (_upstreams.Any(x => x.Equals(ip))) continue;
            _upstreams.Add(ip);
        }

        if (_upstreams.Count == 0)
        {
            _upstreams.Add(IPAddress.Parse("223.5.5.5"));
            _upstreams.Add(IPAddress.Parse("119.29.29.29"));
        }
    }

    private static IEnumerable<IPAddress> ReadResolvConf()
    {
        string[] lines;
        try
        {
            lines = File.ReadAllLines("/etc/resolv.conf");
        }
        catch
        {
            return [];
        }

        var result = new List<IPAddress>();
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("nameserver", StringComparison.OrdinalIgnoreCase)) continue;

            var parts = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (IPAddress.TryParse(parts[1], out var ip)) result.Add(ip);
        }

        return result;
    }

    private async Task LoopAsync(Socket socket, CancellationToken token)
    {
        var buffer = new byte[4096];
        var template = new IPEndPoint(IPAddress.Any, 0);

        while (!token.IsCancellationRequested)
        {
            SocketReceiveMessageFromResult result;
            try
            {
                result = await socket.ReceiveMessageFromAsync(buffer, SocketFlags.None, template, token);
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

            var data = buffer.AsSpan(0, result.ReceivedBytes).ToArray();
            var client = result.RemoteEndPoint is IPEndPoint remote
                ? new IPEndPoint(remote.Address, remote.Port)
                : result.RemoteEndPoint;
            var destination = result.PacketInformation.Address;

            _ = HandleAsync(socket, data, client, destination, token);
        }
    }

    private async Task HandleAsync(Socket socket, byte[] data, EndPoint client, IPAddress destination, CancellationToken token)
    {
        try
        {
            Interlocked.Increment(ref _queries);

            var message = new DnsMessage(data, data.Length);
            if (message is not { Qr: 0, Opcode: 0, Queries.Count: 1 })
            {
                await ForwardAsync(socket, data, client, token);
                return;
            }

            var query = message.Queries[0];
            var name = (query.QueryName ?? "").TrimEnd('.').ToLowerInvariant();

            if (name.Length == 0 || query.QueryClass != 1)
            {
                await ForwardAsync(socket, data, client, token);
                return;
            }

            switch (query.QueryType)
            {
                case QueryType.A when IsRedirectHost(name):
                    {
                        var redirectAddress = ResolveRedirectAddress(destination) ?? IPAddress.Parse(_answerIp);
                        await SendAnswerAsync(socket, message, client, name, QueryType.A, [redirectAddress], token);
                        return;
                    }

                case QueryType.A when TryResolve(name, QueryType.A, out var v4):
                    await SendAnswerAsync(socket, message, client, name, QueryType.A, v4, token);
                    return;

                case QueryType.AAAA when _config.FilterIpv6:
                    await SendAnswerAsync(socket, message, client, name, QueryType.AAAA, [], token);
                    return;

                case QueryType.AAAA when TryResolve(name, QueryType.AAAA, out var v6):
                    await SendAnswerAsync(socket, message, client, name, QueryType.AAAA, v6, token);
                    return;

                case QueryType.SRV when _blockedSrv.Contains(name):
                    await SendAnswerAsync(socket, message, client, name, QueryType.SRV, [], token);
                    if (_config.Logging) _logs.Add("DNS", $"SRV {name} -> 已屏蔽", ClientAddress(client));
                    return;
            }

            await ForwardAsync(socket, data, client, token);
        }
        catch (Exception ex)
        {
            if (_config.Logging) _logs.Add("DNS", "查询处理失败：" + ex.Message, ClientAddress(client));
        }
    }

    private bool IsRedirectHost(string name) =>
        _config.Accelerate.XboxMode != "direct" &&
        _answerIp.Length > 0 &&
        DomainRules.IsXboxComHost(name);

    private static IPAddress? ResolveRedirectAddress(IPAddress destination)
    {
        if (destination.AddressFamily != AddressFamily.InterNetwork) return null;
        if (IPAddress.IsLoopback(destination) || destination.Equals(IPAddress.Any)) return null;

        var bytes = destination.GetAddressBytes();
        if (bytes[0] == 169 && bytes[1] == 254) return null;

        return destination;
    }

    private bool TryResolve(string name, QueryType type, out List<IPAddress> result)
    {
        result = [];

        if (_blacklist.Contains(name))
        {
            if (type == QueryType.A) result.Add(IPAddress.Any);
            return true;
        }

        var map = type == QueryType.A ? _v4 : _v6;
        if (map.TryGetValue(name, out var exact) && exact.Length > 0)
        {
            result.AddRange(exact);
            return true;
        }

        foreach (var wildcard in _wildcards)
        {
            if (!name.EndsWith(wildcard.Suffix, StringComparison.OrdinalIgnoreCase)) continue;

            var addresses = type == QueryType.A ? wildcard.V4 : wildcard.V6;
            if (addresses.Length == 0) continue;

            result.AddRange(addresses);
            return true;
        }

        return false;
    }

    private async Task SendAnswerAsync(
        Socket socket,
        DnsMessage query,
        EndPoint client,
        string name,
        QueryType type,
        List<IPAddress> addresses,
        CancellationToken token)
    {
        query.SetResponseRecords(addresses.Select(ip => new ResourceRecord
        {
            QueryName = name,
            Data = ip.GetAddressBytes(),
            Ttl = 100,
            QueryClass = 1,
            QueryType = type
        }).ToList());

        await socket.SendToAsync(query.ToBytes(), SocketFlags.None, client, token);

        if (!_config.Logging) return;

        var answers = addresses.Count == 0
            ? "无记录"
            : string.Join(", ", addresses.Select(x => x.ToString()));
        _logs.Add("DNS", $"{type.ToString()} {name} -> {answers}", ClientAddress(client));
    }

    private async Task ForwardAsync(Socket socket, byte[] data, EndPoint client, CancellationToken token)
    {
        foreach (var upstream in _upstreams)
        {
            try
            {
                using var udp = new UdpClient(upstream.AddressFamily);
                await udp.SendAsync(data, new IPEndPoint(upstream, 53), token);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromMilliseconds(2500));

                var response = await udp.ReceiveAsync(timeout.Token);
                if (response.Buffer.Length == 0) continue;

                await socket.SendToAsync(response.Buffer, SocketFlags.None, client, token);
                return;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                // try the next upstream server
            }
        }

        if (_config.Logging)
            _logs.Add("DNS", $"上游 DNS 无响应：{string.Join(", ", _upstreams)}", ClientAddress(client));
    }

    private static string ClientAddress(EndPoint client) =>
        client is IPEndPoint endpoint ? endpoint.Address.ToString() : "";
}
