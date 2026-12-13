using System.Net;

namespace XboxDownload.Web.Dns;

public class ResourceRecord : Query
{
    public uint Ttl { get; init; }
    public byte[]? Data { get; init; }

    public ResourceRecord() { }

    internal ResourceRecord(DnsPacketReader reader) : base(reader)
    {
        Ttl = reader.ReadUInt32();
        var length = reader.ReadUInt16();
        Data = reader.ReadBytes(length);
    }

    public override byte[] ToBytes()
    {
        var list = new List<byte>();
        list.AddRange(base.ToBytes());
        list.AddRange(BitConverter.GetBytes(IPAddress.HostToNetworkOrder((int)Ttl)));

        if (Data != null)
        {
            list.AddRange(BitConverter.GetBytes(IPAddress.HostToNetworkOrder((short)Data.Length)));
            list.AddRange(Data);
        }
        else
        {
            list.AddRange(BitConverter.GetBytes(IPAddress.HostToNetworkOrder((short)0)));
        }

        return [.. list];
    }
}
