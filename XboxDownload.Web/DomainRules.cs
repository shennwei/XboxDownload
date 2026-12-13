namespace XboxDownload.Web;

/// <summary>
/// Domain rules shared with the desktop edition (XboxDownload/Services/DnsMappingGenerator.cs).
/// </summary>
public static class DomainRules
{
    public static readonly string[] XboxGlobalHosts =
    [
        "assets1.xboxlive.com", "assets2.xboxlive.com",
        "xvcf1.xboxlive.com", "xvcf2.xboxlive.com",
        "d1.xboxlive.com", "d2.xboxlive.com",
        "dlassets.xboxlive.com", "dlassets2.xboxlive.com"
    ];

    public static readonly string[] XboxGlobalRedirects =
    [
        "5.xb.delivery.microsoft.com",
        "assets1.xboxlive.com.edgesuite.net",
        "cl-glcb907925.gcdn.co",
        "fg.microsoft.map.fastly.net"
    ];

    public static readonly string[] XboxCnHosts =
    [
        "assets1.xboxlive.cn", "assets2.xboxlive.cn",
        "d1.xboxlive.cn", "d2.xboxlive.cn",
        "dlassets.xboxlive.cn", "dlassets2.xboxlive.cn"
    ];

    public static readonly string[] XboxAppHosts =
    [
        "dl.delivery.mp.microsoft.com",
        "tlu.dl.delivery.mp.microsoft.com",
        "1d.tlu.dl.delivery.mp.microsoft.com"
    ];

    public static readonly string[] PsHosts =
    [
        "gst.prod.dl.playstation.net",
        "gs2.ww.prod.dl.playstation.net",
        "zeus.dl.playstation.net",
        "ares.dl.playstation.net"
    ];

    public static readonly string[] NsHosts =
    [
        "atum.hac.lp1.d4c.nintendo.net",
        "nemof.p01.lp1.nemo.srv.nintendo.net",
        "nemof.hac.lp1.nemo.srv.nintendo.net",
        "ctest-ul.p01.lp1.ctest.srv.nintendo.net",
        "ctest-dl.p01.lp1.ctest.srv.nintendo.net",
        "ctest-ul-lp1.cdn.nintendo.net",
        "ctest-dl-lp1.cdn.nintendo.net"
    ];

    public static readonly string[] NsBlacklist =
    [
        "atum-eda.hac.lp1.d4c.nintendo.net",
        "atum-4ff.hac.lp1.d4c.nintendo.net"
    ];

    public static readonly string[] EaHosts =
    [
        "origin-a.akamaihd.net"
    ];

    public static readonly string[] EaBlacklist =
    [
        "prod.cloudflare.cdn.ea.com",
        "ssl-lvlt.cdn.ea.com"
    ];

    public static readonly string[] BattleHosts =
    [
        "downloader.battle.net",
        "blzddist1-a.akamaihd.net",
        "level3.blizzard.com"
    ];

    public static readonly string[] BattleRedirects =
    [
        "us.cdn.blizzard.com",
        "eu.cdn.blizzard.com",
        "kr.cdn.blizzard.com",
        "blizzard.gcdn.cloudn.co.kr",
        "level3.ssl.blizzard.com"
    ];

    public static readonly string[] BlockedSrv =
    [
        "assets-srvs.xboxlive.com",
        "assets-srvs-net.trafficmanager.net",
        "assets-srvs-apac.delivery.microsoft.com",
        "assets-srvs-na.delivery.microsoft.com"
    ];

    private static readonly HashSet<string> XboxComHosts =
        new(XboxGlobalHosts.Concat(XboxGlobalRedirects), StringComparer.OrdinalIgnoreCase);

    public static bool IsXboxComHost(string host) => XboxComHosts.Contains(host);

    /// <summary>
    /// Maps an Xbox download host to the domestic (CN) equivalent that should be used in the HTTP 302 response.
    /// </summary>
    public static bool TryGetRedirectTarget(string host, bool showDownloadLinks, out string target)
    {
        target = "";
        switch (host)
        {
            case "xvcf1.xboxlive.com":
            case "assets1.xboxlive.com":
            case "d1.xboxlive.com":
                target = showDownloadLinks ? "assets2.xboxlive.cn" : "assets1.xboxlive.cn";
                return true;

            case "xvcf2.xboxlive.com":
            case "assets2.xboxlive.com":
            case "d2.xboxlive.com":
                target = "assets2.xboxlive.cn";
                return true;

            case "dlassets.xboxlive.com":
                target = showDownloadLinks ? "dlassets2.xboxlive.cn" : "dlassets.xboxlive.cn";
                return true;

            case "dlassets2.xboxlive.com":
                target = "dlassets2.xboxlive.cn";
                return true;

            case "assets1.xboxlive.cn":
            case "d1.xboxlive.cn":
                if (!showDownloadLinks) return false;
                target = "assets2.xboxlive.cn";
                return true;

            case "dlassets.xboxlive.cn":
                if (!showDownloadLinks) return false;
                target = "dlassets2.xboxlive.cn";
                return true;

            case "5.xb.delivery.microsoft.com":
            case "assets1.xboxlive.com.edgesuite.net":
            case "cl-glcb907925.gcdn.co":
            case "fg.microsoft.map.fastly.net":
                target = "assets2.xboxlive.cn";
                return true;

            case "us.cdn.blizzard.com":
            case "eu.cdn.blizzard.com":
            case "kr.cdn.blizzard.com":
            case "blizzard.gcdn.cloudn.co.kr":
                target = "blzddist1-a.akamaihd.net";
                return true;

            default:
                return false;
        }
    }
}
