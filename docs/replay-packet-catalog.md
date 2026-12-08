# Packet-family catalog and next decoding checkpoint

This continues P0 in [issue #50](https://github.com/KratosCube/RiotAutoLogin/issues/50)
on `codex/rofl-minion-waves-research`. It indexes existing findings and
prepares reproducible comparisons for further P1/P2 research. It establishes
no new payload field, HP label, damage source or supported build.

The exact profile remains build `16.23.841.8428`, fingerprint
`8bbfcd5af2bc92db`. Both are checked before any packet catalog is emitted.

```sh
python tools/replay-research/packet_coverage.py /path/to/*.rofl --catalog --keyframes > /private/path/packet-catalog.json
python -m unittest discover -s tools/replay-research -p 'test_*.py'
```

## Report contract

`packet_coverage.py` retains its existing gameplay aggregate keys and
`catalog` list. The optional `--keyframes` adds `keyframeCatalog` and
`keyframeBlocks`; keyframe families never enter the gameplay denominator.
That option can also run without `--catalog`. Chunk kinds other than 1/2
remain opaque. Every chunk is decompressed and size-checked, including
skipped keyframes and opaque control data. Keyframe block framing is
checked only when requested. A malformed requested block aborts the report.

Each catalog groups by channel and packet ID within its chunk kind:

| Field | Meaning and limit |
| --- | --- |
| `records`, `payloadBytes` | Observed framing counts, aggregated across the supplied files |
| `minimumLength`, `maximumLength`, `lengthHistogram` | Exact payload byte lengths; equal lengths do not prove equal conditional layouts |
| `ownerClasses` | Envelope-address buckets `zero`, `championRange`, `other`; no unit-type inference from `other` |
| `documentation.knownFields` | Previously documented subset, with candidate qualifications retained |
| `documentation.unresolvedFields` | Known gaps; an unindexed family has no claimed decoded fields |
| `documentation.dependencies` | Independent identities, joins, contexts or numerical anchors needed for interpretation |
| `documentation.scope` | Context of the documented interpretation, independent of where this family was counted |
| `documentation.references` | Repository-relative documentation paths |
| `documentation.observedRecordsValidated` | Always false: this tool does not run semantic payload validators |

`completePayloadDecoded` is also false for every entry. The catalog cannot
establish supported-layout counts or decoder recall. For example, an
unsupported three-byte packet 933 still counts as a documented family;
its identity has not been validated. A gameplay packet 944 does not gain
opening-keyframe coordinate semantics from the attached documentation.
Use the respective extractor/verifier for field-level validation.

The index contains 43 families with at least one documented field or
corroborating cue. This corrects the earlier omission of channel-1 packet
117, whose identity and context-dependent lifecycle role were already
documented. A higher documented-family percentage caused by that correction
is bookkeeping, not a new decoding result. Historical corpus percentages
in the handoff have not been recalculated.

Family/length/envelope-class cardinality shares the existing profile budget
across the entire report. Requested gameplay/keyframe blocks share the
per-file block budget. Raw payloads, entity addresses, timestamps, roster
names, metadata and source filenames are not exported. The report retains
only aggregate counts and static documentation. It has no native model or
cache changes and does not add a minimap feature.

## Validation and pending real-data work

All 136 Python regressions passed locally. The nine added tests exercise
actual synthetic ROFL framing, separate keyframe/channel counts, exact
lengths, unsupported layouts without semantic promotion, unknown families,
multi-file budgets, requested-block truncation, opaque compressed-chunk
validation, privacy and exact-profile rejection.

The four private research replays from the previous checkpoint are absent
from this workspace. No new corpus audit, native execution or independent
holdout validation was performed for this change. Local .NET is unavailable;
the existing CI remains responsible for native/application checks.

Once the private files are supplied:

1. Reproduce the [packet-309 clock audit](replay-packet309-research.md) and
   existing minion identity, lifecycle, sparse-health and source audits.
2. Produce a separate catalog for each replay with the command above.
   Compare channel, chunk kind and length distributions before choosing
   conditional payload branches; do not combine gameplay and serialization.
3. Investigate packet 309 body boundaries and independent unit references.
   Its decoded clock is only a context anchor, not an HP or identity label.
4. Require independent numerical anchors before extending health codecs.
   Keep unknown fields null and verify a frozen rule on a previously
   unexamined replay before claiming generalization.

This is the next runnable checkpoint, not a claim that the P0, P1 or P2
roadmap sections are complete.
