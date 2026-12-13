namespace XboxDownload.Web.Dns;

public enum QueryType
{
    A = 1,
    NS = 2,
    CNAME = 5,
    MX = 15,
    TXT = 16,
    AAAA = 28,
    SRV = 33,
    HTTPS = 65,
    ANY = 255
}
