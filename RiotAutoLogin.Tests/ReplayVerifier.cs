using System.Diagnostics;
using System.Text.Json;
using RiotAutoLogin.Services;

internal static class ReplayVerifier
{
    internal static void Run(string file)
    {
        var watch=Stopwatch.StartNew();
        var source=ReplayMapReader.Inspect(file,default);
        var data=ReplayMapReader.Read(file,source,default);
        var inventory = ReplayMapReader.VerifyFinalInventory(file, data);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            build=ReplayMapReader.Build,duration=data.Duration,players=data.Players.Length,
            packet309Clocks=data.Packet309Clocks is { } clocks ? new {
                observed=clocks.Observed, matched=clocks.Matched,
                unparsed=clocks.Unparsed, clockConflicts=clocks.ClockConflicts
            } : null,
            movementSamples=data.Players.Sum(p=>p.Samples.Count),
            firstObservations=data.Players.Select(p=>p.Samples.Min(s=>s.Time)).ToArray(),
            playersAtZero=data.Players.Count(p=>ReplayMapReader.At(p,0)!=null),
            wards=data.Wards.Count,knownWardEnds=data.Wards.Count(w=>w.End.HasValue),
            campIntervals=data.Camps.Count,attachments=data.Attachments.Count,
            championDamageObservations=data.DamageObservations.Count(e=>ReplayMapReader.IsPlayer(e.TargetEntity)),
            buildingDamageObservations=data.DamageObservations.Count(e=>ReplayMapReader.IsStaticStructureAddress(e.TargetEntity)),
            turretSites=data.StructureSites.Count(s=>s.Kind!=RiotAutoLogin.Models.ReplayStructureKind.Nexus),
            nexusSites=data.StructureSites.Count(s=>s.Kind==RiotAutoLogin.Models.ReplayStructureKind.Nexus),
            turretDestructionsWithSite=data.StructureDestructions.Count(e=>data.StructureSites.Any(site=>site.Entity==e.Entity)),
            turretsWithPlating=data.TurretPlating.Select(e=>e.Entity).Distinct().Count(),
            turretPlateLosses=data.TurretPlating.Count(e=>e.DestroyedPlates>0),
            turretPlateLossesByTeam=data.TurretPlating.Where(e=>e.DestroyedPlates>0).GroupBy(e=>e.Team)
                .OrderBy(g=>g.Key).Select(g=>new { team=g.Key, count=g.Count() }),
            structures=data.StructureDestructions.GroupBy(e=>new {e.Team,e.Kind})
                .OrderBy(g=>g.Key.Team).ThenBy(g=>g.Key.Kind)
                .Select(g=>new { team=g.Key.Team, kind=g.Key.Kind.ToString(), count=g.Count() }),
            replayDeaths=data.ChampionStates.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayChampionStatusKind.Death),
            replayRespawns=data.ChampionStates.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayChampionStatusKind.Respawn),
            completedRecalls=data.ChampionStates.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayChampionStatusKind.Recall),
            interruptedRecalls=data.ChampionStates.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayChampionStatusKind.RecallInterrupted),
            teleports=data.ChampionStates.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayChampionStatusKind.Teleport),
            championEnemyVisibilityChanges=data.Players.Sum(p=>p.EnemyVisibility.Length),
            wardEnemyVisibilityChanges=data.Wards.Sum(w=>w.EnemyVisibility.Length),
            wardsSeenByEnemy=data.Wards.Count(w=>w.EnemyVisibility.Any(c=>c.Visible)),
            inventoryObservations=data.Players.Sum(p=>p.InventoryItems.Length),
            trinketObservations=data.Players.Sum(p=>p.InventoryItems.Count(e=>e.Slot == 6)),
            inventoryValueObservations=data.Players.Sum(p=>p.InventoryItems.Count(e=>e.ReportedGoldValue.HasValue)),
            farsightWards=data.Wards.Count(w=>w.Type == "Farsight ward"),
            unknownWards=data.Wards.Count(w=>w.Type == "Unknown ward"),
            inventoryRemovals=data.Players.Sum(p=>p.InventoryEvents.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayInventoryEventKind.Clear)),
            inventorySwaps=data.Players.Sum(p=>p.InventoryEvents.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayInventoryEventKind.Swap)),
            inventorySnapshots=data.Players.Sum(p=>p.InventoryEvents.Count(e=>e.Kind==RiotAutoLogin.Models.ReplayInventoryEventKind.Snapshot)),
            finalInventorySlotsChecked=inventory.Checked,
            finalInventorySlotsMatched=inventory.Matched,
            seconds=watch.Elapsed.TotalSeconds,notice=data.Notice
        }));
    }
}
