using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Services;

internal static partial class ReplayMapReader
{
    private static readonly byte[] FarsightWardName = Convert.FromHexString("6cd7ee2cca0ac60cb71fca8e");
    private static readonly byte[] FarsightVariantA = Convert.FromHexString("3eac1101f313fff305d1fb0d");
    private static readonly byte[] FarsightVariantB = Convert.FromHexString("810c70405676425644303e6c");

    private static void ReadInventoryPacket(int packet, double time, ReadOnlySpan<byte> payload,
        List<ReplayInventoryEvent> events)
    {
        switch (packet)
        {
            case 840:
            {
                int offset = payload.Length switch { 7 or 10 => 4, 11 or 14 or 15 => 8, _ => -1 };
                if (offset < 0 || !TryReadItemId(payload[offset..], out int itemId)) return;
                int selector = payload[offset - 2] & 7;
                int? slot = InlineItemSlot(selector);
                if (slot == null && payload.Length is 7 or 11 or 15)
                    slot = DynamicItemSlot(payload[offset + 2]);
                double? value = payload.Length is 10 or 14 or 15
                    ? ReadReportedItemValue(payload[^4..]) : null;
                events.Add(new(time, ReplayInventoryEventKind.Set, slot, ItemId: itemId,
                    ReportedGoldValue: value));
                break;
            }
            case 797:
            {
                if (payload.Length is not (6 or 7) || (payload[0] & 7) != 0 ||
                    payload[1] is not (0xe4 or 0xe5 or 0xe7)) return;
                int selector = (payload[0] >> 3) & 7;
                int? inline = InlineItemSlot(selector);
                int? slot = payload.Length == 6 ? inline :
                    inline == null ? DynamicItemSlot(payload[^1]) : null;
                if (slot != null) events.Add(new(time, ReplayInventoryEventKind.Clear, slot));
                break;
            }
            case 226:
            {
                if (payload.Length is not (1 or 2) ||
                    (payload[0] & 0xc0) != 0) return;
                int? from = InlineItemSlot(payload[0] & 7);
                int? to = ((payload[0] >> 3) & 7) switch
                {
                    5 when payload.Length == 1 => 2,
                    7 when payload.Length == 1 => 1,
                    0 or 2 or 3 when payload.Length == 2 && payload[1] is 0xf4 or 0xf5 =>
                        DecodeItemByte(payload[1]),
                    _ => null
                };
                if (from != null && to != null && from != to)
                    events.Add(new(time, ReplayInventoryEventKind.Swap, from, OtherSlot: to));
                break;
            }
            case 415:
            case 1214:
                if (ReadInventorySnapshot(payload) is int[] snapshot)
                    events.Add(new(time, ReplayInventoryEventKind.Snapshot, Items: snapshot));
                break;
        }
    }

    private static int? InlineItemSlot(int selector) => selector switch { 5 => 0, 1 => 1, 7 => 2, _ => null };

    private static int? DynamicItemSlot(byte value) => value switch
    {
        0x9e => 3, 0x24 => 4, 0x50 => 5, 0xf6 => 6, 0x78 => 7, 0x83 => 8, _ => null
    };

    // This is the recorded item value, often the full shop price. A recipe
    // can consume components and spend less, and a loot token can pay gold.
    private static double? ReadReportedItemValue(ReadOnlySpan<byte> raw)
    {
        Span<byte> decoded = stackalloc byte[4];
        for (int i = 0; i < decoded.Length; i++)
        {
            int adjusted = (raw[i] + 3) & 255;
            decoded[i] = (byte)(((adjusted & 0x55) << 1) | ((adjusted & 0xaa) >> 1));
        }
        float value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(decoded));
        return float.IsFinite(value) && value is >= 0 and <= 100_000 ? value : null;
    }

    private static int DecodeItemByte(byte encoded) => ((encoded + 23) & 255) ^ 0x0f;

    private static bool TryReadItemId(ReadOnlySpan<byte> input, out int itemId)
    {
        int low = DecodeItemByte(input[0]), high = DecodeItemByte(input[1]);
        itemId = (low & 0x7f) | (high << 7);
        return (low & 0x80) != 0 && high is >= 1 and <= 127;
    }

    internal static int[] ReconstructInventory(Player player, double time)
    {
        var items = new int[9];
        foreach (var e in player.InventoryEvents)
        {
            if (e.Time > time) break;
            switch (e.Kind)
            {
                case ReplayInventoryEventKind.Set when e.Slot is int slot && e.ItemId is int itemId:
                    items[slot] = itemId;
                    break;
                case ReplayInventoryEventKind.Clear when e.Slot is int cleared:
                    items[cleared] = 0;
                    break;
                case ReplayInventoryEventKind.Swap when e.Slot is int from && e.OtherSlot is int to:
                    (items[from], items[to]) = (items[to], items[from]);
                    break;
                case ReplayInventoryEventKind.Snapshot when e.Items != null:
                    e.Items.CopyTo(items, 0);
                    break;
            }
        }
        return items;
    }

    private static string WardType(ReadOnlySpan<byte> name, ReplayInventoryEvent[] items, double time)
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
        {
            var e = items[i];
            if (e.Time > time) continue;
            if (e.Kind == ReplayInventoryEventKind.Snapshot && e.Items != null)
                return e.Items[6] == 3363 ? "Farsight ward" : "Unknown ward";
            if (e.Slot == 6)
                return e.ItemId == 3363 ? "Farsight ward" : "Unknown ward";
        }

        return "Unknown ward";
    }
}
