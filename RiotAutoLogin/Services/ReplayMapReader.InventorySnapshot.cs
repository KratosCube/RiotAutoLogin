using System;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private static readonly byte[] FixedInventoryPrefix = [0x44, 0x10, 0xba, 0x6f];

    private static int[]? ReadInventorySnapshot(ReadOnlySpan<byte> payload)
    {
        if (payload.Length is < 3 or > 256 || payload[0] != 0x31 || payload[1] != 0x18 ||
            (payload[2] & 0xcb) != 0x80) return null;

        int entries = 2 + ((payload[2] & 4) >> 2) + ((payload[2] & 32) >> 4) + ((payload[2] & 16) >> 2);
        int[]? decoded = null;
        int budget = 8192;
        Span<int> slots = stackalloc int[9];
        slots.Clear();
        return SearchInventoryEntries(payload, 3, entries, slots.Length, slots, ref decoded, ref budget)
            ? decoded
            : null;
    }

    // Some entry prefixes and tails contain additional state. Keep them opaque
    // and accept only full-consumption parses with one consistent slot result.
    private static bool SearchInventoryEntries(ReadOnlySpan<byte> data, int start, int left, int upperSlot,
        Span<int> slots, ref int[]? decoded, ref int budget)
    {
        if (--budget < 0) return false;
        if (left == 0)
        {
            if (start != data.Length) return true;
            if (decoded == null) decoded = slots.ToArray();
            return slots.SequenceEqual(decoded);
        }

        int lastHeader = Math.Min(start + 128, data.Length - 6 - (left - 1) * 10);
        bool fixedPrefix = start + 4 <= data.Length && data[start..(start + 4)].SequenceEqual(FixedInventoryPrefix);
        for (int at = start + 4; at <= lastHeader; at++)
        {
            byte header = data[at];
            if ((header & 0x7f) is not (1 or 7 or 9 or 15 or 17 or 23 or 39 or 57 or 63) ||
                (data[at + 2] >> 4) != 9 || !TryReadItemId(data[(at + 3)..], out int itemId)) continue;

            int tail = at + 5;
            int? candidate = InlineItemSlot(data[at + 1] & 7) ?? DynamicItemSlot(data[tail]);
            if (candidate is not int slot || slot >= upperSlot || slot < left - 1) continue;
            if (slot != 6 && (data[start] != 0x44 || (fixedPrefix && at != start + 4))) continue;

            slots[slot] = itemId;
            if (header is 0x27 or 0xa7 && slot >= 6)
            {
                if (!SearchInventoryEntries(data, tail + 1, left - 1, slot, slots, ref decoded, ref budget))
                    return false;
            }
            else
            {
                int limit = Math.Min(tail + 40, data.Length - (left - 1) * 10);
                for (int end = tail + 4; end <= limit; end++)
                    if (data[end - 1] == 0xfd &&
                        !SearchInventoryEntries(data, end, left - 1, slot, slots, ref decoded, ref budget))
                        return false;
            }
            slots[slot] = 0;
        }
        return true;
    }
}
