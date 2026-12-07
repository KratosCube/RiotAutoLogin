# Champion-health snapshot research

Tracking: [ROFL decoding and macro-coach roadmap #50](https://github.com/KratosCube/RiotAutoLogin/issues/50).
This is the first P1 research slice, **not a runtime HP feature**.

The [minion-prefix follow-up](replay-minion-health-research.md) reuses the
28 direct opening labels on standard minions. It records independently
nullable candidate fields, with separate documentation of byte equality
and an optional shared-codec hypothesis. It supplies no new byte labels
or continuous gameplay HP decoder.

## Scope and result

The two existing local replay samples use build `16.23.841.8428` and fingerprint
`8bbfcd5af2bc92db`. In their keyframe chunks, channel 1 packet 1012 occurs once
per champion per snapshot, 290 times in A and 250 in B. All 540 champion records
start with `bf74`. Their variable-length remainder is not decoded by this tool.

The following prefix interpretation is supported by opening base-health labels:

| Slice | Interpretation | Status |
|---|---|---|
| `0:2` | `bf74` variant discriminator | Observed in all 540 champion snapshots |
| `2:6` | Candidate maximum HP, substituted LE Float32 | Exact base HP in all 20 opening records |
| `6:10` | Four substituted zero bytes (`f5 f5 f5 f5`) | Meaning unknown; do not call it a resource or shield |
| `10:14` | Candidate current HP, substituted LE Float32 | Same opening HP; separate death-context evidence below |

The label source is Riot's patch-specific public
[Data Dragon champion data](https://ddragon.leagueoflegends.com/cdn/16.23.1/data/en_US/champion.json).
The exact downloaded file used here has SHA-256
`917f9b1701a148997ef2e6ed67e4a54dd10a1da1e1baed30ba166da6fd86a01a`.
It supplies champion base HP only; it is not replay-time HP ground truth after
items, runes, levels, buffs or champion passives take effect.

Opening values produce 17 one-to-one encoded-byte labels with no conflicts.
`champion_health_research.py` uses **only those direct labels**, independently
for each four-byte field. Missing symbols return null. Neither a full guessed
translation table nor temporal interpolation is applied.

## Measured results

| Check | A | B |
|---|---:|---:|
| Champion keyframe prefixes inspected | 290 | 250 |
| Opening base-health matches | 10/10 | 10/10 |
| Maximum-HP candidates fully covered by direct byte labels | 17 | 15 |
| Current-HP candidates fully covered by direct byte labels | 43 | 25 |
| Current-field zero observations | 30 | 13 |
| Zero observations inside paired death contexts | 30/30 | 13/13 |
| Snapshots inside paired death contexts | 34 | 18 |
| Encoded current field not zero during those contexts | 4 | 5 |
| Middle four-byte field always encoded zero | 290/290 | 250/250 |

Both samples were used to discover the direct labels. The 20 opening matches
are consistency checks, **not independent holdout validation**. Counts of fully
decoded fields include the opening records and current-field zero records.

Death contexts join packets 67 and 1183 on champion, chunk and both clocks.
Fountain contexts join a recognized team-specific 1098 marker with packets
415 and 631 on the same full key. There are 61/50 death-packet pairs and 58/49
fountain triplets. The final unclosed death interval is censored at replay end;
ambiguous intervening return markers are not resolved by guessing. Unlike the
native decoder, this research tool does not independently corroborate a nearby
fountain position, so it deliberately calls these **contexts**, not runtime
death/respawn results. The counts also agree with the prior local context study.

The nine nonzero encoded current fields inside death contexts are an unresolved
boundary. Retained last state, update ordering or a different semantic meaning
still need to be distinguished. Do not infer alive/dead state from these fields,
replace them with zero, or claim exact health throughout a death interval.

## Why a plausible full codec is insufficient

The audit includes two explicit mathematical ambiguity witnesses. Each is a
256-byte permutation, agrees with all 17 direct labels, and gives physically
plausible `0 <= current <= maximum <= 20000` with `maximum >= 100` on all 540
snapshots. Nevertheless, they disagree on eight encoded-byte mappings and
produce different candidate values in 39 A snapshots and 30 B snapshots.

The witness functions are reproducible in `ambiguity_witnesses()`. They are
**not** runtime decoders or an exhaustive description of possible codecs.
They demonstrate that matching starting HP and broad numerical bounds does not
uniquely establish the missing translation entries. No extra labels from either
witness are promoted into `OPENING_BYTE_LABELS`.

## Reproduction

Install the existing `tools/replay-research/requirements.txt` dependencies.
Provide local, authorized replay files and the public patch-specific champion
JSON above; the tool performs no network or game-client access.

```sh
python tools/replay-research/champion_health_research.py \
  --champions /path/to/champion-16.23.1.json \
  /path/to/sample-a.rofl /path/to/sample-b.rofl

python -m unittest discover -s tools/replay-research -p 'test_*.py'
```

Output is aggregate and includes packet-family/length counts for champion-owned
messages as a starting point for selective state research. It omits filenames,
champion/player identities, network entity addresses, raw payloads and timelines.
No replay, client binary or match-specific report is committed. Profile or public
static-data version mismatches fail closed. The Python research suite passes
38 tests, including eight new checks for partial decoding, ambiguity, both-clock
joins, unknown bytes, duplicated openings and profile rejection.

## Next steps

1. Obtain independent, time-aligned health labels where the competing codecs
   differ. Verify byte labels rather than selecting whichever full table looks
   smoother. A third replay without health ground truth alone is insufficient.
2. Resolve positive encoded state during death contexts and distinguish recorded
   snapshot state from current gameplay truth and retained state.
3. Identify gameplay update families and their field masks/codecs. Sparse
   keyframe health cannot support second-by-second macro or combat advice.
4. Decode maximum/current resources and damage amounts separately; the zero
   middle word is not evidence that resources are decoded.
5. Promote only established fields into the native model/cache/verifier, with
   explicit provenance and unknown values; then validate the analysis layer.

## Follow-up — exact external anchors and gameplay occurrence search

`health_anchor_research.py` extends the audit with independently supplied exact
Float32 bit labels. It checks the replay SHA-256 and a unique keyframe location
(chunk sequence, block offset and field), then validates all byte constraints as
one transaction against the direct labels and their inverse. Contradictions abort
rather than partially accepting labels. Unknown values retain null coverage.
The anchor's asserted truth and independence still require researcher review.

The two explicit witnesses disagree exactly at encoded bytes
`0b 2b 4b 6b 8b ab cb eb`. Their respective outputs are
`54 53 56 55 50 57 52 51` and `53 52 55 54 57 56 51 50`.
This comparison is reproducible directly from `ambiguity_witnesses()` and does
not require private replay data. It identifies the unresolved input symbols.
The report groups disagreements by maximum/current field and byte position within
Float32. It also counts cases where the two trial values have different
mathematical ceilings. If a separate observation source's rounding rule is
verified, such cases can be useful targets. A rounded on-screen HP integer alone
cannot establish exact Float32 bytes, so it is rejected as an exact anchor.
Rejecting one witness does not establish a unique codec among all permutations.

A local anchor file has the following form. Values below illustrate the schema
and are synthetic, not real-match evidence. `valueBitsLE` is the four-byte exact
little-endian representation from the independent source. Block offset is relative
to the decompressed chunk and chunk sequence is zero-based.

```json
{
  "replaySha256": "sha256-of-the-local-replay",
  "observations": [{
    "chunk": 0,
    "blockOffset": 0,
    "field": "current",
    "valueBitsLE": "00409a44",
    "sourceKind": "independent-exact-float32",
    "evidence": "Description of independent measurement and synchronization"
  }]
}
```

```sh
python tools/replay-research/health_anchor_research.py \
  --champions /path/to/champion-16.23.1.json \
  --anchors /path/to/private-exact-health-anchors.json /path/to/sample.rofl
```

Without `--anchors`, the same command reports witness disagreements and existing
partial coverage without adding labels. With anchors it additionally searches
champion-owned gameplay channel-1 payloads for exact anchored four-byte words,
omitting words with fewer than three distinct bytes to reduce trivial matches.
It reports packet family, length, offset and occurrence counts. Coincidence is
only a candidate: conditional masks, event ordering, different field codecs and
semantics still require investigation. Absence of a match does not exclude an HP
update with a different encoding. Work is bounded by the existing transport limits,
64 external observations and the packet-catalog limit. Reports omit raw words,
anchor evidence text, filenames, entity IDs and player identities.

The six added tests are synthetic and verify anchor conflicts, source selection,
partial-label coverage and selective matching. They do not validate real HP.
No original replay files or private exports were available during this follow-up,
so the earlier 540-snapshot measurements have not been independently reproduced
and no new real-game label, gameplay HP layout, resource or damage codec is claimed.

### Interval observations

An independent measurement can constrain the HP value without identifying its
exact Float32 bits. The anchor reader also accepts `independent-hp-interval`
observations in the same digest-bound file. These filter the two witness tables
and check consistency with existing labels, while leaving the byte map intact.

```json
{
  "chunk": 0,
  "blockOffset": 0,
  "field": "current",
  "sourceKind": "independent-hp-interval",
  "lower": 831,
  "upper": 832,
  "lowerInclusive": false,
  "upperInclusive": true,
  "evidence": "Synthetic example; real use requires independent synchronized evidence"
}
```

In the synthetic test, the candidate current-field word decodes to 832 under
extensionA and 860 under extensionB. The interval `(831, 832]` eliminates B.
This explicitly demonstrates that an interval may resolve this pair of witnesses
without an exact Float32 reading. It does not show which witness is correct on a
real replay or establish uniqueness among other possible permutations.

A ceiling display of H would imply `(H-1, H]` only after independently verifying
its rounding and synchronization. A floor display implies `[H, H+1)`. A display's
integer, latency, rounding, regeneration between frames and snapshot timing all
need consideration before constructing the interval. Any timing error must be
reflected in the bound or left unresolved. Health during death contexts retains
its unresolved semantics.

The report schema is now version 2 and identifies exact and interval observation
counts. Both interval endpoints and their inclusivity must be explicit, finite and
nonempty. A contradictory known Float32 or disjoint bounds on repeated encoded
words abort the audit. Rejecting both witnesses remains a valid result when
neither matches an otherwise consistent independent observation. Exact anchors
alone extend the byte map and supply words for the existing gameplay search.
Six additional synthetic regressions bring the local suite to 50 passing tests.
No original replay or new real HP measurement was available for this extension.

## Four additional real replay samples

Four subsequently supplied local files all match build `16.23.841.8428` and
fingerprint `8bbfcd5af2bc92db`. Their champion-data input has the SHA-256 recorded
above. No files or private per-match exports are committed.

The corpus contains 1,330 champion snapshots with 40 opening observations.
Opening maximum/current candidates agree on all 40 champions once the newly
observed direct labels are included. Eleven additional bijective labels are
obtained without conflicts against the original 17:

```text
encoded: ed b9 53 f2 93 d9 54 72 18 74 94
decoded: 40 26 15 18 17 21 0d 1c 2b 0c 0f
```

The original label set remains the default for reproducing prior reports.
`CORPUS_BYTE_LABELS` is an explicit 28-label candidate field decoder, selected by
`--extended-opening-labels`. Unknown symbols still return null independently for
each field. The report now includes the direct labels reconstructed from each
sample's openings so the combined mapping can be checked locally.

| Aggregate observations | Original 17 labels | Expanded 28 labels |
|---|---:|---:|
| Covered maximum candidates | 35 | 60 |
| Covered current candidates | 185 | 205 |
| Current candidates equal to zero | 154 | 154 |
| Opening base-health matches | 27 | 40 |

Uncovered opening values in the old decoder were null, not known mismatches.
The 28-label results reuse all four samples in discovery. As a limited staged
check, freezing the 23 labels derived after the first three files fully covered
five of the fourth file's ten opening values; all five matched its independent
static base-health values. The remaining five were unknown. The final five
labels were then derived using that fourth sample. This is not a full holdout
validation of the final 28-label mapping or later gameplay HP semantics.

Both illustrative full permutations agree with all 28 labels. They still give
different values on 137 snapshots. ExtensionA passes the broad physical predicate
on 1,329 of 1,330; extensionB passes it on all 1,330. In the exceptional record,
A yields maximum 835.9749755859375 and current 848.3041381835938, while B yields
maximum 863.9749755859375 and current 844.3041381835938. This rejects A *if* both
fields are synchronized current and maximum HP under the stated predicate.
Retained state and field semantics still need independent validation, and this
comparison does not establish a unique full codec. Neither table is promoted.

There are 195 snapshots inside the paired death contexts. Of those, 154 contain
an encoded zero current field and 41 contain a nonzero encoded word. These are
context comparisons with the same limitations documented above. Nonzero words
are preserved without inventing life state or replacing them with zero.

### Gameplay word search

```sh
python tools/replay-research/champion_health_research.py \
  --champions /path/to/champion-16.23.1.json \
  --extended-opening-labels --scan-snapshot-words \
  /path/to/sample-1.rofl /path/to/sample-2.rofl \
  /path/to/sample-3.rofl /path/to/sample-4.rofl
```

The optional scan selects snapshot maximum/current four-byte words containing at
least three distinct bytes and checks all byte offsets of champion-owned channel-1
gameplay payloads. Per-sample query counts are 422, 338, 326 and 330. Across
611,429 champion gameplay records and 11,013,996 payload bytes, no exact occurrences
were found. This is a negative result for these exact words and this scope.
Different codecs, conditional encodings, intervening values and other entity
ownership remain possible. Keyframe bytes must not be used as an established
gameplay HP decoder. The scan is bounded by the existing replay/block/catalog
limits and reports only aggregate counts and packet-layout occurrences.

The research suite now has 53 passing tests, including preservation of the old
label set, partial extended decoding, continued witness ambiguity and word-search
chunk/channel/entity/offset selection. These synthetic regressions protect the
implementation; the real measurements above come from the supplied local corpus.

## Gameplay object-state and death-context follow-up

The four-file audit was extended beyond champion-owned channel-1 messages.
The earlier negative word search applies to that original scope. With
`--word-search-scope all`, all gameplay channels and entity owners are included.
Ownership is reported as champion/other using the pinned entity range; other
entities are not assigned a semantic type from a byte match.

Across 5,859,157 gameplay records / 97,755,176 payload bytes, the expanded scan
finds 1,318 exact occurrences of the same eligible snapshot words:

| Location | Occurrences |
|---|---:|
| Channel 1 packet 1012, non-champion owner, bf74 prefix | 1,316 |
| Channel 2 packet 309, non-champion owner, no asserted health prefix | 2 |
| Champion-owned gameplay health-word matches | 0 |

The 1012 occurrences are at the candidate maximum/current offsets 2 and 10,
including 63/65-byte and longer variants. This supports investigating a shared
state prefix across object classes. The two packet-309 occurrences are just byte
coincidences with no HP interpretation. No champion gameplay HP update format has
been established by this search.

### Placement-linked ward state

`--audit-ward-health` joins owner packet 1143, placement marker 338, creation 187
and state 1012. Creation/state must agree on entity, chunk and both clocks.
Owner association uses the existing 32-block window, and per-owner placement
counts are compared with metadata. Duplicate contradictory observations leave a
join unresolved. The report retains the original partial field decoding.

All 496 placement candidates in these files have a supported prefix/state join,
and per-owner counts match metadata in every file. Their decoded prefix fields
are grouped with the independent name discriminator as follows:

| Name discriminator | Maximum candidate | Current candidate | Placements |
|---|---:|---:|---:|
| Trinket | 3 | 3 | 302 |
| Support | 3 | 3 | 148 |
| Control | 4 | 4 | 22 |
| Farsight literal | unknown | unknown | 7 |
| Unknown name | 4 | 4 | 10 |
| Unknown name | unknown | unknown | 7 |

Farsight literal recognition uses the already documented name bytes from the
native reader. Its alternate forms still need inventory corroboration and remain
unknown here. Metadata contains 32 control placements, compared with 22 recognised
by the original control discriminator. The ten unknown 4/4 states are not
reclassified by their numerical values. These results corroborate the candidate
field interpretation across object classes. They do not establish later ward HP,
damage amounts or the unknown Float32 byte labels in Farsight state.

### Nonzero states inside death contexts

Every one of the 41 nonzero encoded current fields differs from the preceding
supported keyframe observation for that player. Each context ends at a joined
fountain marker; none of these 41 belongs to a final censored interval. Snapshot
ages after the paired death range from 0.43395214845168084 to 59.92152539062499
seconds. Therefore simple repetition of the preceding minute snapshot does not
explain these observations. Retention of a later gameplay value, update ordering
and the semantics of these contexts remain unresolved. No alive/dead inference,
zero replacement or respawn timer is derived from this comparison.

### Reproduction

```sh
python tools/replay-research/champion_health_research.py \
  --champions /path/to/champion-16.23.1.json \
  --extended-opening-labels --scan-snapshot-words --word-search-scope all \
  --audit-ward-health /path/to/sample-1.rofl /path/to/sample-2.rofl \
  /path/to/sample-3.rofl /path/to/sample-4.rofl
```

The added output consists of aggregate word-search scope/owner/variant data,
placement-linked prefix candidates and death-context comparison counts. Replay
files, entity addresses, identities and raw payload dumps remain local. The
56-test synthetic suite covers global scope, prefix versus coincidental matches,
ward joins with mismatching clocks, and equal/different preceding snapshots.
The real counts above come from the supplied four files, which remain discovery
inputs rather than a new independent holdout for these observations.

## Ward packet-530 calibration limits and grouped-update candidates

The four replay files contain 268,902 channel-1 packet-530 records. Their source,
target and numeric semantics require separate validation. The ward placement audit
now counts packet-530 notifications on independently named trinket, support and
control ward entities after placement. Each entity must have a unique observed
placement lifetime; ambiguous reused entities are excluded. Ending associations
use packet 1197 at the exact chunk and both clocks.

For the 472 wards recognised by the original three name discriminators:

| Notifications per ward entity after placement | Ward count |
|---|---:|
| 0 | 18 |
| 1 | 361 |
| 2 | 9 |
| 3 | 69 |
| 4 | 13 |
| 7 | 2 |

These are message counts, not attack counts. The 652 notifications divide into
456 at an observed ending clock and 196 without that exact ending-clock match.
None is at the exact placement clock. In 371 messages, bytes 4:8 equal the same
word, `8e0b959d`; every one is at an observed ending clock. This is a fixed protocol
word in those variants, not a decoded damage value or uniform field boundary for
all packet lengths. Removal, expiry, repeated messages, attacks and other causes
remain unresolved. In particular, assigning damage=1 to every notification on a
3/4-health ward would invent a calibration label. No damage codec is derived from
these counts. The output preserves clocks and context without labelling causes.

Reproduce the notification counters with the existing `--audit-ward-health` flag.
This optional diagnostic bounds its buffered notification count by the existing
profile-catalog budget. Output contains aggregate counts and a count histogram,
with no entity addresses or event timeline. Tests cover ending-clock mismatch,
unrelated entities and the repeated-word classification.

### Grouped update candidates

The coverage utility has an optional catalog with record count, payload byte
count, length range and envelope-owner classes for each channel/packet pair:

```sh
python tools/replay-research/packet_coverage.py --catalog \
  /path/to/sample-1.rofl /path/to/sample-2.rofl \
  /path/to/sample-3.rofl /path/to/sample-4.rofl
```

The corpus has 252 gameplay families and 5,859,157 gameplay blocks. The inherited
38-family documentation list describes at least one interpreted field or cue per
family. Its 15.08% coverage is not a measure of decoded bytes or complete fields.
The following families warrant layout investigation:

| Channel / packet | Records | Payload bytes | Length range | Envelope owners |
|---|---:|---:|---:|---|
| 1 / 817 | 232,978 | 17,359,116 | 8–8,700 | 232,932 zero; 46 champion-range |
| 2 / 309 | 71,278 | 15,384,197 | 20–10,137 | All zero |
| 1 / 938 | 53,493 | 9,474,551 | 49–2,403 | All zero |

An envelope owner of zero does not identify which units or fields a payload
contains. These counts establish layout candidates rather than a character-stat
or HP interpretation. Prefix/mask, entry boundary and internal entity mapping
must be established before assigning numeric fields. The catalog pools record
counts across files, so repeated addresses never become a misleading unique-unit
count. It excludes keyframes and exports no owner addresses.

The 58-test research suite covers the new context classification, catalog owner
classes and keyframe exclusion. The ward and catalog aggregates above were
reproduced from all four local inputs. They remain discovery observations.

Among the 371 notifications with the repeated bytes-4:8 word, the final four
bytes separate the three independently named ward classes across all four files:

| Ward class | Trailing word | Notifications |
|---|---|---:|
| Trinket | `8b04df36` | 255 |
| Support | `33e373b8` | 111 |
| Control | `5ae5c636` | 5 |

These are repeated protocol patterns, not player/entity identifiers or whole
payload exports. The audit reports their counts as
`fixedWordNotificationTailGroups`. They are not assigned an amount, flags, effect
hash or other semantic field name. The distinction between trinket and support
messages despite equal candidate initial HP of 3 cautions against treating the
trailing word as an unqualified raw HP/damage float. It does not by itself prove
a competing interpretation or apply to other packet variants.

### Falsifying a fixed-position opening-float hypothesis

`opening_float_layout_research.py` tests a necessary condition for reading a
candidate opening HP field at fixed byte positions under byte substitution. It
uses known static base HP as a hypothesis label for timestamp-zero gameplay
messages, groups by packet and payload length, and requires a unique observation
per player/file/group. Existing full-profile/static-data validation runs first.
Each Float32 byte is tested against every raw byte position using both forward
and inverse constraints. Positions can be noncontiguous, so this test also covers
fixed byte reordering. Surviving per-byte choices do not establish a joint table,
a layout or HP semantics. Empty choices reject the stated fixed-position model.

For packet 817 in these four inputs, 24 opening records have length 62 and 16
have length 42. Neither group has any raw position consistent with Float32 byte 1
or 2 of static base HP. The 42-byte group also has no choice for byte 3. Thus no
fixed-position substitution field for the assumed value passes these constraints
in either length group. This does not exclude conditional positions, another
representation, a gameplay HP value different from static base HP, or HP in
other records. The result is a structural rejection under explicit assumptions.

```sh
python tools/replay-research/opening_float_layout_research.py \
  --champions /path/to/champion-16.23.1.json --packets 817 -- \
  /path/to/sample-1.rofl /path/to/sample-2.rofl \
  /path/to/sample-3.rofl /path/to/sample-4.rofl
```

The report pools observations across files and exposes candidate offsets and
counts, with no raw payloads, entity addresses, champion/player identities or
filenames. Three synthetic tests cover ambiguity of position choices, contradictory
byte mappings and normal-entry-point selection. The suite now has 61 tests.
This probe supplies no new HP byte labels or a complete HP/damage decoder.
