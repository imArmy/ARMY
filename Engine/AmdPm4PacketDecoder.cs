namespace ARMY.Engine;

/// <summary>Structural packet types used by the public AMD PM4 packet encoding.</summary>
public enum Pm4PacketType : uint
{
    Type0 = 0,
    Type2 = 2,
    Type3 = 3
}

public enum Pm4OpcodeClass
{
    Other,
    NoOp,
    Dispatch,
    Draw,
    RegisterWrite,
    IndirectBuffer,
    Synchronization
}

public sealed record Pm4OpcodeInfo(uint Opcode, string Name, Pm4OpcodeClass Class);

public sealed record Pm4Packet(
    Pm4PacketType Type,
    uint Header,
    uint Opcode,
    uint RegisterOffset,
    IReadOnlyList<uint> Payload,
    int DwordOffset)
{
    public Pm4OpcodeInfo? KnownOpcode { get; init; }
}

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

    private static readonly IReadOnlyDictionary<uint, Pm4OpcodeInfo> OpcodeCatalog =
        new Dictionary<uint, Pm4OpcodeInfo>
        {
            [0x10] = new(0x10, "NOP", Pm4OpcodeClass.NoOp),
            [0x15] = new(0x15, "DISPATCH_DIRECT", Pm4OpcodeClass.Dispatch),
            [0x16] = new(0x16, "DISPATCH_INDIRECT", Pm4OpcodeClass.Dispatch),
            [0x24] = new(0x24, "DRAW_INDIRECT", Pm4OpcodeClass.Draw),
            [0x25] = new(0x25, "DRAW_INDEX_INDIRECT", Pm4OpcodeClass.Draw),
            [0x27] = new(0x27, "DRAW_INDEX_2", Pm4OpcodeClass.Draw),
            [0x2D] = new(0x2D, "DRAW_INDEX_AUTO", Pm4OpcodeClass.Draw),
            [0x3C] = new(0x3C, "WAIT_REG_MEM", Pm4OpcodeClass.Synchronization),
            [0x3F] = new(0x3F, "INDIRECT_BUFFER", Pm4OpcodeClass.IndirectBuffer),
            [0x42] = new(0x42, "PFP_SYNC_ME", Pm4OpcodeClass.Synchronization),
            [0x69] = new(0x69, "SET_CONTEXT_REG", Pm4OpcodeClass.RegisterWrite),
            [0x76] = new(0x76, "SET_SH_REG", Pm4OpcodeClass.RegisterWrite)
        };

    public static bool TryGetOpcodeInfo(uint opcode, out Pm4OpcodeInfo? info) =>
        OpcodeCatalog.TryGetValue(opcode, out info);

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
                if ((header & 0x3FFF_FFFF) != 0)
                {
                    errors.Add($"Type-2 packet at dword {offset} contains non-zero reserved bits.");
                    break;
                }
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
                OpcodeCatalog.TryGetValue(opcode, out var opcodeInfo);
                packets.Add(new Pm4Packet(Pm4PacketType.Type3, header, opcode, 0, payload, offset)
                {
                    KnownOpcode = opcodeInfo
                });
            }

            offset += payloadCount + 1;
        }

        return new(errors.Count == 0, packets, errors);
    }
}
