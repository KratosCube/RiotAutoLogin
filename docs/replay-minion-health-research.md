# Sparse minion health-prefix research

This continues P1/P2 research in [issue #50](https://github.com/KratosCube/RiotAutoLogin/issues/50)
and draft [PR #56](https://github.com/KratosCube/RiotAutoLogin/pull/56).
Only build `16.23.841.8428` and fingerprint `8bbfcd5af2bc92db` are supported.
It supplies partial, timestamped candidate fields for standard lane minions,
not a continuous HP decoder or a native minimap feature.

The [packet-309 follow-up](replay-packet309-research.md) documents a
corroborated internal clock and the subsequent scoped gameplay-word
search. It does not expand these HP labels or the sparse health coverage.

## Field interpretation and provenance

Channel-1 packet 1012 on the 10,750 standard minions has the same `bf74`
prefix used in [champion-health research](replay-health-research.md):

| Slice | Interpretation | Evidence |
| --- | --- | --- |
| `0:2` | `bf74` discriminator | Recorded on every accepted observation in this corpus |
| `2:6` | Candidate maximum HP | Partial substituted little-endian Float32 |
| `6:10` | Reserved word | Encoded-zero pattern observed; gameplay meaning unknown |
| `10:14` | Candidate current HP | Partial substituted little-endian Float32 |

The decoder reuses the 28 direct opening-byte labels from champion data.
It derives **no new byte mappings from minions**, wave timing, assumed
stat growth, plausible values or either full permutation witness. A
separate original-17-label mode remains available. The field reuse and
HP semantics on minions remain candidate-level; minion base-health ground
truth from an independent patch-specific source has not been supplied.
Do not describe this as independent validation of exact minion HP.

Each field is independently nullable. A covered maximum does not fill an
unknown current value. Ratios and deficits require both values to be
covered, a positive maximum and current no greater than maximum. Preserve
contradictory values and report the conflict rather than clamping them.
The deficit is a current shortfall, **not damage dealt or taken**.

## Corpus observations with the 28 direct labels

The extractor joins the first state to the existing creation/first-position
clock. Later state observations retain their original entity, chunk and
both clocks. A keyframe is classified as live presence only with a matched
packet-189 observation; this does not depend on HP or a parsed spatial tail.

| Sample | Initial observations | Both initial fields covered | Live keyframes | Maximum covered | Current covered | Both keyframe fields covered | Covered keyframes with current below maximum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 3,644 | 378 | 2,187 | 212 | 142 | 140 | 0 |
| 2 | 2,694 | 318 | 1,538 | 149 | 102 | 102 | 0 |
| 3 | 2,179 | 318 | 1,230 | 149 | 101 | 99 | 3 |
| 4 | 2,233 | 318 | 1,231 | 145 | 90 | 90 | 0 |
| Total | 10,750 | 1,332 | 6,186 | 655 | 435 | 431 | 3 |

There are 16,936 observations in total, with no unsupported prefixes,
duplicates, conflicting supported prefixes or covered current/maximum
order conflicts in this corpus. All 10,750 initial maximum/current encoded
words are identical. In all 6,186 live keyframes, the encoded maximum
matches that unit's recorded initial maximum. This observation is not a
rule that future maximums must remain fixed; changed fields are retained.
All 16,936 reserved words match the encoded-zero pattern.

The three fully covered lower-current pairs are maximum/current
`605/550`, `640/620` and `675/590`. Their deficits are 55, 20 and 85 under
the candidate interpretation. They do not measure an individual hit or
the accumulated damage since creation. Four other keyframes have a covered
current with an unknown maximum and therefore no ratio. These are sparse
observations; neither health nor damage is interpolated between them.

## Byte equality and the optional shared-codec hypothesis

The two encoded words match in 4,815 of 6,186 live keyframes. This byte
equality is recorded evidence. It does not by itself prove a full HP bar:
unknown symbols in two fields could have different mappings even if their
known opening labels agree. The default extractor keeps the ratio unknown
unless both numerical fields are covered.

An explicit research option, `--shared-codec-hypothesis`, tests the extra
assumption that unknown byte mappings are also shared across both fields.
Only equal words representing a provably positive finite maximum qualify.
A known positive finite Float32 value suffices. Otherwise a known LE high
byte in `01`–`7e` bounds the sign and exponent regardless of the unknown
mantissa bits. Zero, negative, potentially nonfinite or unbounded words do
not qualify. No absolute HP value or new byte label is supplied.

With that option, the number of initial fraction candidates rises from
1,332 to 10,135 and keyframe fraction candidates from 431 to 4,531. This
includes 8,803 and 4,100 **conditional candidates**, respectively. Their
`relativeHpEvidence` is `candidate` and
`sharedUnknownByteMappingsAssumed` is true. Both absolute fields remain
null. Ratios calculated from covered fields instead have reconstructed
arithmetic evidence while retaining candidate HP semantics. The optional
mode is not validation of a shared full codec or runtime HP input.

## Lifecycle, uncertainty and resource limits

- Identity comes from the existing standard-creation stream. Packet-187
  alternate objects remain outside this minion class until separately identified.
- Original timestamps and lifecycle context are preserved. A nonzero field
  after an activity end is not zeroed, treated as a respawn or used to
  reactivate the minion. An absent observation does not establish death.
- Identical duplicate prefixes coalesce into one sample with a record count.
  Conflicting supported prefixes at the same identity/chunk/both clocks
  leave that sample's fields unknown. Neither first nor last wins.
- Only fourteen prefix bytes are buffered per state group. Distinct groups
  use the existing profile-catalog budget. The remainder is not buffered or
  interpreted as health, mana or shields.
- Default output is aggregate. Local details use anonymous minion aliases,
  candidate class, original clocks, independently nullable fields and explicit
  evidence. No identities, full packets or raw replay inputs are exported.

This does not extend source attribution or resolve the full health codec.
Further progress needs independent numerical minion anchors, field-codec
validation and a verified gameplay update layout. A steady-looking health
growth sequence is insufficient ground truth for labelling unseen bytes.

## Reproduce

```sh
python tools/replay-research/minion_health_research.py /path/to/*.rofl
python tools/replay-research/minion_health_research.py /path/to/*.rofl --original-labels
python tools/replay-research/minion_health_research.py /path/to/*.rofl --shared-codec-hypothesis
python tools/replay-research/minion_health_research.py /path/to/match.rofl --details > /private/path/minion-health.json
python -m unittest discover -s tools/replay-research -p 'test_*.py'
```

All 117 Python regressions passed. New tests cover independent unknowns,
conditional ratios, nonfinite/zero guards, conflicts without repair,
changed maxima, post-end nonzero observations, duplicate/ambiguous frames,
budget limits, the normal ROFL pipeline and exact-profile rejection. These
are synthetic regressions; the real measurements above come from the four
local discovery files and are not an untouched holdout.
