using System;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    // One code per champion in the roster order established for this build.
    private static readonly byte[] DamageSourceCodes =
        { 0x71, 0x00, 0x3e, 0xb9, 0xd6, 0xe8, 0xce, 0xb1, 0xcd, 0x95 };
    private static readonly byte[] DamageTargetChampionCodes =
        { 0xce, 0x90, 0xeb, 0x3a, 0x66, 0xc8, 0x8e, 0xde, 0x18, 0xc7 };

    private static int DamageTargetCode(uint entity) => IsPlayer(entity)
        ? DamageTargetChampionCodes[Index(entity)]
        : entity switch
        {
            0x4000012b => 0x56, 0x4000012d => 0x78, 0x4000012e => 0x82, 0x4000012f => 0x21,
            0x40000130 => 0x1f, 0x40000131 => 0x9d, 0x40000132 => 0x71, 0x40000134 => 0x93,
            0x40000135 => 0xee, 0x40000136 => 0x5d, 0x40000137 => 0x04, 0x40000139 => 0xdc,
            0x4000013a => 0x0c, 0x4000013b => 0x9b, 0x4000013d => 0x30, 0x4000013e => 0x47,
            0x40000140 => 0x1c, 0x40000143 => 0x8b, 0x40000144 => 0x5b, 0x40000145 => 0x1d,
            0x40000146 => 0x27, 0x40000147 => 0x08, 0x40000148 => 0x63, 0x40000149 => 0xa1,
            0x4000014a => 0x7f, 0x4000014b => 0x2a, 0x4000014e => 0xe8, 0x4000014f => 0x79,
            _ => -1
        };

    private static int ReadDamageSource(uint target, ReadOnlySpan<byte> payload)
    {
        int targetCode = DamageTargetCode(target);
        if (targetCode < 0) return -1;

        for (int offset = 8; offset <= 9; offset++)
        {
            if (payload.Length - offset - 5 is < 3 or > 5) continue;
            if (payload[offset] == targetCode && payload[offset + 1] == 0xd1 &&
                payload[offset + 2] == 0x51 && payload[offset + 4] == 0x25)
                return Array.IndexOf(DamageSourceCodes, payload[offset + 3]);
        }
        return -1;
    }
}
