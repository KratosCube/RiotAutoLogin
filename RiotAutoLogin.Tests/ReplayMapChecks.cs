using RiotAutoLogin.Models;
using RiotAutoLogin.Services;

internal static class ReplayMapChecks
{
    private static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    internal static async Task Run()
    {
        string dir=Path.Combine(Path.GetTempPath(),"replay-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            var match=ReplayMapFixture.Match();string file=Path.Combine(dir,"EUN1-123.rofl");ReplayMapFixture.Write(file);
            await Packet309ClockChecks.Run(dir, match);
            Check(ReplayMapFiles.Find(dir,"EUN1_123")==file,"EUNE replay discovery must accept Riot's hyphenated names.");
            var d=ReplayMapReader.Read(file,match,default);
            Check(d.Players.Length==10&&d.Players.All(p=>ReplayMapReader.At(p,0)!=null),"All ten opening keyframe positions must be visible at 00:00.");
            Check(d.Players[0].Samples.Count==2&&d.Players[0].Samples[1].Path.Length==2&&d.Players[0].Samples[1].Point==new ReplayMapReader.Position(5000,7000),"Decode packet-96 waypoint plan from the transport.");
            Check(d.Wards.Count==1&&d.Wards[0].Owner==0&&d.Wards[0].Type=="Trinket ward"&&d.Wards[0].Start==10&&d.Wards[0].End==60&&d.Wards[0].Point==new ReplayMapReader.Position(5000,7000),"Decode exact ward join, owner, type, coordinates and lifetime.");
            Check(d.Camps.Count==1&&d.Camps[0].Start==50&&d.Camps[0].End==350,"Observed camp respawn interval must survive decode.");
            Check(d.Objectives.Count==0&&d.ChampionStates.Count==0,"Unsupported lifecycles must not be fabricated.");
            string zipped=Path.Combine(dir,"compressed.rofl");ReplayMapFixture.Write(zipped,true);
            Check(ReplayMapReader.Read(zipped,match,default).Wards[0].Point==d.Wards[0].Point,"Zstd and uncompressed transports must decode the same coordinates.");
            string deathsFile = Path.Combine(dir, "deaths.rofl");
            ReplayMapFixture.Write(deathsFile, compressed: true, championDeaths: true);
            var deaths = await ReplayMapCache.LoadAsync(deathsFile, match, default, Path.Combine(dir, "death-cache"));
            var deathEvents = deaths.ChampionStates.Where(e => e.Kind == ReplayChampionStatusKind.Death).ToArray();
            Check(deathEvents.Select(e => (e.Player, e.Time, e.Killer)).SequenceEqual(
                new (int, double, int?)[] { (0, 100.5, 5), (5, 100.5, 1), (0, 140, 5), (0, 180, 5) }),
                "Decode only unambiguous champion deaths with matching clocks and increasing death counts.");
            Check(deathEvents.Select(e => e.End).SequenceEqual(new double?[] { 124, 124, null, null }),
                "Close only death intervals corroborated by respawn packets and a fountain observation.");
            var respawns = deaths.ChampionStates.Where(e => e.Kind == ReplayChampionStatusKind.Respawn).ToArray();
            Check(respawns.Select(e => (e.Player, e.Time)).SequenceEqual(new[] { (0, 124d), (5, 124d) }) &&
                respawns.All(e => e.Evidence == ReplayEvidence.Corroborated && e.Killer == null),
                "Preserve simultaneous respawns. Reject mismatched clocks and positions outside the fountain.");
            var cachedDeaths = await ReplayMapCache.LoadAsync(deathsFile, match, default, Path.Combine(dir, "death-cache"));
            Check(cachedDeaths.ChampionStates.SequenceEqual(deaths.ChampionStates), "Decoded killer and death time survive cache reuse.");
            var activity = ReplayMapActivity.Build(deaths, null, null);
            Check(activity.Count(e => e.Kind == "Death") == 4 && activity.Any(e => e.Description.Contains("Syndra") && e.Uncertain),
                "Show offline deaths and mark the last known event location as uncertain.");
            var localTimeline = ReplayTimelineEvents.Build(match, null, deaths);
            Check(localTimeline.Count(e => e.Track == ReplayEventTrack.YourDeaths) == 3 &&
                localTimeline.Single(e => e.Track == ReplayEventTrack.RedDeaths).Time == 100.5,
                "Place local deaths in the visual timeline under the victim team and known account perspective.");
            var riotTimeline = new PerformanceTimeline { Plays = new() {
                new() { Kind = "CHAMPION_KILL", Victim = 1, Actor = 6, TimestampMs = 100000, PositionX = 6000, PositionZ = 6000 }
            } };
            Check(ReplayTimelineEvents.Build(match, riotTimeline, deaths).Single().Time == 100 &&
                ReplayMapActivity.Build(deaths, match, riotTimeline).Count(e => e.Kind == "Death") == 1,
                "Prefer Riot death events when present and do not duplicate them with the replay clock.");
            string recallFile = Path.Combine(dir, "recalls.rofl");
            ReplayMapFixture.Write(recallFile, compressed: true, championRecalls: true);
            string recallCache = Path.Combine(dir, "recall-cache");
            var recalls = await ReplayMapCache.LoadAsync(recallFile, match, default, recallCache);
            Check(recalls.ChampionStates.Select(e => (e.Player, e.Time, e.End, e.Kind)).SequenceEqual(
                new (int, double, double?, ReplayChampionStatusKind)[] {
                    (0, 20, 28, ReplayChampionStatusKind.Recall),
                    (5, 24, 28, ReplayChampionStatusKind.Recall),
                    (0, 60, 61, ReplayChampionStatusKind.RecallInterrupted)
                }), "Decode standard and short recalls, exact end clocks and interruption. Reject unmatched transitions.");
            Check(recalls.ChampionStates.All(e => e.Evidence == ReplayEvidence.Corroborated && e.Killer == null),
                "Recall intervals have corroborated evidence and no killer.");
            var cachedRecalls = await ReplayMapCache.LoadAsync(recallFile, match, default, recallCache);
            Check(cachedRecalls.ChampionStates.SequenceEqual(recalls.ChampionStates),
                "The cache preserves recall outcomes and both ends of the interval.");
            string teleportFile = Path.Combine(dir, "teleports.rofl");
            ReplayMapFixture.Write(teleportFile, compressed: true, championTeleports: true);
            string teleportCache = Path.Combine(dir, "teleport-cache");
            var teleports = await ReplayMapCache.LoadAsync(teleportFile, match, default, teleportCache);
            Check(teleports.ChampionStates.Select(e => (e.Player, e.Time, e.ChannelEnd, e.End)).SequenceEqual(
                new (int, double, double?, double?)[] { (0, 20, 23, 25), (5, 20, 23, 26) }),
                "Decode only a complete Teleport sequence for each player, with equal tokens and corroborated clocks.");
            Check(teleports.ChampionStates.All(e => e.Kind == ReplayChampionStatusKind.Teleport &&
                e.Evidence == ReplayEvidence.Corroborated && e.Killer == null),
                "Teleport states carry the three observed phase times.");
            var cachedTeleports = await ReplayMapCache.LoadAsync(teleportFile, match, default, teleportCache);
            Check(cachedTeleports.ChampionStates.SequenceEqual(teleports.ChampionStates),
                "Persist a Teleport's three phase times through the cache.");
            string visionFile = Path.Combine(dir, "visibility.rofl");
            string visionCache = Path.Combine(dir, "visibility-cache");
            ReplayMapFixture.Write(visionFile, compressed: true, vision: true);
            var vision = await ReplayMapCache.LoadAsync(visionFile, match, default, visionCache);
            Check(vision.Players[0].EnemyVisibility.SequenceEqual(
                new ReplayVisibilityChange[] { new(5, true), new(5, false), new(8, true) }) &&
                vision.Players[5].EnemyVisibility.SequenceEqual(new ReplayVisibilityChange[] { new(9, true) }) &&
                vision.Players[1].EnemyVisibility.Length == 0,
                "Record only enemy team transitions. Ignore keyframes and retain same-tick order.");
            Check(vision.Wards.Single().Type == "Farsight ward" &&
                vision.Wards.Single().EnemyVisibility.SequenceEqual(new ReplayVisibilityChange[] { new(10, true), new(45, false) }),
                "Identify the observed BlueTrinket signature and collect its enemy visibility within its lifetime.");
            var cachedVision = await ReplayMapCache.LoadAsync(visionFile, match, default, visionCache);
            Check(cachedVision.Players[0].EnemyVisibility.SequenceEqual(vision.Players[0].EnemyVisibility) &&
                cachedVision.Wards.Single().EnemyVisibility.SequenceEqual(vision.Wards.Single().EnemyVisibility),
                "Enemy visibility is preserved in the replay map cache.");
            string inventoryFile = Path.Combine(dir, "inventory.rofl");
            string inventoryCache = Path.Combine(dir, "inventory-cache");
            ReplayMapFixture.Write(inventoryFile, compressed: true, inventory: true);
            var inventory = await ReplayMapCache.LoadAsync(inventoryFile, match, default, inventoryCache);
            Check(inventory.Players[0].InventoryItems.SequenceEqual(new ReplayItemObservation[] {
                new(2, 1036, 4, 350), new(3, 3340, 6), new(8, 3363, 6),
                new(13, 1086, 0, 400), new(17, 2055, 0, 40)
            }), "Decode item IDs, slots and recorded gold values, including discounted wards.");
            var inventoryPlayer = inventory.Players[0];
            Check(inventoryPlayer.InventoryEvents.Count(e => e.Kind == ReplayInventoryEventKind.Snapshot) == 1 &&
                ReplayMapReader.ReconstructInventory(inventoryPlayer, 12)[4] == 0 &&
                ReplayMapReader.ReconstructInventory(inventoryPlayer, 14)[1] == 1086 &&
                ReplayMapReader.ReconstructInventory(inventoryPlayer, 14)[0] == 0 &&
                ReplayMapReader.ReconstructInventory(inventoryPlayer, 15)[0] == 1086 &&
                ReplayMapReader.ReconstructInventory(inventoryPlayer, 15)[1] == 0,
                "Apply slot clears, swaps, and the complete snapshot, rejecting a truncated reset.");
            Check(inventory.Wards.Single().Type == "Farsight ward",
                "Classify an alternate ward name only when inventory corroborates Farsight at placement.");
            var cachedInventory = await ReplayMapCache.LoadAsync(inventoryFile, match, default, inventoryCache);
            Check(cachedInventory.Players[0].InventoryItems.SequenceEqual(inventoryPlayer.InventoryItems) &&
                ReplayMapReader.ReconstructInventory(cachedInventory.Players[0], 15).SequenceEqual(
                    ReplayMapReader.ReconstructInventory(inventoryPlayer, 15)),
                "Preserve inventory updates and snapshots in the cache.");
            string structureFile = Path.Combine(dir, "structures.rofl");
            string structureCache = Path.Combine(dir, "structure-cache");
            ReplayMapFixture.Write(structureFile, compressed: true, structures: true);
            var structures = await ReplayMapCache.LoadAsync(structureFile, match, default, structureCache);
            Check(structures.StructureDestructions.SequenceEqual(new ReplayStructureDestruction[] {
                new(0x4000012b, ReplayStructureKind.OuterTurret, 100, 100),
                new(0x4000012d, ReplayStructureKind.Inhibitor, 200, 120),
                new(0x4000014f, ReplayStructureKind.Nexus, 200, 359)
            }), "Require same-tick corroboration, merge repeat announcements, and use initial team visibility.");
            Check(structures.StructureSites.SequenceEqual(new ReplayMapReader.StructureSite[] {
                new(0x4000012b, ReplayStructureKind.OuterTurret, 100, new(983.25, 10441.5)),
                new(0x4000013f, ReplayStructureKind.FountainTurret, 100, new(105, 134)),
                new(0x40000250, ReplayStructureKind.Nexus, 200, new(13243, 13235))
            }), "Decode fractional and fountain turret coordinates and link separate nexus geometry by team.");
            Check(structures.TurretPlating.SequenceEqual(new ReplayTurretPlating[] {
                new(0x4000012b, 100, 0, 0), new(0x4000012b, 100, 70, 1),
                new(0x4000012b, 100, 90, 2), new(0x4000012b, 100, 90, 3),
                new(0x4000012b, 100, 95, 4), new(0x4000012b, 100, 100, 5)
            }), "Require paired plate states at the same clock, including multi-plate hits and the final destruction.");
            Check(structures.DamageObservations.SequenceEqual(new ReplayDamageObservation[] {
                new(0, 0x40000156, 61), new(5, 0x4000012b, 62), new(8, 0x40000151, 66)
            }), "Decode enemy champion damage records only when packet and envelope target agree.");
            var cachedStructures = await ReplayMapCache.LoadAsync(structureFile, match, default, structureCache);
            Check(cachedStructures.StructureDestructions.SequenceEqual(structures.StructureDestructions) &&
                cachedStructures.StructureSites.SequenceEqual(structures.StructureSites) &&
                cachedStructures.TurretPlating.SequenceEqual(structures.TurretPlating) &&
                cachedStructures.DamageObservations.SequenceEqual(structures.DamageObservations),
                "Preserve structure and damage observations in the replay map cache.");
            string lateFarsight = Path.Combine(dir, "late-farsight.rofl");
            ReplayMapFixture.Write(lateFarsight, inventory: true, lateFarsight: true);
            Check(ReplayMapReader.Read(lateFarsight, match, default).Wards.Single().Type == "Unknown ward",
                "A later Farsight assignment does not change the type of an earlier ward.");
            var p=new ReplayMapReader.Player("Ahri",100);p.Samples.Add(new(0,new[]{new ReplayMapReader.Position(1000,1000),new ReplayMapReader.Position(1400,1000)},400));p.Samples.Add(new(1,new[]{new ReplayMapReader.Position(1400,1000)},0));
            Check(ReplayMapReader.At(p,.5) is {Evidence:ReplayEvidence.Interpolated,Point.X:1200},"Interpolate a matching waypoint path.");
            Check(ReplayMapReader.At(p,200) is {Evidence:ReplayEvidence.LastKnown,Point.X:1400},"Stationary champions retain their last position.");
            p.Samples.Add(new(2,new[]{new ReplayMapReader.Position(14000,14000)},0));
            Check(ReplayMapReader.At(p,1.9)?.Point.X==1400&&ReplayMapReader.At(p,2)?.Point.X==14000,"Large corrections snap rather than crossing the map.");
            p.Samples.RemoveAt(2);p.Samples.RemoveAt(1);
            Check(ReplayMapReader.At(p,15) is {Evidence:ReplayEvidence.Projected,Point.X:1400},"Opening path projection holds its endpoint and stays uncertain.");
            p.Samples.Clear();p.Samples.Add(new(20,new[]{new ReplayMapReader.Position(1000,1000)},0));Check(ReplayMapReader.At(p,0)==null,"Do not backfill a future observation.");
            var corner=ReplayMapProjection.Normalize(-120,-120);var top=ReplayMapProjection.Normalize(14870,14980);
            Check(corner==(0d,1d)&&top==(1d,0d),"Map bounds and inverted Z must align.");
            string cache=Path.Combine(dir,"cache");var first=await ReplayMapCache.LoadAsync(file,match,default,cache);
            string saved=Directory.GetFiles(cache).Single();var stamp=File.GetLastWriteTimeUtc(saved);
            var second=await ReplayMapCache.LoadAsync(file,match,default,cache);
            Check(second.Wards.Count==first.Wards.Count&&second.Players[0].Samples.Count==2&&File.GetLastWriteTimeUtc(saved)==stamp,"Reuse decoded disk cache without rewriting it.");
            match.Players[1].Champion="Lee Sin";
            Check((await ReplayMapCache.LoadAsync(file,match,default,cache)).Players.Length==10&&Directory.GetFiles(cache).Length==1&&File.GetLastWriteTimeUtc(saved)==stamp,"Client/API champion-name variants must reuse the same validated cache.");
            match.Players[1].Champion="LeeSin";
            File.WriteAllText(saved,"broken cache");Check((await ReplayMapCache.LoadAsync(file,match,default,cache)).Wards.Count==1,"Corrupt cache must recover by decoding the source.");
            var metadata=ReplayMapReader.Inspect(file,default);
            Check(metadata.Id=="EUN1_123"&&metadata.Players.Count==10&&metadata.OwnId==0&&metadata.Map==null&&metadata.Started==0,"A local replay must get its own roster/identity without inventing account, map or date metadata.");
            var savedGame=new ReplaySavedGame(match,new PerformanceTimeline());
            Check(ReferenceEquals(ReplayMapSource.FindSaved(metadata,new[]{savedGame}),savedGame),"An exact identity/roster/duration match can reuse its saved timeline.");
            string wrong=Path.Combine(dir,"NA1_999.rofl");File.Copy(file,wrong);
            var other=ReplayMapReader.Inspect(wrong,default);
            Check(other.Id=="NA1_999"&&ReplayMapReader.Read(wrong,other,default).Players.Length==10,"Another supported replay must decode using its own metadata.");
            Check(ReplayMapSource.FindSaved(other,new[]{savedGame})==null,"Selecting another replay must not attach the previously selected game's events.");
            string renamed=Path.Combine(dir,"renamed.rofl");File.Copy(file,renamed);var unknown=ReplayMapReader.Inspect(renamed,default);
            Check(unknown.Id==""&&ReplayMapReader.Read(renamed,unknown,default).Players.Length==10&&ReplayMapSource.FindSaved(unknown,new[]{savedGame})==null,"A renamed replay remains viewable locally without guessing a match ID or attaching API data.");
            metadata.Players[0].Champion="Different";Check(ReplayMapSource.FindSaved(metadata,new[]{savedGame})==null,"Filename alone is insufficient to attach a saved timeline.");

            Reject(()=>ReplayMapReader.Read(wrong,match,default),"All platforms need match identity guards.");
            Check(Reject(()=>ReplayMapReader.Read(wrong,match,default),"Wrong-game replay rejected.").Message.Contains("EUN1-123.rofl"),"A mismatch must show the expected replay filename.");
            string versionFile=Path.Combine(dir,"unsupported.rofl");var differentBuild=File.ReadAllBytes(file);differentBuild[15]=(byte)'9';File.WriteAllBytes(versionFile,differentBuild);
            string versionMessage=Reject(()=>ReplayMapReader.Read(versionFile,match,default),"Unknown build rejected.").Message;
            Check(versionMessage.Contains("96.23.841.8428")&&versionMessage.Contains(ReplayMapReader.Build),"Compatibility errors must identify both actual and supported builds.");
            var unsupported=File.ReadAllBytes(file);unsupported[6]^=1;File.WriteAllBytes(wrong,unsupported);Reject(()=>ReplayMapReader.Read(wrong,match,default),"Reject unknown fingerprints.");
            File.WriteAllBytes(wrong,File.ReadAllBytes(file)[..100]);Reject(()=>ReplayMapReader.Read(wrong,match,default),"Reject truncated replay.");
            using var cancellation=new CancellationTokenSource();cancellation.Cancel();
            try{await ReplayMapCache.LoadAsync(file,match,cancellation.Token,cache);throw new Exception("Cancellation ignored.");}catch(OperationCanceledException){}
            Console.WriteLine("Replay map: synthetic ROFL2/Zstd, positions, wards, camps, deaths, respawns, recalls, Teleport, visibility, inventory, structures, projection, cache and cancellation passed.");
        }
        finally{Directory.Delete(dir,true);}
    }
    private static Exception Reject(Action action,string message){try{action();}catch(Exception ex) when(ex is IOException or InvalidDataException){return ex;}throw new Exception(message);}
}
