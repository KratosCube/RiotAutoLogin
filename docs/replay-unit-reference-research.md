# Packet 933: unit identity is not evidence of a living unit

This offline research supports only build `16.23.841.8428` and fingerprint
`8bbfcd5af2bc92db`. It continues [minion lifecycle research](replay-minion-wave-research.md)
in draft [PR #56](https://github.com/KratosCube/RiotAutoLogin/pull/56), tracked by
[issue #50](https://github.com/KratosCube/RiotAutoLogin/issues/50).
The native reader, cache and minimap do not yet consume this new field.

## Decoded field and boundaries

Channel 1 packet 933 has the following observed bounded layout:

| Slice | Interpretation | Evidence |
| --- | --- | --- |
| Byte 0 | Supported raw values `70`–`77` hex | Discriminator only; bit meanings unknown |
| Starting at byte 1 | Substituted canonical low-ID VarUInt32, two or three bytes | Decode independently, then compare with the transport envelope entity |
| Remaining 20 bytes | Opaque payload, retained as five four-byte groups for research | No numeric type, units or gameplay meaning assigned |

Total supported lengths are 23 and 24 bytes. The entire body must match
that shape. Every reference symbol must have a direct label. Reject
truncation, overlong/noncanonical references, unknown symbols, unsupported
widths and extra bytes. A decoded reference that conflicts with the
envelope is reported as a conflict, not replaced by the envelope ID.

The first replay directly labels 232 byte mappings. The other three add
23 mappings (22 in sample 2, none in sample 3 and one in sample 4). All
255 observed mappings are bijective, with no contradictory observations.
The unobserved symbol is left unknown; its presumed value is not filled
by completing a permutation. This codec is specific to this reference
field. Do not apply it to damage sources, HP or the opaque tail.

| Sample | Gameplay records | Keyframe records | Identity matches with 232 frozen labels | Unknown with frozen labels | Identity matches with 255 corpus labels |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 7,831 | 9,126 | 16,957 | 0 | 16,957 |
| 2 | 6,840 | 6,772 | 13,188 | 424 | 13,612 |
| 3 | 5,222 | 5,192 | 10,084 | 330 | 10,414 |
| 4 | 5,613 | 5,743 | 11,004 | 352 | 11,356 |
| Total | 25,506 | 26,833 | 51,233 | 1,106 | 52,339 |

The expanded table matches all 52,339 envelope identities with no unknown
symbols, unsupported shapes or envelope conflicts in this corpus. The
frozen-table check preserves unknowns instead of guessing. All four files
were explored while choosing the layout; this is not an untouched
independent holdout. The report's champion range, known lane-minion
dictionary and other-unit categories describe envelope contexts, not
newly decoded unit classes.

## Minion lifecycle cross-check

Each of the 10,750 standard packet-189 creations has exactly one matched
gameplay packet-933 notice, from the creation clock to approximately
0.237 seconds later. This does not establish a readiness, spawn or HP
event. The existing recorded creation remains the lifecycle start.

| Sample | Standard creations with matched gameplay notice | Keyframe 933 records with live 189 presence | Keyframe 933 records without live 189 presence | Those inside corroborated end/cleanup interval |
| --- | ---: | ---: | ---: | ---: |
| 1 | 3,644 | 2,187 | 239 | 239 |
| 2 | 2,694 | 1,538 | 162 | 162 |
| 3 | 2,179 | 1,230 | 139 | 139 |
| 4 | 2,233 | 1,231 | 151 | 151 |
| Total | 10,750 | 6,186 | 691 | 691 |

All 6,877 known-minion keyframe-933 identities also match a keyframe-117
object identity at the exact chunk and both clocks. All 691 records
without live packet-189 presence are at or after the identity-bound
packet-1197 activity end and before the ID-matched gameplay-117 cleanup.
The end/cleanup pair must satisfy the previously documented delay on
both clocks. Missing or conflicting lifecycle bounds remain unexplained.

This corroborates the distinction between an active minion and an object
still serialized during delayed cleanup. Packet 933, like keyframe 117,
must not reactivate a minion, create an extra wave or prove survival.
An absent notice also does not prove death. Exact extra-clock equality
and recorded chunk order resolve the known sub-millisecond playback
representation differences in three comparisons. The reported playback-time differences stay
unaltered, including small negative values at those ordered boundaries.

## Limits and next evidence needed

This decodes identity, not combat statistics. The five opaque groups are
not decoded HP, mana, movement speed or damage. The minion trailing
patterns alone provide no independent numerical labels. Numeric-looking
bytes or plausible champion behaviour are insufficient calibration.

It also does not extend the packet-530 source codec. The prior 23 complete
known-minion source references and 4,446 stricter player-source candidates
remain unchanged. Further source identification needs a separate field
or event binding an unknown source to an actual unit; proximity and
shared byte suffixes do not supply that binding. Additional raw payload
and own-ID layout searches did not establish that anchor, so no guessed
source mappings are added.

## Reproduce

```sh
python tools/replay-research/unit_reference_research.py /path/to/*.rofl
python tools/replay-research/unit_reference_research.py /path/to/*.rofl --discovery-labels
python tools/replay-research/unit_reference_research.py /path/to/match.rofl --details > /private/path/unit-identities.json
python -m unittest discover -s tools/replay-research -p 'test_*.py'
```

The default report is aggregate. Local details include anonymous unit
aliases, both clocks, original chunk context and explicit identity versus
numeric-field evidence. Neither raw payloads nor roster/account data are
exported. The catalog now lists packet 933 as a family with one decoded
field, not a fully decoded message. All 105 Python regressions passed. They cover bounded
reference decoding, unknowns, conflicts, opaque data, normal ROFL joins,
post-end serialization, clock ordering and exact-profile rejection. Real
corpus checks above remain separate from those tests.
