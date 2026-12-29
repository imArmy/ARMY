namespace ARMY.Engine;

/// <summary>Structural packet types used by the public AMD PM4 packet encoding.</summary>
public enum Pm4PacketType : uint
{
    Type0 = 0,
    Type2 = 2,
    Type3 = 3
}

public sealed record Pm4Packet(
    Pm4PacketType Type,
    uint Header,
    uint Opcode,
    uint RegisterOffset,
    IReadOnlyList<uint> Payload,
    int DwordOffset);

public sealed record Pm4DecodeResult(
    bool IsValid,
    IReadOnlyList<Pm4Packet> Packets,
    IReadOnlyList<string> Errors);

/// <summary>
/// Bounded structural decoder for common AMD PM4 packet framing. It does not claim
/// Xbox-specific register semantics, GPU address translation, or D3D12 execution.
/// </summary>
public sealed class AmdPm4PacketDecoder
{
    public const int MaximumStreamDwords = 1_048_576;
    public const int MaximumPacketPayloadDwords = 16_384;
    private const uint TypeMask = 0xC000_0000;
    private const uint Type0 = 0x0000_0000;
    private const uint Type1 = 0x4000_0000;
    private const uint Type2 = 0x8000_0000;
    private const uint Type3 = 0xC000_0000;

    public Pm4DecodeResult Decode(ReadOnlySpan<uint> words)
    {
        var packets = new List<Pm4Packet>();
        var errors = new List<string>();
        if (words.Length > MaximumStreamDwords)
        {
            errors.Add($"Stream exceeds {MaximumStreamDwords} dwords.");
            return new(false, packets, errors);
        }

        var offset = 0;
        while (offset < words.Length)
        {
            var header = words[offset];
            var packetType = header & TypeMask;
            if (packetType == Type2)
            {
                packets.Add(new(Pm4PacketType.Type2, header, 0, 0, Array.Empty<uint>(), offset));
                offset++;
                continue;
            }

            if (packetType == Type1)
            {
                errors.Add($"Unsupported reserved Type-1 packet at dword {offset}.");
                break;
            }

            if (packetType != Type0 && packetType != Type3)
            {
                errors.Add($"Invalid packet type at dword {offset}.");
                break;
            }

            var encodedCount = (int)((header >> 16) & 0x3FFF);
            var payloadCount = encodedCount + 1;
            if (payloadCount > MaximumPacketPayloadDwords)
            {
                errors.Add($"Packet at dword {offset} exceeds the payload limit.");
                break;
            }

            var remaining = words.Length - offset - 1;
            if (payloadCount > remaining)
            {
                errors.Add($"Truncated packet at dword {offset}: expected {payloadCount} payload dwords, found {remaining}.");
                break;
            }

            var payload = words.Slice(offset + 1, payloadCount).ToArray();
            if (packetType == Type0)
            {
                var registerOffset = header & 0xFFFF;
                packets.Add(new(Pm4PacketType.Type0, header, 0, registerOffset, payload, offset));
            }
            else
            {
                var opcode = (header >> 8) & 0xFF;
                packets.Add(new(Pm4PacketType.Type3, header, opcode, 0, payload, offset));
            }

            offset += payloadCount + 1;
        }

        return new(errors.Count == 0, packets, errors);
    }
}
