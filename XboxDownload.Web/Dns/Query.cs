using System.Net;
using System.Text;

namespace XboxDownload.Web.Dns;

public class Query
{
    public string? QueryName { get; init; }
    public QueryType QueryType { get; init; }
    public short QueryClass { get; init; }

    protected Query() { }

    internal Query(DnsPacketReader reader)
    {
        QueryName = reader.ReadDomainName();
        QueryType = (QueryType)reader.ReadUInt16();
        QueryClass = (short)reader.ReadUInt16();
    }

    public virtual byte[] ToBytes()
    {
        var list = new List<byte>();

        if (!string.IsNullOrEmpty(QueryName))
        {
            foreach (var part in QueryName.TrimEnd('.').Split('.'))
            {
                if (part.Length is 0 or > 63)
                    throw new InvalidOperationException("Invalid DNS label.");

                list.Add((byte)part.Length);
                list.AddRange(Encoding.ASCII.GetBytes(part));
            }
        }

        list.Add(0);

        list.AddRange(BitConverter.GetBytes(IPAddress.HostToNetworkOrder((short)QueryType)));
        list.AddRange(BitConverter.GetBytes(IPAddress.HostToNetworkOrder(QueryClass)));

        return [.. list];
    }
}
