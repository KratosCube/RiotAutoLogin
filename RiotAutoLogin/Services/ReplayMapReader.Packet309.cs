using System;
using System.Buffers.Binary;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    // Only the internal clock is decoded. The discriminator bits and remainder
    // have no gameplay interpretation. Read() has already resolved the profile.
    internal static bool TryPacket309Clock(ReadOnlySpan<byte> payload, out float value)
    {
        value = default;
        if (payload.Length < 6 || (payload[0] & 1) != 0 || payload[1] is < 0x18 or > 0x1b)
            return false;
        Span<byte> decoded = stackalloc byte[4];
        for (int i = 0; i < decoded.Length; i++)
            decoded[i] = unchecked((byte)(payload[i + 2] - 0x7e));
        value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(decoded));
        return float.IsFinite(value);
    }

    internal sealed class Packet309ClockAudit
    {
        public int Observed { get; private set; }
        public int Matched { get; private set; }
        public int Unparsed { get; private set; }
        public int ClockConflicts { get; private set; }

        internal void Observe(ReadOnlySpan<byte> payload, float transportExtra)
        {
            Observed++;
            if (!TryPacket309Clock(payload, out float value)) Unparsed++;
            else if (BitConverter.SingleToInt32Bits(value) == BitConverter.SingleToInt32Bits(transportExtra)) Matched++;
            else ClockConflicts++;
        }
    }
}
