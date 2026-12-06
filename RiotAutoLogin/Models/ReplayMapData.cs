using System;

namespace RiotAutoLogin.Models;

// Unknown values stay nullable. Adding a decoder must not turn a prediction into
// a recorded event or require the renderer to invent a lifecycle.
internal enum ReplayEvidence { Recorded, Interpolated, Projected, LastKnown, Unknown, Corroborated }
internal enum ReplaySource { Rofl, RiotTimeline, StaticAsset }
internal enum ReplayWardKind { Unknown, Trinket, Support, Control, Farsight }
internal enum ReplayObjectiveKind { Blue, Red, Gromp, Wolves, Raptors, Krugs, Dragon, Baron, Herald, VoidGrubs, Scuttler, Other }
internal enum ReplayChampionStatusKind { Death, Respawn, Recall, Teleport, RecallInterrupted }
// Only enemy-team changes from gameplay blocks. An empty trace or a
// time before the first change has no observed state.
internal readonly record struct ReplayVisibilityChange(double Time, bool Visible);
// An item gained or updated in inventory. Purchase, quest reward, and
// temporary inventory replacement share the wire family.
internal readonly record struct ReplayItemObservation(double Time, int ItemId, int? Slot,
    double? ReportedGoldValue = null);
internal enum ReplayInventoryEventKind { Set, Clear, Swap, Snapshot }
internal readonly record struct ReplayInventoryEvent(double Time, ReplayInventoryEventKind Kind,
    int? Slot = null, int? ItemId = null, int? OtherSlot = null, int[]? Items = null,
    double? ReportedGoldValue = null);
internal sealed record ReplayObjectiveObservation(ReplayObjectiveKind Kind, string? Variant,
    double Time, bool? Alive, double? NextSpawn, ReplaySource Source, ReplayEvidence Evidence);
internal sealed record ReplayChampionStatus(int Player, double Time, ReplayChampionStatusKind Kind,
    double? End, ReplaySource Source, ReplayEvidence Evidence, int? Killer = null, double? ChannelEnd = null);
internal enum ReplayStructureKind { OuterTurret, InnerTurret, BaseTurret, NexusTurret, Inhibitor, Nexus, FountainTurret }
// ROFL addresses identify structures within a replay. Geometry is not part of this observation.
internal readonly record struct ReplayStructureDestruction(uint Entity, ReplayStructureKind Kind, int Team, double Time);
// A recorded cumulative state. Multiple ordinals can share the same timestamp.
internal readonly record struct ReplayTurretPlating(uint Entity, int Team, double Time, int DestroyedPlates);
// Source and target only. The damage amount and any spell attribution are unverified.
internal readonly record struct ReplayDamageObservation(int Attacker, uint TargetEntity, double Time);
internal sealed record ReplayBuildingObservation(string Name, int Team, double Time,
    bool? Alive, int? PlatesRemaining, ReplaySource Source, ReplayEvidence Evidence);

internal static class ReplayMapProjection
{
    // Profile-specific bounds from the decoder handoff; normalized coordinates
    // make a square map independent of window size and DPI. Z grows upwards.
    internal static (double X, double Y) Normalize(double x, double z) =>
        ((x + 120) / 14990, 1 - (z + 120) / 15100);
}
