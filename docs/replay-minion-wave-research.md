# Lane minions in ROFL2

This offline extractor supports build `16.23.841.8428` with fingerprint
`8bbfcd5af2bc92db`. It reads the same four Summoner's Rift replays used in
the expanded HP research. These are exploratory corpus results. The native
map and its cache do not yet consume this stream.

The [packet-933 identity follow-up](replay-unit-reference-research.md)
independently checks the identifiers of all standard creations and
distinguishes live keyframe presence from 691 objects retained after
activity end while awaiting cleanup. It does not add HP or damage-source
labels.

The [partial minion-health extractor](replay-minion-health-research.md)
reads covered HP-prefix candidates at recorded initial/keyframe times,
keeping missing fields unknown. It adds no HP byte labels, continuous
health stream or native health bars.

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
  sampled keyframes. A further 18 presence records have no matching packet-189 gameplay
  creation. The lifecycle follow-up below identifies their packet-187 origin. The export does not infer a spawn time for those.
- 222 creations lack a unique removal candidate, often near the end of the
  file. A missing end gives no upper bound.
- Typical groups contain 36 or 42 observations. Groups with different or
  asymmetric counts are preserved. No standard wave composition is enforced.

## Remaining work for analysis

The corpus establishes a practical way to follow individual minions across
the map and reproduce where a wave was observed. Candidate subtypes are
described below. Combat HP, killer, exact last-hit credits and per-team
visibility of unobserved minions remain unresolved.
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

## Identity-bound candidate minion types

The identity extractor reads a canonical low-ID VarUInt32 from channel 1
packet 189 and compares every decoded byte with the envelope entity's low
30 bits. In keyframes the field begins at offset 5. Gameplay creation has
two observed offsets, 5 and 6. The conditional header remains unresolved,
so exactly one complete envelope match is required before reading the
following marker. A truncated, ambiguous or unknown-byte identity returns
unknown. This keeps the type marker independent of guessed birth time,
wave number, payload length or HP.

The field-specific substitution uses 231 directly labelled encoded bytes,
preserved in `minion_identity_research.py`. The table leaves 25 entries
unassigned. Reconstruct the discovery labels by pairing snapshot bytes at
offset 5 with the canonical low-ID bytes from the envelope in sample 1.
This gives 168 labels without conflicts. When testing gameplay offsets
5 and 6 against those labels, require consistency of every known label
and a one-to-one mapping for the unknown symbols. Exactly one offset
survives in all 3,644 creations. Seven new labels give the frozen
175-entry discovery table. The `--discovery-id-labels` flag preserves this
earlier stage for checking the other inputs.

| Stage | Creation ID matches | Unknown creations | Type-marker snapshot/creation matches |
| --- | ---: | ---: | ---: |
| Discovery labels, sample 1 | 3,644 | 0 | 2,187 |
| Frozen discovery labels, sample 2 | 2,317 | 377 | 1,358 |
| Frozen discovery labels, sample 3 | 1,840 | 339 | 1,043 |
| Frozen discovery labels, sample 4 | 1,848 | 385 | 1,084 |

The new symbols in the other replays are unknown at that frozen stage.
Expanding from the uniquely constrained canonical IDs adds 56 labels
without conflicts. The final corpus table matches all 10,750 creation IDs
and 6,204 snapshot IDs, including the 18 keyframe-only entities. Of those,
6,186 snapshots can be compared with a known creation and their class
marker agrees every time. The expanded table reuses the validation corpus,
so its complete coverage is an in-corpus result. The frozen discovery
table provides the separate cross-file check with unknowns retained.

Immediately after the variable-length ID, the first byte of the next
opaque field has four observed values.

| Raw marker | Candidate type | Evidence in this corpus |
| --- | --- | --- |
| `91` | Melee | Three at the front of each team's opening lane formation, repeated across all 24 team/lane combinations. |
| `d1` | Ranged | Three following the melee candidate formation in all 24 opening team/lane combinations. |
| `5a` | Siege | First observed in spawn wave 3 in each replay, followed by varying later wave patterns. |
| `1a` | Super | All 184 creations follow a corroborated destruction of an opposing inhibitor. |

The marker byte is recorded. The semantic names remain candidates because
the complete following field, model/skin identity and combat behavior
have not been independently decoded. Bytes following the marker change
over time and are still opaque. No numeric level or HP is read from them.

| Sample | Melee candidates | Ranged candidates | Siege candidates | Super candidates |
| --- | ---: | ---: | ---: | ---: |
| 1 | 1,506 | 1,656 | 368 | 114 |
| 2 | 1,146 | 1,287 | 235 | 26 |
| 3 | 954 | 1,062 | 156 | 7 |
| 4 | 966 | 1,080 | 150 | 37 |
| Total | 4,572 | 5,085 | 909 | 184 |

The inhibitor audit reuses the native initial short-object/947 identity,
earliest unambiguous team visibility within 61 seconds, and the 172/47/947
three-signal join on entity, chunk and both clocks. It finds 11 destructions
across the corpus. Super context is checked against an earlier opposing-team
event. That check does not supply inhibitor lane geometry, prove that the
inhibitor is still down, or identify its respawn time.

### Reproduce the type checks

```sh
python tools/replay-research/minion_wave_research.py /path/to/*.rofl --discovery-id-labels
python tools/replay-research/minion_type_validation.py /path/to/*.rofl
python tools/replay-research/minion_wave_research.py /path/to/match.rofl --details > /private/path/minion-types.json
python -m unittest discover -s tools/replay-research -p 'test_*.py'
```

The existing detailed export adds nullable `kindCandidate` and
`kindEvidence` to each minion, and `candidateKindsByTeamLane` to each
reconstructed spawn wave. Existing position, timing and removal fields
are preserved. Unknown type remains an explicit count in the composition.
The extractor stays restricted to the exact build and fingerprint.
The native WPF model and cache still need a separately validated port.

## Activity end, object cleanup and recording boundaries

### Packet 117 object references

`minion_lifecycle_research.py` checks the field in channel 1 packet 117.
In the observed three- and four-byte forms, byte 0 is an opaque header
from `f8 fa fb fc fd fe`. The remaining two or three bytes are a
substituted canonical low-ID VarUInt32. Require a fully labelled,
complete ID equal to the transport envelope. This field has its own
table, separate from packet 189 and the position codec.

Direct labels from known envelope IDs in discovery sample 1 give 175
non-conflicting mappings. That frozen table corroborates 3,584 of its
ends and 5,843 of the other files' 6,944 ends. The other 1,101 have unknown
reference bytes at this stage. The expanded 231-label table matches all
10,546 gameplay and 6,895 keyframe packet-117 references on the tracked
entities, including the 18 other-origin objects. Twenty-five symbols
remain unassigned. Use `--discovery-cleanup-labels` to reproduce the
earlier partial-table check.

The context changes the meaning of the observation. In gameplay,
packet 117 follows the same entity's packet 1197 by approximately four
seconds. In keyframes, packet 117 also occurs for live objects and acts
as part of object serialization. A keyframe 117 alone cannot close a
minion lifecycle.

### Corroboration measurements

An activity end is corroborated when a unique gameplay 1197 is followed
by a unique, ID-matched gameplay 117. The observed playback delay is
4.000–4.036 seconds. The acceptance guard is 3.999–4.050 seconds on both
recorded clocks. It requires both packets. No absent cleanup is
generated from a four-second timer, and no death is inferred backwards
from a cleanup alone.

| Sample | Corroborated activity ends | Open lifecycles | Open, present at final keyframe | Open, created after final keyframe | Post-end object snapshots |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 3,584 | 60 | 60 | 0 | 239 |
| 2 | 2,615 | 79 | 26 | 53 | 162 |
| 3 | 2,142 | 37 | 37 | 0 | 139 |
| 4 | 2,187 | 46 | 28 | 18 | 151 |
| Total | 10,528 | 222 | 151 | 71 | 691 |

All 10,528 earlier end candidates have the delayed corroborating
reference. In 691 keyframe observations after the activity end and
before gameplay cleanup, the object still has a packet-117 reference
but no live packet-189 presence. This supports a post-death object phase.
It does not establish a killer, last-hit credit or the cause of the
end, which remains unknown.

The 222 open lifecycles all have recording-boundary explanations in
this corpus. None is missing from the final keyframe when it was
already created by then. Presence at a snapshot is a recorded
observation, not a guarantee of survival to the end of the file.

### Clock ordering at keyframe boundaries

The three previously missing live presences all share the exact
extra-clock Float32 value with a preceding gameplay end. Their
reconstructed playback timestamps differ by approximately
0.095–0.249 milliseconds. The gameplay end is in an earlier recorded
chunk than the keyframe. For matching extra-clock values across chunks,
the verifier now uses source chunk order. It retains both original
timestamps and applies no guessed shift or broad time tolerance.

With this ordering, the six team/lane counts agree in all 774 reference
comparisons for matched packet-189 origins. There are zero unexplained
missing live presences and zero live observations outside the ordered
candidate lifetimes in this corpus. Time-only queries continue to use
the original playback timestamps. Sub-millisecond boundary queries
without a recorded frame remain subject to that clock precision.

The 18 earlier unmatched snapshot presences all have gameplay creation
through packet 187. They are reported separately as
`snapshotsWithOtherObjectCreation` and excluded from the packet-189
spawn-wave stream. Their exact class, role and relationship to ordinary
lane minions still need investigation.

### Reproduce the lifecycle audit

```sh
python tools/replay-research/minion_wave_research.py /path/to/*.rofl
python tools/replay-research/minion_wave_research.py /path/to/*.rofl --discovery-cleanup-labels
python tools/replay-research/lane_state_research.py /path/to/*.rofl --at 180 --project-routes
python tools/replay-research/minion_wave_research.py /path/to/match.rofl --details > /private/path/minion-lifecycles.json
```

The detailed export adds a `lifecycle` object with the original activity
end candidate, corroborating cleanup, observed cleanup references, last
live snapshot, status and unknown end cause. The existing
`removalCandidate` field is preserved. Conflicting ends have an
`ambiguousEnd` status. The native app and cache still require a
separate port and validation.

## Partial minion end-source and credit candidates

### Identity-bound damage sources

`minion_damage_research.py` extends the existing channel 1 packet 530
profile to minion targets. At offset 8 or 9, the encoded target is a
canonical low-ID VarUInt32 of the width required by the envelope entity,
followed by raw `51`, a two-byte champion source reference
`sourceCode 25`, and three to five opaque trailing bytes. Require exactly
one fully labelled target match before reading the source. Longer or
unrecognized source references stay unresolved.

The target field has a separate 231-label substitution table. Discovery
sample 1 gives 175 direct labels without conflicts. The frozen table
matches 5,162, 4,494 and 4,861 supported damage records in samples 2–4.
Their remaining 799, 974 and 939 otherwise-supported target references
have unknown bytes. The expanded table reuses the full corpus and
matches all 25,521 supported damage records. The trailing numeric bytes,
damage amount, damage type, pets and other sources remain unresolved.

### Native source-label correction

The direct champion source list is now `71 00 3e b9 d6 e8 ce b1 cd 95`
in roster order. The ninth entry previously used `3b` in the native
reader. Across the new four-file corpus, `cd` agrees with the independently
decoded ninth-player end source in 671 single-source minion end contexts.
It also occurs in 30 ninth-player champion-death frames with an independent
1183 killer reference. The other nine source labels remain as previously
decoded. `3b` remains unresolved rather than being assigned to that player.

The native table and synthetic normal-entry/cache regression now include
the ninth-player observation and reject the formerly assigned byte. The
pinned profile cache revision advances from 14 to 15 so old derived
damage observations are rebuilt. The exact build/fingerprint allowlist
is unchanged.

### Conservative source candidates at minion ends

Longer packet-1197 endings sometimes carry the same two-byte player
reference known from champion packet 1183. A matching suffix by itself
also occurs in non-player references and in short 9/10-byte branches.
The end payload is not fully parsed, so the suffix remains a hypothesis.
No player is emitted from that hypothesis alone.

The research output requires all of the following:

- A unique minion end with ID-matched delayed gameplay cleanup.
- A candidate player reference in an end payload of at least 11 bytes.
- An independently decoded packet-530 source on the same minion entity,
  chunk, playback time and extra clock.
- Exactly one recognized damage-source player for that victim and clock.
- Agreement between the end-source hypothesis and damage-source reference,
  with the player on the opposing team.

The two codecs and complete target match prevent an arbitrary longer
source suffix from being treated as a two-byte player reference.
This gives a corroborated source candidate and leaves last-hit/CS-credit
semantics at candidate level. In particular, a nearby XP/reward packet
270 is not used as a last-hit assignment.

| Sample | Metadata MINIONS_KILLED | Supported source candidates | Difference | Candidates in simultaneous end groups |
| --- | ---: | ---: | ---: | ---: |
| 1 | 1,655 | 1,368 | 287 | 339 |
| 2 | 1,332 | 1,118 | 214 | 185 |
| 3 | 1,155 | 1,022 | 133 | 221 |
| 4 | 1,241 | 1,137 | 104 | 221 |
| Total | 5,383 | 4,645 | 738 | 966 |

Counts stay below or equal to metadata for all 40 player slots. The 738
difference remains unexplained. Unhandled packet forms, source attribution
and possible shared-credit rules require separate evidence. Metadata
agreement is a constraint, not proof of an individual last hit, and this
ratio is not a measured decoder recall.

Of the 10,528 corroborated ends, 5,357 have no supported end-source
hypothesis, 504 lack a supported same-clock damage source, 13 have multiple
sources, five have conflicting sources, and four have a same-team
hypothesis. These remain unknown. Unknown end sources include deaths to
non-player units. They must not be interpreted as missed player CS.
Simultaneous deaths are joined by victim identity and both clocks, without
assigning a neighboring player's reward packet to each victim.

### Reproduce the credit audit

```sh
python tools/replay-research/minion_credit_research.py /path/to/*.rofl
python tools/replay-research/minion_credit_research.py /path/to/*.rofl --discovery-target-labels
python tools/replay-research/minion_credit_research.py /path/to/match.rofl --details > /private/path/minion-credit-candidates.json
```

The default output is aggregate. The optional local details use anonymous
player slots and minion aliases, with a nullable player candidate and an
explicit status per end. No source is filled in to force agreement with
the final CS counter. These candidates are not consumed by the native
minimap or used to label farming mistakes. The native change in this
step is the independently verified damage source-label correction.

## Complete source references and minion-versus-minion evidence

`--source-references` adds a separate, stricter `sourceReferenceAudit`.
It preserves the preceding partial-credit baseline for comparison.
The source codec has eleven directly labelled symbols: the ten known
champion first bytes map to `d1`–`da`, and raw `25` maps to `02`.
Those same labels can completely cover a small number of three-byte
canonical low-ID references. No new symbol is inferred from proximity,
expected wave composition or final CS.

The source field begins immediately after the fully matched target and
raw `51` delimiter. Decode from that boundary until the canonical
VarUInt32 terminates. Require every symbol to be known, reject overlong
or out-of-range references, and require a unique target-field match.
Do not search for a player-like suffix inside a longer source reference.
The remainder stays opaque, including the newly observed branches with
no trailing bytes. This does not decode a damage amount or establish the
meaning of every packet-530 variant.

| Sample | Complete player-source reference records | Complete known-minion source records | Distinct minion sources | Minion source references after its own activity end |
| --- | ---: | ---: | ---: | ---: |
| 1 | 8,452 | 11 | 2 | 3 |
| 2 | 6,090 | 0 | 0 | 0 |
| 3 | 5,894 | 12 | 1 | 0 |
| 4 | 5,806 | 0 | 0 | 0 |
| Total | 26,242 | 23 | 3 | 3 |

The 23 references resolve to previously created standard-wave minions
on the opposing team. Twelve have no trailing bytes and eleven have four.
Three references occur approximately 0.434–0.501 seconds after the source
minion's own activity end. One of these coincides with the victim's
corroborated end, whose separate codec matches the full three-byte source
reference. This is a corroborated minion end-source candidate, not player
CS. Delayed damage is a possible explanation; the projectile or effect
mechanism has not been decoded. Do not discard a source merely because
its own activity has ended. The audit records that phase explicitly and
does not reactivate the source minion.

### Unread same-frame sources remain ambiguous

The stricter audit requires all packet-530 records for that victim,
chunk and both clocks to have readable references with resolved enemy
team context, exactly one distinct source, and agreement with the
end-source hypothesis. Any unread reference blocks attribution. Player
end hypotheses still require at least eleven payload bytes. The entire
end layout is not parsed, so the resulting credit stays candidate-level.

| Sample | Prior baseline player candidates | Added by complete reference reader | Prior candidates deferred for unread same-frame records | Stricter player candidates | Metadata minus stricter candidates |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 1,368 | 6 | 28 | 1,346 | 309 |
| 2 | 1,118 | 0 | 81 | 1,037 | 295 |
| 3 | 1,022 | 9 | 27 | 1,004 | 151 |
| 4 | 1,137 | 2 | 80 | 1,059 | 182 |
| Total | 4,645 | 17 | 216 | 4,446 | 937 |

No retained assignment changes player. All forty player counts remain
at or below metadata. The 216 deferred candidates are ambiguous, not
proven incorrect, and the 937 difference is not a count of decoded
minion-on-minion deaths or a decoder error rate. Most non-player source
symbols and other conditional packet layouts remain unknown. In
particular, the three readable minion identities do not provide general
coverage of minion, turret, pet or neutral-monster sources.

```sh
python tools/replay-research/minion_credit_research.py /path/to/*.rofl --source-references
python tools/replay-research/minion_credit_research.py /path/to/match.rofl --source-references --details > /private/path/minion-source-references.json
python -m unittest discover -s tools/replay-research -p 'test_*.py'
```

The detailed audit adds anonymous end-source candidates and the individual
known-minion source observations with both clocks, reference width and
source lifecycle phase. No raw payloads or account identities are exported.
The 94-test synthetic suite covers longer references, unknown symbols,
truncation, canonical and range checks, opaque trailing branches, unread
and conflicting simultaneous sources, and the normal ROFL pipeline for a
minion source after its own end. These tests are regression checks; the
four real local replays provide the corpus observations above.

## Moving to another patch

The file/chunk transport, clock handling, identity joins, selective
extractors, evidence model and regression tools are reusable research
infrastructure. Packet identifiers, substitution tables, conditional
layouts and game rules are build-specific evidence. A future patch can
change one without changing the others; similar-looking output is not
proof of compatibility.

For a new build, first record the exact build and fingerprint, validate
transport and clock framing, then compare packet families and layouts.
Re-establish direct identity labels where necessary, validate the
creation/position/end/cleanup joins and team/lane counts, and check
sources against separate end evidence. Retain an independent replay for
holdout checks. An unchanged field may reuse its parser only after those
checks; a changed field needs a new profile and evidence. Do not replace
or silently expand the current profile.

Both the research CLI and native reader continue to reject unverified
build/fingerprint pairs. A regression explicitly checks this with the
source-reference audit enabled. Once new evidence supports a native
profile, give it an appropriate cache revision so cached derived data is
not mistaken for validation. No future-build support is claimed here.
