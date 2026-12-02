using System;
using System.Linq;

namespace RiotAutoLogin.Models;

public sealed record ItemChange(int Sequence, int Seconds, int PlayerId, string Kind, int Item, int BeforeItem)
{
    public int IconId => Kind == "ITEM_UNDO" && BeforeItem > 0 ? BeforeItem : Item;
    public string Action => Kind switch { "ITEM_PURCHASED" => "Bought", "ITEM_SOLD" => "Sold", "ITEM_UNDO" => "Undo", _ => "Used / replaced" };
    public string Symbol => Kind switch { "ITEM_PURCHASED" => "+", "ITEM_SOLD" => "−", "ITEM_UNDO" => "↶", _ => "×" };
}
public static class PurchaseHistory
{
    public static ItemChange[] Select(PerformanceMatch match, int player, int? opponent, PerformanceTimeline? timeline)
    {
        if (timeline?.DetailVersion < 2 || timeline == null) return Array.Empty<ItemChange>();
        return timeline.Plays.Select((p, index) => (Event: p, Sequence: index))
            .Where(x => x.Event.Seconds >= 0 && x.Event.Seconds <= match.Seconds && (x.Event.Actor == player || x.Event.Actor == opponent) &&
                x.Event.Kind is "ITEM_PURCHASED" or "ITEM_SOLD" or "ITEM_UNDO" or "ITEM_DESTROYED")
            .Select(x => new ItemChange(x.Sequence, x.Event.Seconds, x.Event.Actor, x.Event.Kind, x.Event.Item, x.Event.BeforeItem))
            .OrderBy(p => p.Seconds).ThenBy(p => p.Sequence).ToArray();
    }
}
