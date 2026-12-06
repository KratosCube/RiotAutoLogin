using System;
using System.Collections.Generic;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private static readonly byte[] FarsightWardName = Convert.FromHexString("6cd7ee2cca0ac60cb71fca8e");
    private static readonly byte[] FarsightVariantA = Convert.FromHexString("3eac1101f313fff305d1fb0d");
    private static readonly byte[] FarsightVariantB = Convert.FromHexString("810c70405676425644303e6c");

    private static void ReadInventoryItem(double time, ReadOnlySpan<byte> payload,
        List<ReplayItemObservation> items)
    {
        int idOffset = payload.Length switch { 7 or 10 => 4, 11 or 14 or 15 => 8, _ => -1 };
        if (idOffset < 0) return;

        int low = DecodeItemByte(payload[idOffset]);
        int high = DecodeItemByte(payload[idOffset + 1]);
        if ((low & 0x80) == 0 || high is < 1 or > 127) return;

        int itemId = (low & 0x7f) | (high << 7);
        // Only the compact trinket branch has an independently confirmed slot.
        int? slot = (payload.Length is 7 or 11) && payload[^1] == 0xf6 &&
            itemId is 3340 or 3363 or 3364 ? 6 : null;
        items.Add(new(time, itemId, slot));
    }

    private static int DecodeItemByte(byte encoded) => ((encoded + 23) & 255) ^ 0x0f;

    private static string WardType(ReadOnlySpan<byte> name, ReplayItemObservation[] items, double time)
    {
        switch (name[0])
        {
            case 0x40:
            case 0x83:
                return "Control ward";
            case 0xda:
            case 0x42:
            case 0x85:
                return "Trinket ward";
            case 0xf2:
            case 0x7d:
            case 0x3a:
                return "Support ward";
        }

        if (name.StartsWith(FarsightWardName)) return "Farsight ward";
        if (!name.StartsWith(FarsightVariantA) && !name.StartsWith(FarsightVariantB))
            return "Unknown ward";

        // The two alternate literals were observed only after a confirmed
        // Farsight assignment. Do not extrapolate the ending inventory backward.
        for (int i = items.Length - 1; i >= 0; i--)
            if (items[i].Time <= time && items[i].Slot == 6)
                return items[i].ItemId == 3363 ? "Farsight ward" : "Unknown ward";

        return "Unknown ward";
    }
}
