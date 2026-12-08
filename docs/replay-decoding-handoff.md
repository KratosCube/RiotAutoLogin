# ROFL2 decoding — research handoff and protocol atlas

Updated 2026-12-04. **Start here when continuing replay research.** This supersedes the older feasibility checkpoint, not the underlying historical evidence. The goal is offline post-match spatial analytics in RiotAutoLogin (C#/WPF). Never launch or modify the game client, obtain live hidden information, or send replay bytes/account data to a service. A League EXE is not needed for this profile.

## 1. Repository and evidence status

- Minion follow-up (2026-12-07): [lane-minion research](replay-minion-wave-research.md) records the current four-replay creation, movement, type, lifecycle and source-reference audits in draft [PR #56](https://github.com/KratosCube/RiotAutoLogin/pull/56). The [packet-933 identity check](replay-unit-reference-research.md) adds a separate 255-label reference codec and explains 691 post-end keyframe objects without reactivating them. The atlas measurements below remain historical. Minion research streams are not yet integrated into the native map; source references and last-hit semantics have different evidence levels.
- [Minion-health prefix research](replay-minion-health-research.md) adds sparse candidate fields from the existing 28 HP labels. Unknown values stay nullable, and an explicit shared-codec experiment is separate from the default decoder. No full health codec or continuous HP stream is established.
- [Packet-309 follow-up](replay-packet309-research.md) decodes a separate internal clock with all 256 byte mappings directly covered, matching 71,278 transport clocks. A native C# audit is available through the verifier. The payload's unit/stat fields remain unresolved; the scoped HP-word probe supplies no gameplay HP decoder.
- Developer branch: `codex/performance-dashboard`. Initial native map integration: `014dc0bc83f0b4643d402cfae0fbc87d15b7086d`.
- Runtime source: [ReplayMapReader.cs](../RiotAutoLogin/Services/ReplayMapReader.cs) (build-bound transport, numeric codec, positions, ward/camp candidates, attachment, interpolation); [ReplayMapView.cs](../RiotAutoLogin/Controls/ReplayMapView.cs) (embedded WPF presentation), [ReplayDecoderProfiles.cs](../RiotAutoLogin/Services/ReplayDecoderProfiles.cs) (exact build/fingerprint allowlist); [native map guide](native-replay-map.md).
- Older reusable parser work: branch [codex/replay-codec-research at dc2a7fd](https://github.com/KratosCube/RiotAutoLogin/tree/dc2a7fd3b688771e639622d0cfbb79f0e7c83e7f/tools/replay-research), including rofl_transport.py, ward_research.py, byte_codec.py, record_tail.py, selector_record.py and synthetic tests. The dev branch's older Python transport toolkit is NOT the complete current decoder. Do not confuse these branches.
- This atlas records the offline Python prototype research (V1–V11), not evidence that the C# port produces identical results. All measurements below are historical prototype validation from two local inputs. Native parity and actual Windows UI need separate testing. The original source replays, match-specific exports, raw packet dumps, user/account identities, private timeline JSON, and EXE are deliberately not committed. The archived Python checkpoints were local and their paths are not portable. The build-level rules and tables needed to continue are documented here and in the native source.

### Scope

Both inputs: ROFL format 2, full client build `16.23.841.8428`, protocol fingerprint `8bbfcd5af2bc92db`. Sample A: 15,756,467 bytes, 1714.841 s, 1,066,862 game blocks. Sample B: 15,463,112 bytes, approximately 1472 s, 1,182,239 game blocks. Use local samples only; no match identifiers required for this documentation. A future sample must be checked for full build and fingerprint, not just major patch. The EXE inspected at an earlier stage appeared packed (high entropy, no obvious PKT_* registrations); it was never executed or emulated. No Riot API or EXE was used for the numerical decoding results.

**Evidence vocabulary:** measured = directly decoded from observed packet; candidate = constrained semantic association supported by counts/other families; reconstructed = estimated intermediate position; unknown = missing or contradicted. Counter equality alone is not coordinate evidence. Do not silently convert candidates to confirmed game events.

## 2. File transport

All offsets here are zero-based; slices exclude the end. Integer endianness is little unless explicitly stated.
- File header: ASCII RIOT; u16 format at 4:6 (2); fingerprint 6:14; u8 build string length at 14; ASCII build from 15.
- Last u32 = metadata JSON byte length. Immediately before JSON is a 256-byte opaque signature region. Locate and bound it; no cryptographic signature verification. metadata includes gameLength (ms) and statsJson (JSON-encoded player stats). 
- Chunk header is **18**, not 17, bytes: Python struct <IIBIIB (u32 id, u32 nextId, u8 kind, u32 rawSize, u32 compressedSize, u8 extra). Extra was 4 in samples; semantics unknown. compressedSize=0 means raw; otherwise Zstandard, decoded length must equal rawSize. Kind 1 gameplay; kind 2 keyframe (roughly every minute, same block grammar). Kind 3/4 semantics unresolved. A has 29 keyframes, 332,692 blocks, 112 families; 217 gameplay families.
- Each chunk resets timestamp, previous entity and packet ID. Block flag: low nibble channel, 0x80 u8 timestamp increment in milliseconds (otherwise f32 absolute seconds), **always a second f32 clock immediately after the timestamp**; 0x10 u8 length (otherwise 32-bit length); 0x40 reuse previous packet ID (otherwise u16); 0x20 signed i8 entity delta (otherwise u32). Then exactly length payload bytes. Store the two clocks separately. Do not use the extra clock as playback time.
- Bound file/chunk/decompressed sizes, counts, time/coordinates, and reject truncation. Native bounds: 256 MiB file and total decoded, 8 MiB/chunk, 10,000 chunks, 4,000,000 blocks; cancellation periodically. Unknown builds must fail closed.

Transport research command (older tooling):
```sh
python -m pip install -r tools/replay-research/requirements.txt
python -m unittest discover -s tools/replay-research -p 'test_*.py' -v
python tools/replay-research/rofl_transport.py /path/to/match.rofl --chunk-header-bytes 18 --extra-block-clock
```
For the newest semantics use the C# source and this atlas, not the old tool's unsupported-coordinate output.

Lane-minion creation and movement use a separate path. See the [minion wave research](replay-minion-wave-research.md) for packet 189, ID-bound candidate types, position joins and lifecycle validation.

## 3. Entity identity and object creation (channel 1, packet 187)

Player entity candidates 0x40000151..0x4000015A correspond to statsJson order, strongly supported by per-player ward counters, K/D/A, deaths, levels and base positions in both games. Validate team and champion roster; do not assume the same numbering on future builds/modes. Avoid exposing entity IDs in UI.

Creation: opaque conditional prefix | raw team byte | substituted low-ID VarUInt32 | substituted creation-time Float32. Snapshot: same general tail but **no timestamp**. payload[0]&4 distinguishes creation (0) and snapshot (1). payload[1]&64 set on all observed wards and clear on initial 49 camp marker records; candidate owner-presence flag only. ID decodes to envelope entity & 0x3fffffff, usually 2–3 varint bytes. Across both inputs 3184 creation + 5026 snapshot IDs matched. Team raw labels: 68 blue, 149 red, 189 neutral (not a decoded enum). 205 ward teams match owner; 4370 matched creation/snapshot teams agree. Creation timestamp matches envelope first clock within ~0.000501 s. No snapshot timestamp => null, not zero.

### Field-specific numeric codecs

Never translate every packet with a single LUT. For each table below the encoded byte is the index/key and the decoded byte is its value. Unknown values stay unknown.

Primary ID: mathematical transform `(((rol8(b,3)-8)&255)^0x69)`. Fits all 251 known LUT values and all 1476 tested A creation records. Previously unseen 0b,2e,ca,e2,e6 predict 39,00,27,66,46 (hex); mathematical predictions, not independently observed in that test. Use canonical VarUInt32 and verify against envelope.
Creation timestamp: substitute each byte, then **big-endian** Float32. Complete 256-byte LUT (concatenate 8 rows):
```
631c99da7aff2ef381090f57a18c22438be11f9580c5f0538db900ec891b2aea
15616c54a5ade808d7927105f65c5ed449f25a067dd03d03c6406213651a4d19
e4d37626fe443abed9ce6ff5c0acd5044c69a39679b3cd5f0a56d1787c36e29a
9060cb42937e73a784cfa29fe32b482f1051ba64328ff90c250b39f441a8752d
b2976a0ebcc2c40194b633b71d28c1d8114bb56ee7bd183e1e9134fd86fa3cef
5023e6df74de4aafa959aedd147f38d6f112aa4f8e3bfbc3e087829cf86b77ed
a0685dbfeeeb2c529e7b29a4e5bb37724547c91735c78a85552402985820b4ab
f73f83b8dc88b02767665bca4efc0dcc21076dd2db46301670b1319ba6c8e99d
```
Ward owner field 7:9 (VarUInt32 after substitution), partial decimal map:
```json
{"47":209,"3":2,"155":212,"108":218,"138":213,"182":214,"52":210,"168":216,"92":211,"152":215,"117":217}
```
Object name partial character substitution (decimal encoded byte to ASCII):
```json
{"127":89,"202":101,"238":108,"184":111,"193":119,"10":84,"198":114,"12":105,"183":110,"31":107,"142":116,"50":83,"228":103,"84":104,"1":87,"60":97,"173":100,"159":115,"9":67,"44":117,"162":98,"33":82,"216":49,"175":48,"106":86,"70":53,"169":95,"82":112,"25":85,"149":109,"244":77,"177":75}
```
Known names include YellowTrinket, SightWard, S5Test_WardCorpse, TestCubeRender10Vision, SRU_CampRespawnMarker, SRU_KrugMiniMini. Use earliest matching offset and longest name at equal offset; substring collisions (WardCorpse etc.) produce false mappings. A length-byte candidate from 456 records has 6 non-conflicting symbols, not a general string parser.

## 4. Ward ownership, lifetimes and type

Placement: channel 1 packet 1143 length 2–4 on champion, then packet 338 length 3, last byte 238 (0xee) on ward. Join within the same chunk AND exact two clocks, nearest owner, max 32 blocks, consume owner once. Match packet 187 creation and packet 1012 position for that ward at exact same clock tuple. Compare per-player counts to WARD_PLACED; also cross-check owner field where possible.

End candidate: packet 1197 on same ward entity. A: 99 unique end records (15 len26, 71 len27, 13 len29), six missing ends. Kill candidates: preceding packet 270 len6/7 on killer, 1197 len29 yields A 13/13, B 18/19; len28 added using B gives B 19/19. Per-player WARD_KILLED counters agree. Do not equate every 1197 to a kill. Keyframe presence is the independent lifecycle check: predicted start <= t < end matches 180/180 A and 164/164 B ward occurrences, no extras/missing. The native port uses the candidate end directly but does not yet expose the killer association. Unknown end remains unknown; do not guarantee survival beyond last observation.

Type candidate by 187 byte[21] (hex):
- 40,83: Control ward (pink).
- da,42,85: yellow trinket.
- f2,7d,3a: support/sight.
- Farsight uses the exact `BlueTrinket` signature or the alternate literal plus inventory corroboration documented below.
Control candidates cross-check WARD_PLACED_DETECTOR for every player: A 5, B 4. A 58 trinket/42 support/5 control. B 65 trinket/26 support/4 control/5 unknown. Validate classes again for additional replays. A 51 likely trinket expiries agree within 0.5 s with 90 + (mean champion level at placement - 1)*30/17; 22 likely 150 s expiries; 13 kills, 13 other ends, 6 not observed. Lifetime classification does not distinguish every replacement, removal, or ward type.

## 5. Absolute spatial decoder: channel 1 packet 1012

**This is the breakthrough that supersedes the early unsolved 187-coordinate work.** For the 63-byte fixed layout, substitute using the full 256-byte LUT named Codec in ReplayMapReader.cs, then read:
| Byte slice | Type | Meaning |
|---|---|---|
| 47:51 | LE f32 | world X |
| 51:55 | LE f32 | world Z |
| 55:59 | LE f32 | direction X |
| 59:63 | LE f32 | direction Z |

Accept only finite X/Z in [0,15000] and abs(dx²+dz²−1) < 1e-6. Y is unknown. Same LUT may decode longer champion fixed tails (last 16 bytes), but other variants need separate parsing. Avoid applying to packet 187 or any other family automatically. Initial signature used for fitting at 15:39 = a6a6a6a6a6a6a6a6a6a6a67b98a6a6a6a6a6a6a6a6a6a6.

Reconstructing LUT if a patch changes: collect distinct raw direction pairs (8 bytes). Use known unit vector constraint and IEEE754 structure, not guessed ward locations. Initial high-byte magnitude classes (hex encoded: decoded magnitude high byte decimal): 98/2a:63, 1d/1a:62, f0/d4:61. Fixed labels (hex -> decimal) a6:0,7b:128,98:63,2a:191,b2:53,1d:62,1a:190,f0:61,d4:189. These were derived during A exploration; do not assume they carry over. Split unique eligible vectors by first SHA256 byte <204 train, otherwise holdout. For each 4-byte float let h be magnitude high byte, q = L[b2] + L[b1]/256 + L[b0]/65536, base=2^(2h−127); abs(value)=base*(1+q/128) for q<128, otherwise base*(2+2*(q−128)/128). Fit unknown labels continuously in [0,255] using constrained least squares on sum of squares minus one, analytic Jacobian (derivative 2*v*base*(1 or 2)/128 times byte weights). Constrain q mantissa groups from magnitude classes: high class 63 upper byte <=128; pair 63/63 upper <=93.999, 62/63 high-side byte 93..126, 61/63 125..128. Round only if all labels are close to integers and result is a full bijection; no forced assignment. Check exact Float32 unit norm afterwards. A 698 train, 191 holdout, all 889 eligible, max squared norm error 2.384218e-7, holdout max 2.057662e-7, max rounding distance .037297. 160 excluded signature-matching strings: 69 also unit, 91 unresolved. Holdout is conditional on exploratory choices; the independent B fixed-table check is 992/992 eligible vectors. Full table in runtime source is the authoritative frozen profile.

Ward positions: A 105/105, B 100/100. A 98 even integer pairs, 7 fractional/non-grid. A 161 of 180 ward snapshots exactly equal creation; 19 occurrences belonging to 11 wards differ (max 66.502 units); preserve the original placement and later observations separately. Unknown time/cause of movement; use latest observation at/before time, not backfill. Three of 12 initial camp position anchors match independent 16.18 assets within .001 units; other nearest distances <=158.114, total 601.113 vs 10,185.464 with swapped axes. All ten spawn positions correct team base. No precise in-game minimap calibration yet.

### Historical spatial dead ends (do not repeat)
187 ward words 9:13,13:17,17:21 (camp 7:11,11:15,15:19). First/third correlate respectively to 1012 51:55 and 47:51 and reversed 1197 18:22 and 10:14, particularly high bytes; quantization suspected but not proven. A holdout 268 known correct /88 unknown high bytes; one training conflict. 68 WardCorpse creations, 57 unique spatial candidates, 56 share exact ward end clocks; corpse neutral team is not ward team. Cross-codec correlations cannot determine absolute values. Previous arithmetic searches over rotate/add/XOR/composed substitution, and fitting approximate minimap rectangles, were insufficient: two feasible coordinate models differed >305 units. Never treat approximate map annotations as exact Float32 plaintext. 187 and height Y remain unsolved even though 1012 supplies horizontal positions.

## 6. Champion paths: channel 2 packet 96

V6/V7 single-lane exploratory parser recovered 8811 / 8528 observations. **Use V10 full-group grammar instead.** For each byte subtract 0x97 modulo 256. Candidate body offset s in range(3,min(12,len−12)); reconstruct body by concatenating v[s::2] then reverse(v[s+1::2]). Accept only exactly one candidate whose entire body is consumed by the constrained grammar. Observed offsets 4–8. Header and counter meanings remain unknown. Do not skip unconsumed trailing bytes. No assumed fixed offset.

Each entry: little-endian u16 flags, u32 entity, f32 speed (10 bytes); low-byte bit0 indicates one extra byte; low-byte bits1..7 = point count n; high byte 0 or 2 in accepted profile. Check n 1..64, entity 0x40000000..0x40ffffff, speed finite 0..3000, max 512 entries. Bitmap length ceil((2*n−2)/8), least significant bit first. First point absolute signed i16 X and Z; subsequent axis values use i8 signed delta relative to previous same axis if corresponding bitmap bit set, otherwise signed absolute i16. Bits alternate X then Z. Convert to world X=7358+2*x, Z=7412+2*z. Bounds as above. Emit all champion entries at packet playback time, with first point current observation, rest planned route. Not independent measured positions at future times. The packet body grammar reference is ROFL-X waypoints.rs; the outer subtraction/interleave was inferred for this build.

| Validation | A | B |
|---|---:|---:|
| Game packet 96 groups | 38884 | 33346 |
| Parsed uniquely | 38882 | 33321 |
| Unresolved | 2 | 25 |
| Champion observations (no keyframes) | 41130 | 37426 |
| Overlap with older parser, exact XY match | 8811 | 8528 |
| Observations through 40 seconds | 356 | 265 |

Keyframe channel 1/1012: use same LUT; fixed tail last16, X/Z>50 and <=15000 plus unit direction. Alternate path layout: search last decoded LE entity ID occurrence at i, require i>=9, i+8<len, p[i−7]==2, p[i−1]==0, u16 count at i−2 even 2..64, f32 speed at i+4 finite >0 <3000; path starts i+8, n=count/2, same bitmap grammar, consume whole record. Initial fixed-tail A only 106/290; after path layout A 286/290 and B 247/250. These are candidate layout checks, not all packet 1012 types. V6 comparison 20 observations <0.5 s apart vs Float32 positions, median distance 1.78 units. V7 partial paths A 5247 multipoint, 4592 adjacent comparisons <=3s: median uncorrected path error 38.57 vs hold 176.33; B 4972 paths, 4491 comparisons, 31.24 vs 162.44. The full-group decoder increases observations, not the accuracy of every extrapolation.

### Presentation is not another decoder

Keep samples sorted by timestamp, binary search last <= t. Interpolate only plausible motion between nearby observations; prefer recorded path when predicted endpoint agrees with next observation (<=100 units), optionally correct endpoint linearly; otherwise short linear fallback. V7 did not cross >4s or large position jumps. V10 additionally treats long nearly stationary periods as stationary and permits longer path fitting to a nearby subsequent observation if plausible speed; opening <=60s may project the observed path at recorded speed for <=15s then hold endpoint, marked uncertain. Exact current runtime thresholds are in ReplayMapReader.At, not a protocol specification. No teleport/recall/death state inferred from missing packets alone. Old position stale >3s, normally hide >8s after opening minute; never hide stationary champions just because no movement message arrived. HTML V10 checked 81 samples per match at 0.5s increments through 40s, ten markers each; visibility is not ground truth.

## 7. Camp respawn marker lifecycle

Packet 187 creation signature (raw encoded substring, hex) 322119a9093c955221ca9f523cc1b7f43cc61fcac6 = SRU_CampRespawnMarker. Alternative red-side Blue Buff signature cd9b9cb2eddd8e7dc15a4de6; only accepted if nearest anchor is red-side Blue Buff and observed lifetime 299..301s. Pair 1012 length63 with exact creation clocks and entity; match nearest known camp anchor (<200 world units), 1197 unique end, keyframe presence agrees. Anchor list in native source; older 16.18 assets are used for identification, not exact runtime locations.

A initial 25 intervals/23 ends/71 keyframe occurrences; alternate adds 5 intervals (300s each), final A 30 intervals/28 ends/96 matching occurrences. B 28 intervals/91 matching occurrences. The marker is evidence for respawn timer interval, not an exhaustive monster death/spawn history. Dim state outside observed intervals; missing end unknown. No universal timer schedule; no verified Baron/Herald/Grub/Scuttler lifecycle. Packet 370 candidate jungle timer updates: 22 correlated events gave 60 substitution labels with no conflicts in exploration; no complete numeric decoder/table preserved here, do not implement from guess.

## 8. Yuumi attachment (channel 1, one Yuumi match only)

Join by exact chunk and both clocks, only champion entities.
- Yuumi packet 882, one byte ac = attach candidate; a4 = detach.
- At attach host packet 758 len13 starts 6a35, bytes[4:] = c514ae726444279e6e. Exactly one allied host, corroborated by host 1025 len33.
- At detach, host 758 len1 byte 6b. If ending host mismatches, inspect original host 1025 len1 f4 within preceding 1s; if uniquely found, host-follow ends at release; otherwise unknown.
- Pair non-overlapping intervals. Do not infer host from nearest position. B 30 intervals, 29 matching end hosts, 25/25 keyframe states agree, 16 attached positions within max 5.421 units of host; total ~841.65s. Final mismatched host has .501s uncertainty. Single-match semantic evidence. Render smaller offset circular icon adjacent to host; offset is visual only, physical coordinates follow host. Detached stale position marked uncertain. Other attachment-like abilities untested.

## 9. Additional decoded fields not yet used by native map

These are earlier broad-field findings. The native port now uses the death field and killer join described below. Levels and full K/D/A are still research findings. All partial LUT values below are decimal.

Level: channel 1 packet 1011. Selector bits 3..5 of first byte. 0 => inline level2 (champion payload 85); 1,2,5,6 => one dynamic byte. Higher champion headers 8d/b5/ad/95. Level/K LUT:
```json
{"114":3,"197":4,"81":5,"94":6,"157":7,"67":8,"95":9,"129":10,"148":11,"248":12,"154":13,"137":14,"174":15,"143":16,"147":17,"239":18,"124":19}
```
144+123=267 champion updates, counts match LEVEL−1, no cap at 18 (19 observed). 3985 other entity records fit selector structure but not classified. Packet 677 may be skill allocation, not level.

K/D/A: channel 1 packet 700; two-byte header K bits0..2, D bits3..5, A bits6..8; **body order K,A,D**, one substituted byte per dynamic field.
| Field | Inline selector:value | Dynamic selectors |
|---|---|---|
| K | 3:1,7:0,0:2 | 1,2,5,6 |
| D | 5:1,7:0,2:2 | 0,1,4,6 |
| A | 5:1,7:2,6:0 | 1,2,3,4 |
K shares level LUT (10 common symbols checked). A LUT:
```json
{"222":3,"251":4,"242":5,"215":6,"250":7,"255":8,"246":9,"243":10,"254":11,"203":12,"194":13,"247":14,"202":15,"207":16,"198":17,"195":18,"206":19,"235":20,"226":21}
```
D LUT:
```json
{"22":3,"203":4,"167":5,"17":6,"31":7,"196":8,"132":9,"209":10,"128":11,"170":12}
```
Counts match K+D+A for all 20 players. Model constraints: monotonic individual counters, sum increments exactly one, death stream ties, final totals match metadata. All six field orders searched, only K,A,D consistent. Train on A: 212/212, frozen on B: 133/135, two unknown high kill symbols, zero known contradictions. Expanded table uses both. Unknown selectors must not be guessed.

Deaths: channel 1 packets 67 and 1183 at exact same victim and both clocks; A 61 pairs, B 50 pairs, all have KDA update. 67 len5 is a death-state signal with a partially recovered timer (see below). 1183 last2 substituted canonical VarUInt32 low ID; killer entity=low|0x40000000. Partial LUT:
```json
{"246":209,"235":2,"66":215,"165":217,"60":213,"209":210,"13":214,"37":218,"198":212,"57":211,"5":216}
```
Fit from 59 unambiguous single-kill contexts in A; 61/61 A and 50/50 B, 48 independent single-kill contexts B; all kill counts match, no same-team killers, 107 unambiguous assist-team contexts agree. One simultaneous double kill needs decoded identity not time alone. Executions/non-champion killers not validated. Fixed bijection between last4 of 67 and aligned field of 1183 failed.

The C# port in `ReplayMapReader.Deaths.cs` uses gameplay channel 1 only. It
joins the five-byte state packet, recognised enemy killer tail and decoded
positive death count by victim, chunk and both clocks. It coalesces identical
repeats and skips conflicting values, duplicate death ordinals and counts
after a gap. These are corroborated experimental events. The C# verifier
returned 61 and 50 deaths on the two original files. A third match remains
necessary to validate generalization.
The portable verifier reports `replayDeaths` without identifying players.
Synthetic checks cover simultaneous victims, inline and dynamic counts,
clock mismatches, and invalid or conflicting killer identities.

### Champion respawns (16.23.841.8428)

The 1098 marker is paired with 415 and 631 on gameplay channel 1, for the same
player, chunk and both clocks. Its 13-byte form has a header from
`56/5a/5c/5e`, four uninterpreted bytes and an eight-byte team signature. The
9-byte form uses header `50`, omits those four bytes and has the same team
signature. The signatures are in `ReplayMapReader.Respawns.cs`. Neither the
intermediate four bytes nor the numeric meaning of the signature is established.

Every observed triplet follows a death. The first independent movement sample
is 33–67 ms later, within 250 units of the player's team fountain. In these
matches it is more than 1,000 units from the previous observation. Distance
from the previous point was used as a cross-check only, because a champion can
die inside the fountain. The 13-byte form occurs 58 times in match A and 40 times
in B. The 9 additional instances of the short form were discovered in B.

The native reader retains one unique marker per confirmed death interval and
requires a real position sample within 100 ms of the marker. It uses the marker
time for the respawn and sets the matching death's end. It keeps intervals open
when the marker is missing or ambiguous. The verifier returned 58/61 and 49/50
respectively. The four unmatched deaths are in the final 5–35 seconds of their
matches, with no respawn observation before the end. Executions and other
resurrection mechanics still need independent validation.

#### Partial death timer

Packet 67's final four bytes fit a per-byte substitution over a little-endian
Float32. A trial fixed encoded `5a → 00`, `74 → 41`, `e8 → 42` (hex),
then fit a one-to-one byte mapping against the measured alternate-clock
death-to-respawn interval in A. The Float32 target was allowed to be at most
34 ms below the interval or 1 ms above it to allow tick-scale timing variation.
Only byte values unique under those assumptions were kept. The model
constrained 34 of 79 observed encoded symbols uniquely, including the three
fixed labels. The frozen partial table fully decoded 29 of 49 paired events in
B. The decoded interval was 0.24–31.49 ms shorter than observed. Other values
are underdetermined at this timing precision. The native reader uses the
observed respawn marker for interval ends and does not apply the timer model.

### Champion recalls (16.23.841.8428)

The 45 family carries different signatures for the start, natural end and
interruption of a recall channel. The C# port in `ReplayMapReader.Recalls.cs`
requires corroboration per player, chunk and both clocks.

| Edge | Channel 1 packet evidence |
|---|---|
| Start | A known 14-byte 45 start signature, a matching 3-byte 1143 cast marker, and packet 1025 with 15 or 20 bytes |
| Complete | A known 16-byte 45 end signature and the 14-byte 714 transition signature for that player's team |
| Interrupted | A different 14-byte 45 signature, a compatible 4-byte 729 marker, and 1025 payload `f4` |

A 15-byte 1025 start variant consistently precedes an eight-second channel.
The 20-byte variant precedes a four-second channel. Hand of Baron is one game
mechanic that shortens recall. The decoder labels the observed duration and
does not attribute an individual channel to a buff without separate evidence. A completion also needs the first actual
position sample to be in the player's fountain within 100 ms. A fountain jump
by itself, or a 714 message with a different payload, is insufficient. Four 714
messages with other payloads coincided with interruption; none was a return.

| Validation | A | B |
|---|---:|---:|
| Started and paired | 88 | 68 |
| Completed in about eight seconds | 51 | 49 |
| Completed in about four seconds | 7 | 2 |
| Interrupted | 30 | 17 |

All 109 completions are followed by a fountain observation after 33–67 ms. Of
the 47 interruptions, 42 have a position within 100 ms and none of those 42
is in the fountain. The 24-byte variants of 45 occur only within a detected
recall interval in these files (2,045 records in A and 1,662 in B). Each normal
completion contains 30 of these records and each short completion contains 15,
usually spaced by 267–268 ms. The payload semantics are still unknown and these
periodic messages are not necessary for the native decoder.

The offline verifier reports completed and interrupted counts. Each accepted
interval keeps playback-clock start and end separately, and uses the second
clock to check the duration. Unknown, orphan or conflicting edges do not create
intervals. Other return abilities, the cause of an interruption and additional builds
require separate validation.

### Summoner Teleport sequence (16.23.841.8428)

The native reader correlates the cast, launch, and terminal phase of Teleport.
Every packet in one phase must agree on player, chunk and both clocks.

| Phase | Channel 1 packet evidence |
|---|---|
| Cast | 875 length 28 with the frozen signature, 1025 length 27, and 111 length 17 with suffix `cd7f7f90` |
| Launch | 978 payload `18`, 607 payload `db`, 356 payload `5e`, and the same 12-byte token from 111 bytes 1:13 |
| End | 978 payload `19`, 607 payload `da`, 356 payload `5f`, and 1025 payload `f4` |

The repeated token changes between targets and remains identical between cast
and launch for every observed sequence. Its numeric fields are opaque and
must not be interpreted as a destination. Arrival signals also sometimes repeat
without the channel-cleared message. Those messages do not create a second
event. The reader keeps cast as `Time`, launch as `ChannelEnd` and the terminal
signal as `End`. The two clocks must agree on the elapsed interval.

A has nine complete sequences, B four. The cast-to-launch period is 3.005–3.015 s
and the entire sequence takes 4.667–8.019 s. Twelve sequences have a distant
movement observation within 0.467 s of the terminal signal. The other sequence's
next position is 6.814 s later, too late to use as an exact landing position.
The native output does not assign destinations or draw projected travel paths.

Seven sequences in A and four in B agree with the footer's cast counts for the
players who selected Summoner Spell 12. The two additional A sequences belong
to the two players assigned TOP, both without selected Teleport. This is
consistent with the quest reward described in [Riot's patch 26.1 notes](https://www.leagueoflegends.com/en-gb/news/game-updates/patch-26-1-notes/),
but the decoder does not assign the source of the spell. Requiring a selected
Teleport would discard these sequences. No interrupted Teleport was identified
in these two matches. A missing phase stays unresolved.

### Enemy-team visibility (16.23.841.8428)

The two-byte visibility messages in gameplay channel 1 use packet 66 for
entering a team's vision and 696 for leaving it. Payloads `77 8f` and `77 db`
name the blue and red **viewing teams**, respectively. The block entity is the
unit being observed. Older profiles use different packet IDs and payloads.
See [ROFL-X's separate 16.19 analysis](https://github.com/Toastaspiring/ROFL-X/blob/88954be66da506f188fbd134944fdfd8334ad846/docs/EXPLORE.md#the-visibility-pair-decoded-on-1619)
for a related method.

| Validation | A | B |
|---|---:|---:|
| Game records, packet 66 | 434,902 | 517,063 |
| Game records, packet 696 | 7,057 | 6,444 |
| Enemy visibility changes on champions | 1,605 | 1,363 |
| Champion checks against post-opening keyframes | 275/275 | 239/239 |
| Ward creation frames with an own-team enter signal | 105/105 | 100/100 |
| Wards with at least one enemy enter signal | 49 | 54 |
| Enemy visibility changes on those wards | 99 | 140 |
| Ward checks against keyframes after a known transition | 47/47 | 55/55 |

Both streams alternate for each champion. Across 2,968 champion records,
every viewing-team value matches the opponent. The own-team ward records on
creation independently label both byte values. Keyframe packet 66 records
contain the own-team entry and, when the unit is visible, an additional
enemy-team entry. Startup snapshots at time zero are captured before the
gameplay initialization updates with the same playback timestamp. Five
champions per replay have a different state between those two sources at
zero. At positive keyframe times, all 514 champion checks with a known prior
transition agree. Six further positive-time observations precede any known
transition. Keyframes were used for validation and are not appended as
gameplay changes.

The C# reader keeps separate enemy visibility traces for each champion and
each corroborated ward. It never uses the entire million-record unit stream
as stored map data. It retains same-tick changes in stream order, ignores
invalid payload values, and bounds ward updates by the observed lifetime.
Before the first change the trace is unknown. A last visible state without
an observed exit has no measured end. For summaries, apply the selected
time bounds and distinguish complete observations from censored intervals.

These signals can support vision exposure and how often a ward was spotted.
They do not name a source of reveal, indicate that a specific ward spotted
a champion, or provide a vision radius or fog-of-war geometry.

### Inventory item IDs and Farsight variants (16.23.841.8428)

Channel 1 packet 840 records inventory additions or updates, including ordinary
purchases, free grants, quest upgrades, and temporary inventory loads. The
profile decodes a canonical two-byte VarUInt32 item ID. The two bytes start at
offset 4 for payload lengths 7 and 10, and offset 8 for lengths 11, 14 and 15.
Other lengths are unvalidated. Apply the following to each encoded byte before
reading the varint:

```text
decoded = ((encoded + 23) mod 256) XOR 0x0f
```

The low five decoded bits match `(24 - encoded) mod 32`. Candidate ID pairs
were narrowed against the footer inventory for each player. Constraints on
known items in replay A produced 48 unique labels, all matching the final
arithmetic transform. Both replay footers constrain 69 labels, also with zero
conflicts. The complete transform reads 261 records in A and 312 in B. For each
player, every distinct nonzero final item ID from `ITEM0..ITEM6` occurs in the
decoded stream (64 player/item pairs in A, 59 in B). This checks presence,
not final quantities. The independent slot reconstruction is described below.

The 7- and 11-byte forms ending in `f6` with item IDs 3340, 3363 or 3364
record trinket assignments to slot 6. The last assignment agrees with `ITEM6`
for all 20 players. There are 13 such observations in A and 15 in B. All 123
yellow ward placements coincide with trinket 3340 as the latest assignment.
The decoder preserves item ID and clock for all supported 840 records. Those
counts refer only to the three trinket IDs. The full slot decoder also finds
one temporary assignment of item 3513 to slot 6 in each file.

The previously recognized Farsight name has selector and literal bytes
`6c d7 ee 2c ca 0a c6 0c b7 1f ca 8e`. The known first-name substitution
reads `?lueTrinket` and its seven-byte `Trinket` suffix matches
`YellowTrinket`. Two other exact name prefixes were found in the four
previously unknown records:

- `3e ac 11 01 f3 13 ff f3 05 d1 fb 0d`
- `81 0c 70 40 56 76 42 56 44 30 3e 6c`

All five placements followed the same player's observed switch from 3340 to
3363, with no later trinket assignment during the match. The two alternate
forms are classified as Farsight only when the most recent slot-6 assignment
at placement is 3363. The classification is corroborated by the corresponding
inventory timeline. The alternate encoded strings are still opaque, and the
profile does not infer a type for other names from the final inventory alone.
The native verifier now classifies all 205 wards in the validation set.

#### Inventory slots, removals, swaps and snapshots

| Channel 1 packet | Evidence recorded |
|---|---|
| 840 | Item ID and assigned inventory slot |
| 797 | Slot cleared, with no established reason |
| 226 | The two slots exchanged |
| 415 and 1214 | A full inventory observation that replaces the reconstructed state |

For 840, the low three bits two bytes before the item ID form the slot
selector. Inline values `5,1,7` give slots `0,1,2` respectively. The other
observed selectors consume a byte after the ID. Dynamic encoded slot bytes
`9e,24,50,f6,78,83` give slots `3,4,5,6,7,8` respectively. Packet 797 uses
the same slots with selector bits 3..5 of the first byte. Its 6-byte form uses
an inline slot, and its 7-byte form carries a dynamic slot in the last byte.
The later operations are applied in observed order, including packets with the
same clock.

Packet 226 uses the same inline selector for one slot in bits 0..2. Its
second slot is selected by bits 3..5. Values 5 and 7 give slots 2 and 1
in the one-byte form. Observed two-byte forms use the item byte transform on
the second byte, where `f4` yields slot 4 and `f5` yields slot 3.

For packets 415/1214, the `31 18` header precedes a count byte. In observed
forms, the inventory count is 2 plus the weighted values of bits 2, 5 and 4
of that byte (weights 1, 2 and 4). Each item entry carries the same item-ID
and slot encodings as 840. Some prefixes and tails contain additional state
that remains opaque. The parser requires descending, distinct slots, the
declared count, full payload consumption, and a unique resulting inventory.
It bounds the search and rejects ambiguous or truncated snapshots.

| Validation | A | B |
|---|---:|---:|
| Item assignments | 261 | 312 |
| Slot clears | 159 | 212 |
| Slot exchanges | 12 | 5 |
| Complete inventory snapshots | 66 | 56 |
| Final slots matching footer `ITEM0..ITEM6` | 70/70 | 70/70 |

Adding the exchange decoder raised footer coverage from 128 to 137 of 140
slots. Applying decoded snapshots resolved the last three mismatches. Example
snapshots also restore earlier items during shop sequences without a fresh
840 message. This establishes the resulting state, not the cause of the
refresh. Footer validation includes empty slots and repeated item IDs, but
does not establish the quantity of a stack or when an intermediate change was
unavailable. The runtime exposes recorded events, snapshot state, and
reconstruction at a playback time.

#### Recorded gold value in packet 840

The last four bytes in the 10-, 14- and 15-byte inventory forms carry a
big-endian Float32 item value. For each encoded byte, add 3 modulo 256 and swap
adjacent bits (0 with 1, 2 with 3, 4 with 5, and 6 with 7). The 7- and 11-byte
shapes omit the field.

Validation uses [Riot Data Dragon item data for 16.23.1](https://ddragon.leagueoflegends.com/cdn/16.23.1/data/en_US/item.json).
The frozen transform yields 214 values in A and 260 in B. Against the catalog's
full `gold.total`, 212 values in A and 256 in B agree. The six other values
have independent context:

- Three Control Wards report 40 gold despite a catalog value of 75. In all
  three cases, the buyer had already acquired the upgraded support item.
  The discount agrees with [Riot's support quest rule](https://www.leagueoflegends.com/en-gb/news/game-updates/patch-26-1-notes/).
- Three Your Cut tokens report 320, 330, and 320 gold despite a catalog
  value of zero. Each coincides with a decoded kill credited to Pyke in
  the same replay. The catalog describes this token as a gold reward.

The native field is `ReportedGoldValue`. It can contain the full value of an
item even when components were consumed in the same transaction. Both recorded
Infinity Edge assignments report 3,500 while an existing slot clears at the
same clock. The field is not an authoritative amount spent, or the player's
gold balance. Keep a missing field null.

The first four bytes after the 840 header in the longer forms remain a
candidate balance field. Opening-shop repeats support labels for 500, 100
and 50 gold. Neither the additive signed-bit-permutation search nor matching
797 bytes from the same clock yielded a consistent full codec. Exact gold
balance, stack sizes and sale/consumption/undo reasons remain unverified.

## 10. Buildings, plate events, assets

### Structure destructions (16.23.841.8428)

The native reader emits `StructureDestructions` with the target structure's
replay address, type, defending team and gameplay time. It joins channel 1
signals on address and the full `(chunk, time, extra clock)` key. The observed
address range is `0x4000012b..0x40000150`. The range also includes other
objects, so an address by itself is insufficient.

| Target | Initial keyframe discriminator | Gameplay packet 172 byte 1 | Same-clock corroboration |
|---|---|---|---|
| Outer turret | 1012, 41 bytes, bytes 3–5 `8974ad` | `b4` or `34` | 557, 29–33 bytes |
| Inner turret | 1012, 41 bytes, bytes 3–5 `ed024d` | `b4` or `34` | 557, 29–33 bytes |
| Base turret | 1012, 41 bytes, bytes 3–5 `ef034d` | `b4` or `34` | 557, 29–33 bytes |
| Nexus turret | 1012, 41 bytes, bytes 3–5 `fd2a4d` | `b4` or `34` | 557, 29–33 bytes |
| Inhibitor | 1012 `be71a6` and 947 `91` | `36` | 47, 3–6 bytes, plus 947 `80` |
| Nexus | 1012 `be71a6` | `f1` | 47, 3–6 bytes |

The turret snapshot prefix is `bf74f5`. The separate 1012 variant
bytes `7672ad` occur on the two fountain turrets and are excluded. The short
1012 value occurs on several object classes. Packet 172 is 116 bytes in this
cohort and starts its invariant section at offset 2 with
`5b767676767676767601010101`. In two destruction frames the first
announcement uses `34` and the repeat uses `b4`. Emit a single event per
entity and time. The defending team is the team's channel 1 packet 66
selector in that object's earliest keyframe observation through 61 s
(`778f` blue, `77db` red). Both teams can see a structure later. An
ambiguous first observation yields no attributed event.

| Defending team | A turrets | B turrets | A inhibitors | B inhibitors | A nexuses | B nexuses |
|---|---:|---:|---:|---:|---:|---:|
| Blue | 11 | 2 | 2 | 0 | 1 | 0 |
| Red | 4 | 9 | 0 | 1 | 0 | 1 |

All turret and inhibitor counts match the opposing team's aggregated
`TURRETS_KILLED` and `BARRACKS_KILLED` metadata respectively. Each nexus
defeat matches the losing team. Positive keyframes after each of the three
inhibitor kills contain 947 `81` on the same address. No inhibitor in these
samples survives long enough after a kill to observe a respawn. Both files
were used to determine the layout, so a separate third replay is still
needed for a holdout.

### Turret and nexus coordinates from keyframes

Channel 1 packet 944 carries two big-endian Float32s (world X, Z) in its
final eight bytes. The coordinate offset is 4, 8 or 9 for payload lengths
12, 16 or 17 respectively. Decode each byte with the 256-entry
`SnapshotPositionCodec` in `ReplayMapReader.Structures.cs`. This is a
separate substitution from packet 1012.

The full substitution was recovered by pairing the 16-byte variant in A
with already decoded packet 1012 Float32 coordinate tails. Join on
`(chunk, entity, game time, extra clock)` and require finite, in-bounds
1012 coordinates with a unit direction vector. All 256 byte values
occur, with no contradictions or repeated decoded values. The previous
53-pair map based on approximate map anchors is superseded.

| Validation cohort | 12-byte 944 | 16-byte 944 | 17-byte 944 |
|---|---:|---:|---:|
| A, exact matches to 1012 | 36/36 | 1,661/1,661 (fit) | 1,855/1,855 |
| B, exact matches to 1012 | 36/36 | 1,313/1,313 | 2,049/2,049 |

The native reader uses 12-byte packet 944 from the opening keyframe to
populate `StructureSites`. It identifies turrets by their 1012 signature,
takes the defending team from unambiguous initial 66 visibility and joins
geometry by entity address. For turrets, `StructureDestructions` and
`StructureSites` use the same address. This located all 26 decoded turret
destructions across A and B. There are 24 turret locations in each replay
including both fountain turrets. Later 944 turret positions are
identical to the opening positions in both files.

Most lane/nexus turret positions match the older map assets exactly.
Three recorded positions differ. Use the exact wire values.

| Structure | Team | X | Z |
|---|---|---:|---:|
| Top base turret | Blue | 1167.16626 | 4274.63135 |
| Nexus turret near top approach | Blue | 1758.49670 | 2246.05078 |
| Bot outer turret | Red | 13861.38184 | 4516.81006 |
| Fountain turret | Blue | 105 | 134 |
| Fountain turret | Red | 14576 | 14693 |

Nexus positions are recorded on separate entities whose addresses differ
between games. Identify these entities using a 68-byte opening packet 187
with first byte `cc` and the following bytes at offsets 29–40. Require
a unique candidate for the team and 944 coordinates on the same entity.

| Team | Packet 187 signature | X | Z |
|---|---|---:|---:|
| Blue | `c9e646b9ed0cebebc9aafc03` | 1550.6689453125 | 1660.3189697265625 |
| Red | `cddd9eebed0cebebcddddeeb` | 13243 | 13235 |

In both replays, the two locations also decode from packet 1012 on the
same geometry entities and match the [public map site data](https://github.com/Sir-Teo/web-lol/blob/e17bb830c3d6bb565cbec2260103a77c42801636/docs/reference/rift-layout-source.json).
To match a nexus destruction with its site, use the defending team and
the `Nexus` kind. The destruction target address and geometry address
are distinct.

No inhibitor address or early coordinate-bearing entity yielded a 944
position at an inhibitor site. The native output has precise turret and
nexus coordinates. The map renderer's timed structure events still come
from the saved API timeline.

### Timed turret plating states (16.23.841.8428)

For outer, inner and base turrets, channel 1 packets 1182 and 410 both
carry the cumulative number of lost plates. Use the 17-byte gameplay
variants in `ReplayMapReader.Structures.cs` and join by entity and the
full `(chunk, time, extra clock)` key. Three byte signatures represent
each count from 0 to 5. The paired packets may use different signatures
for the same count. Require matching sets of decoded counts. At 0 s, the
paired messages establish the initial state. The final plate has its
own three signatures and must share the destruction clock. The
`TurretPlating` records carry the defending team and join to exact
`StructureSites` by address.

The protocol records multiple cumulative updates when several plates
break in a single frame. Emit the observed counts in order with the same
time. Skip repeat counts and do not fill in missing intermediate updates.
Packet 1182 also carries the same signatures in keyframes when the
17-byte variant is present. That independent snapshot field corroborates
the gameplay state. Other widths, including 1 and 24, have different
layouts and were excluded.

| Validation | A | B |
|---|---:|---:|
| Initial paired states | 18 | 18 |
| Plate losses on blue turrets | 45 | 12 |
| Plate losses on red turrets | 22 | 39 |
| Turrets with all five losses and a confirmed destruction | 13 | 9 |
| Losses with a same-frame 875 effect signature | 62 | 45 |
| Losses without that effect signature | 5 | 6 |
| Independent packet 1182 keyframe states agreeing with gameplay | 498 | 396 |

All three variants for each of the six counts occur in A. The codebook
then decodes B without changing a signature. No recognized 17-byte
gameplay cohort disagreed between the two packet IDs. B contains one
frame with three distinct plate changes on the same tower. The packet
875 effect (37 bytes, bytes 2–36
`8c1b8bd41e4e4e0257c0ad580ebf02ef4a4e0eeb4a4e574367580290439999435802c8`)
can show up several times per clock and can be absent on a recorded
loss. It is not a primary plate signal. The aggregate per-player
`Missions_TurretPlatesDestroyed` counters do not measure unique physical
plate losses across the team.

This cohort was observed on the three lane turret tiers, consistent with
the [season 2026 turret changes](https://www.leagueoflegends.com/en-us/news/game-updates/patch-26-1-notes/).
None of the four observed nexus turret destructions emitted these
states. The decoder does not assign a plate count to nexus or fountain
turrets. Gold beneficiaries, inhibitor locations and inhibitor respawns
remain open.


Static 22 turrets, 6 inhibitors, 2 nexuses from older asset anchors (source below). Riot Match V5 timeline: BUILDING_KILL, TURRET_PLATE_DESTROYED; use original timestamp ms, position.x/y -> X/Z, teamId = **building owner team**, not actor team, buildingType, towerType, laneType. Existing PerformanceParser now saves nullable map fields; ReviewEvent.Team remains actor team. Map with compatible team/kind/tier, distance <=200 and >=100 margin from next candidate. Preserve old caches; old cached detail v2 can lack map fields, so import matching raw timeline. No fake plate counts. Inhibitor 300s threshold means uncertain subsequent state, not measured respawn. No real API timeline for the research matches tested. Do not use API ward-event locations or player locations as ward positions.

Assets: current patch CommunityDragon map 2dlevelminimap_base_baron1.png under game/assets/maps/info/map11; Data Dragon old map was outdated and fallback must be labeled. Historical bounds X −120..14870, Z −120..14980; screen X right, screen Y inversely proportional to Z. Actual current map asset alignment and elemental variations not verified. Native portraits reuse ChampionPortraitAssets / DataDragonService; camp icon URLs need runtime check. Circular crop and colored team borders; no technical IDs in user-facing details. Avoid global replacements of version text in embedded base64 (corrupted PNG in V7); raw JSON in script tags must not use HTML entity escape (V3 initialization failed). These were HTML bugs, not decoder bugs.

### Champion damage attribution (16.23.841.8428)

The supported forms of channel 1 packet 530 carry an encoded target and
champion source. The raw sequence is `targetCode d1 51 sourceCode 25`
starting at offset 8 or 9, with three to five trailing bytes. The target
code must agree with the block's entity address. The native tables live
in `ReplayMapReader.Damage.cs`. Source bytes in roster order are
`71 00 3e b9 d6 e8 ce b1 cd 95`. For structures, the target team comes
from the initial visibility observation documented above. Only cases
where both teams are known and differ enter `DamageObservations`.

| Evidence | Replay A | Replay B |
|---|---:|---:|
| Attributed champion damage records against champions | 2,440 | 1,793 |
| Attributed champion damage records against structures | 823 | 913 |
| Same-frame credited killer present among recognized champion sources | 48/61 | 35/50 |
| Same-frame recognized champion source present but differs from credited killer | 0 | 1 |

The ninth native source label was corrected from `3b` to `cd` using
four later replay samples. See the [minion credit follow-up](replay-minion-wave-research.md#partial-minion-end-source-and-credit-candidates)
for the independent source checks and cache revision. The historical A/B
counts below have not been rerun because those original files are unavailable.

The source codes were checked against death frames, where the credited
killer comes from a separately decoded packet. The complete table is a two-sample result. Seven additional structure
addresses first appeared in B. The most useful check on target decoding
is that each family-specific target code agrees with the independent
block entity address. None of the matched source/target pairs were
same-team in either replay before applying the team check. A damage
observation describes a packet, and multiple observations can share a
clock. It does not replace kill attribution, indicate that the source
used a particular ability, or supply an amount. Minion, pet and other
unresolved sources are excluded.

### Gameplay packet-family coverage

The current [packet catalog](replay-packet-catalog.md) adds exact length
histograms, separate optional keyframe counts and structured field/dependency
notes. It also indexes the previously omitted packet-117 identity field.
The historical measurements below are unchanged; no new corpus percentage
or payload decoding is claimed by this bookkeeping update.

Counting distinct `(channel, packet ID)` pairs in gameplay chunks, the
two replays contain **238 families** and **2,249,101 blocks**. For **38 of
238 families (15.97%)**, the handoff documents at least one interpreted
field or a corroborating event signature. This includes partial layouts
such as packet 530. This percentage measures observed family coverage in
the two files. It does not measure decoded bytes, complete protocol
coverage, or the percentage of useful replay features available. Many
low-frequency and high-frequency families carry different amounts of
information. The 625,758 keyframe blocks are counted separately from
these gameplay blocks. Container parsing and gameplay interpretation
are separate measurements.

```sh
python tools/replay-research/packet_coverage.py /path/to/first.rofl /path/to/second.rofl
```


## 11. Validation matrix and next steps

Track the ordered decoding and analysis backlog in
[GitHub issue #50](https://github.com/KratosCube/RiotAutoLogin/issues/50).
The first health-prefix research slice is documented in
[replay-health-research.md](replay-health-research.md): direct opening-byte labels,
sparse candidate fields, death-context exceptions and explicit full-codec
ambiguity witnesses. It does not add runtime HP, resources or damage amounts.

| Evidence | A | B |
|---|---:|---:|
| Wards with X/Z | 105/105 | 100/100 |
| Ward kill candidates | 13/13 | 19/19 |
| Ward keyframe presence | 180/180 | 164/164 |
| Control candidates | 5 | 4 |
| Camp intervals | 30 | 28 |
| Camp presence | 96/96 | 91/91 |
| Direction vectors accepted | 889/889 | 992/992 |
| Full-group champion observations | 41130 | 37426 |
| Champion keyframe candidates | 286/290 | 247/250 |

V9 used frozen A coordinate/movement profile on B, no refitting. Some other rules (len28 kills, unknown types, attachment, full group grammar) were developed with B present; not independent holdout for those. Browser tests are historical prototype tests (Chromium set_content, no JS errors; ChatGPT preview and CDN availability not verified). Never describe them as WPF tests.

Priority for next AI:
1. Check developer CI and compare native reader against matrix on both local files; report missing/extra records and timing errors, not just visually plausible output. Add synthetic regression tests for byte-level transport, codecs, truncated paths, ambiguous offsets, exact two-clock joins, missing ends and version rejection. Test early opening and attachment in Windows; separate observed positions from visual reconstruction. Native implementation may differ from prototype; do not assume parity.
2. Generalize player mapping and other build profiles, with new independent holdout. Do not widen fingerprint acceptance without evidence.
3. Validate respawns, recalls and Teleport in a third file. Investigate Teleport interruptions and target positions, remaining death timer bytes, executions and alternative resurrection mechanics.
4. Solve 27 unresolved groups and remaining 1012 variants, camp timer 370, more objective types, additional Farsight and unknown-ward layouts, and structure ID/respawn decoding. Preserve missing data as null.
5. Improve API timeline cache enrichment/version migration and verify real asset paths/alignment for patch and terrain. Heatmaps/pathing/vision coverage only after reliable positions and separately validated visibility/terrain. No live game integration.

### References and historical checkpoint inventory

- ROFL-X pinned transport: https://github.com/Toastaspiring/ROFL-X/blob/88954be66da506f188fbd134944fdfd8334ad846/src/rofl/block.rs ; path grammar https://github.com/Toastaspiring/ROFL-X/blob/main/src/packet/handlers/waypoints.rs (main may change; compare to recorded grammar here).
- Earlier inspected repositories: shyunku-libraries/rofl-parser commit 73530424162672aa7daafe233f647cc655607880; Danmoreng/league-replay-analyzer 955974a68adc0d08b26cca7d4e9411d6219d786c; RoflLens 62a475a8f05e7dfa94df5990758be2156c892496 (different build, EXE profile, not interchangeable).
- Map anchors: https://github.com/Sir-Teo/web-lol/blob/e17bb830c3d6bb565cbec2260103a77c42801636/docs/reference/jungle-map-source.json and https://github.com/Sir-Teo/web-lol/blob/e17bb830c3d6bb565cbec2260103a77c42801636/docs/reference/rift-layout-source.json (16.18.8175716).
- Prototype checkpoints were replay-research-checkpoint (analyze.py, cross_evidence.py), replay-spatial-v2 (spatial.py, codec1012.json), replay-spatial-v5 (extract_camp_timeline.py), champion-research-v7 (extract_champions.py, check_paths.py), champion-research-v8 (probe.py, structures.json), replay-validation-v9 (validate_spatial.py), replay-validation-v10 (decode_groups.py, group summaries), replay-validation-v11 (yuumi_attachment.py, attachment-validation.json). These are historical local filenames, **not repo paths**. They are not required to run the native viewer. If original scripts/exports are needed for exact reproduction, ask for the private checkpoint archive rather than inventing missing files.
