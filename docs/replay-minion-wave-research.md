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
