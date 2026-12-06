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
