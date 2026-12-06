# Champion-health snapshot research

Tracking: [ROFL decoding and macro-coach roadmap #50](https://github.com/KratosCube/RiotAutoLogin/issues/50).
This is the first P1 research slice, **not a runtime HP feature**.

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
