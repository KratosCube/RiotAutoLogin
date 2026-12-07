# Lane minions in ROFL2

This offline extractor supports build `16.23.841.8428` with fingerprint
`8bbfcd5af2bc92db`. It reads the same four Summoner's Rift replays used in
the expanded HP research. These are exploratory corpus results. The native
map and its cache do not yet consume this stream.

```sh
python tools/replay-research/minion_wave_research.py /path/to/*.rofl --movement
python tools/replay-research/minion_wave_research.py /path/to/match.rofl --movement --details > /private/path/minions.json
python -m unittest discover -s tools/replay-research -p 'test_*.py'
```

The default output is aggregate. `--details` adds per-match entity aliases,
both clocks and recorded positions. The aliases only join observations within
that report. Keep per-match exports outside the repository. No client,
network access or Riot API timeline is required.

## Observations and joins

| Observation | Evidence and decoding |
| --- | --- |
| Creation candidate | Gameplay chunk, channel 1, packet 189, length 15–21, byte 4 equal to `35` hex. Associate with the entity in the transport envelope. Exclude ambiguous duplicate creation entities. |
| Presence snapshot | Keyframe chunk, same channel and packet, length 11–15, same byte 4. Use the actual observation rather than inserting one based on expected spawn timing. |
| First measured position | Channel 1 packet 1012 for the same entity and gameplay chunk, within 100 ms of the creation on both clocks. Offsets in the corpus are 33–54 ms on the playback clock. Apply the existing native spatial LUT and validate its direction tail or complete ID-bound path layout. |
| Team and lane of origin | Classify the first position against the six spawn regions near the lane exits from base. The first 72 creations in each sample additionally match six byte labels in the 15-byte packet 189 variant. Later variants shift fields and use byte 9 for other data. |
| Later measured positions | Match keyframe 1012 to 189 presence using entity, chunk and both clocks. In gameplay, decode channel 2 packet 96 using the existing unique grouped path grammar. Retain the first position in each observed path. |
| Removal candidate | Unique gameplay channel 1 packet 1197 on the same entity after creation. Missing or ambiguous ends stay null. The signal does not identify a killer or establish last-hit attribution. |
| Spawn wave | Group observed creations when successive records are at most eight seconds apart. Report the first and last observed time and count per team and lane. Separate groups in the sample are over 15 seconds apart, while gaps within them are below one second. This groups recorded observations without scheduling missing waves or assigning a standard count. |

The spatial parser intentionally reuses the C# profile table from
`ReplayMapReader.cs`. ROFL playback time and the extra clock differ, so use
playback time for UI alignment. The decoded origin lane describes where a
minion was created. Its later position comes from a separate observation.

## Measurements

| Sample | Creations with team and lane | Observed spawn groups | Minions with gameplay positions | Gameplay positions | Unique removal candidates |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 3,644 | 105 | 3,643 | 132,823 | 3,584 |
| 2 | 2,694 | 75 | 2,694 | 96,789 | 2,615 |
| 3 | 2,179 | 59 | 2,179 | 76,907 | 2,142 |
| 4 | 2,233 | 60 | 2,233 | 79,205 | 2,187 |
| Total | 10,750 | 299 | 10,749 | 385,724 | 10,528 |

- All 10,750 accepted creations decode a first position inside exactly one
  spawn region. The independent early packet 189 labels agree on all 288
  observations where they apply.
- The parser decodes 6,176 positions from 6,186 keyframe presence observations
  for entities with known creations. Of 953 keyframe positions with a
  gameplay position within 100 ms, 951 agree within 50 world units. The two
  remaining pairs need time alignment or variant investigation.
- All 6,186 known-creation presence observations fall within the candidate
  lifetime where a bound exists. Three expected presences are missing from
  sampled keyframes. A further 18 presence records have no matching gameplay
  creation. The export does not infer a spawn time for those.
- 222 creations lack a unique removal candidate, often near the end of the
  file. A missing end gives no upper bound.
- Typical groups contain 36 or 42 observations. Groups with different or
  asymmetric counts are preserved. No standard wave composition is enforced.

## Remaining work for analysis

The corpus establishes a practical way to follow individual minions across
the map and reproduce where a wave was observed. It does not yet establish
subtypes (melee, ranged, siege or super), combat HP, killer, exact last-hit
credits, or whether an unobserved minion was visible to a particular team.
Some repeated 1012 opening byte words differ by spawn subgroup. Their
candidate HP fields need independent labels before use.

For a timeline of individual lanes, first measure coverage between gameplay
positions and define how long a last observation remains usable. Compare
front position and both observed counts with manually annotated wave states.
For coaching, test crash and freeze logic against those annotations and
validate what could be known from the player's side. A future recorded path
or a later observation cannot fill a gap in what the player knew at the time.

## Lane state at a playback time

```sh
python tools/replay-research/lane_state_research.py /path/to/*.rofl --at 180 --at 300 --max-age 3
```

The optional samples report each team's candidate count by lane of origin,
number with a recent position, number inside an approximate lane corridor,
and the furthest observed minion in the direction of the enemy base. Each
front carries the timestamp and age of its position. This is the furthest
candidate across all active spawn groups in that lane, which can include
several successive waves. The corridor is an approximate polyline with an
850-unit threshold. Its progress coordinate is not a navigation distance.

A count uses creation plus the absence of a removal candidate by the query
time and can overcount if a removal never arrives. A front with stale or
off-corridor minions can miss the actual leading minion. The position lookup
only uses observations at or before the query and withholds the lane until
its initial position is observed. Keyframes are kept out of this estimator
so those positions can act as comparison data.

The four source replays supply 129 keyframe times and 774 team/lane count
comparisons. Counts match 771/774 groups with known-creation keyframe
presence. This omits the 18 keyframe presence records with no matched
creation, so it does not establish exact counts for all minions. The
positive observation gap has a per-replay median of 0.735–0.768 s and the
95th percentile is 2.972–3.307 s.

| Maximum position age | Compared positions (of 6,176) | Compared fronts (of 760) | Range of per-replay p95 front error |
| --- | ---: | ---: | ---: |
| 1 second | 4,030 | 756 | 455–965 units |
| 3 seconds | 5,987 | 760 | 526–813 units |
| 5 seconds | 6,166 | 760 | 526–813 units |
| 10 seconds | 6,173 | 760 | 526–813 units |

Front error is the absolute progress difference along the same approximate
lane curve. At three seconds every reference front has a candidate, but
large errors remain. Raising the cutoff from three to ten seconds adds
individual positions without improving the measured front errors. Three
seconds is the default for exploratory output, and elapsed observation age
and coverage remain visible so callers can abstain.

This is a packet-level comparison against sparse replay snapshots. Visual
annotation is still needed for crashes and freezes. Observed replay state
is spectator evidence and requires a separate team-visibility check before
any claim about what the player knew.

### Optional projection along recorded routes

```sh
python tools/replay-research/lane_state_research.py /path/to/*.rofl --at 180 --max-age 3 --project-routes
```

Packet 96 carries a movement speed and a sequence of points. The detailed
minion export now keeps both. The first point remains the position observation
and the rest describe the commanded route. For projection, follow the latest
route already received at the selected playback time, covering distance
equal to speed times elapsed time. Stop at the last waypoint and apply the
same maximum observation age as the baseline. Single-point observations
stay fixed. The sample flags fronts that use this projection. The default
sample continues to use last observed positions, and the audit reports both
methods using the same keyframes and age limits.

The three-second limit compares 5,987 positions and 760 fronts for each
method across the four replays. The route method projects 3,448 of the
compared positions and retains the others as observed.

| Per-replay percentile range | Last observed position | With recorded route |
| --- | ---: | ---: |
| Individual position error, p95 | 829–931 units | 59–88 units |
| Lane front progress error, p95 | 526–813 units | 29–37 units |
| Lane front progress error, p99 | 1,055–1,268 units | 81–363 units |

A one-second limit still produced large p95 front errors (363–791 units)
with routes. A short cutoff can exclude the leading minion entirely.
These are comparisons against the same four replays and their sparse
held-out keyframes. A projected front can diverge from the game if the
minion stops, switches targets or receives a command between samples.
The measurement does not validate team visibility, crash or freeze labels.

### Review candidates near outer turrets

```sh
python tools/replay-research/turret_wave_research.py /path/to/*.rofl
python tools/replay-research/turret_wave_research.py /path/to/match.rofl --review > /private/path/turret-review.json
```

The audit finds all six outer turrets from opening 1012 signatures, 944
coordinates and team evidence from packet 66. A joined 172 and 557
destruction signal on both clocks ends eligibility. If that pair is
absent the search remains open until the recording ends, so a missed
destruction can produce false candidates. The tool requires unambiguous
sites for both sides on all three lanes.

An episode requires at least three enemy lane minions within 750 world
units of the turret in three consecutive one-second samples. Positions
use the latest route available at each sample and a three-second age
cutoff. The radius is a research threshold. The count can combine
multiple spawn groups. The event becomes eligible only on the third
sample. The first, last and peak sample times support retrospective review.

| Sample | Outer turrets | Destruction candidates | Proximity episodes |
| --- | ---: | ---: | ---: |
| 1 | 6 | 6 | 33 |
| 2 | 6 | 6 | 36 |
| 3 | 6 | 5 | 40 |
| 4 | 6 | 5 | 28 |
| Total | 24 | 22 | 137 |

At the sampled pre-destruction keyframe times with positioned,
known-creation attacking minions on the lane, the point-in-radius
threshold agreed in all 14 positive and 430 negative comparisons.
Exact minion counts agreed in 17 of 21 comparisons where either method
found a minion in the radius. Two comparisons with missing positions were
skipped. A missing creation excludes that entity from the reference.

This verifies instantaneous proximity against replay snapshots. The 137
episodes still need visual labels for actual wave crashes. For annotation,
open the original replay around the exported first and peak times, check
whether the minions reached the standing turret and whether the wave was
held or cleared outside it, and fill each local `visualLabel` with
`crash`, `no_crash`, or `uncertain`. The output also includes timestamped
snapshot comparisons below the three-minion threshold for review. Keep
the review data outside Git. Turret aggro, freeze, bounce and player
knowledge require separate evidence.
