# Packet 309: corroborated internal clock, unresolved state payload

This continues P0/P1/P2 research in [issue #50](https://github.com/KratosCube/RiotAutoLogin/issues/50)
and draft [PR #56](https://github.com/KratosCube/RiotAutoLogin/pull/56).
The exact profile remains build `16.23.841.8428`, fingerprint
`8bbfcd5af2bc92db`. No other build is enabled by this work.

## Decoded clock field

For **gameplay chunks, channel 2, packet 309**, the internal Float32
matches the independently stored transport **extra clock** bit for bit:

| Slice | Interpretation | Status |
| --- | --- | --- |
| Bytes `0:2` | Raw discriminator: byte 0 even, byte 1 in `18`–`1b` hex | Observed shape only; no count, flag or mask semantics assigned |
| Bytes `2:6` | Decode each byte as `(raw - 0x7e) & 255`, then LE Float32 | Corroborated extra-clock copy |
| Bytes `6:` | Unresolved payload | No unit-entry, stat-mask, HP or source interpretation |

Only six bytes are required to read this header. Observed full message
sizes below are not a complete body grammar. Unknown discriminators,
truncated headers and nonfinite clocks remain unparsed. A finite decoded
clock that differs from the transport bits is a conflict, not a value to
repair with a tolerance. Signed zero and one-ULP differences are preserved.

The direct raw/transport Float32 byte pairs in the first replay cover
**all 256 byte mappings** without forward or inverse contradictions.
Every mapping agrees with subtraction by `7e`. Thus this does not extend
a partial table by guessing unseen values. The same frozen arithmetic
matches the other three files. This is a staged cross-file check; the
four files have already been explored and are not an untouched holdout.
This codec is specific to the clock field, not the whole payload or HP.

| Sample | Gameplay packet-309 records | Exact clock matches | Unparsed/conflicting clocks | Observed full payload lengths |
| --- | ---: | ---: | ---: | --- |
| 1 | 22,979 | 22,979 | 0 / 0 | 20–10,137 |
| 2 | 17,961 | 17,961 | 0 / 0 | 20–10,128 |
| 3 | 15,045 | 15,045 | 0 / 0 | 20–10,132 |
| 4 | 15,293 | 15,293 | 0 / 0 | 20–10,126 |
| Total | 71,278 | 71,278 | 0 / 0 | — |

Each sample independently contains every clock-byte value. The internal
clock is **not the replay's primary playback time**. It must not replace
the MM:SS axis, movement timestamps or lifecycle times. Keyframe and
other-channel packet 309 are outside the validated scope.

## Native C# and verification

`ReplayMapReader.Packet309.cs` implements the same bounded clock decoder.
The existing exact-profile reader audits gameplay channel-2 packet 309
while it already has the payload in memory. The implementation uses a
four-byte stack buffer and aggregate counters, retaining no message list.
Unknown or conflicting headers increment diagnostics and leave normal
map observations unchanged. No gameplay events or user-facing warnings
are generated from this field.

The fresh-read diagnostic is exposed as `packet309Clocks` by the offline
native verifier. It is explicitly excluded from the persistent map cache
with `JsonIgnore`. A cache hit therefore has no fresh diagnostic rather
than a misleading zero-count audit. The cache's decoded map semantics and
revision are unchanged. The native regression checks both fresh reads
and actual cache reuse.

The portable self-contained verifier is retained by the existing
`replay-research` CI job. It can be run locally against private files
without installing the League client or uploading replay data. Compare
its four counter values with the table above and existing map aggregates
with the preceding verifier; only the additional diagnostic is expected.
Final CI and real native-run results are tracked in the PR and issue.

## Search for gameplay health updates

The optional probe uses only numerical fields covered by the existing
28-label [minion-health extractor](replay-minion-health-research.md).
It does not use unknown values or equal-word ratio hypotheses as absolute
HP anchors. Selected encoded words must have at least three distinct bytes.

For each covered state, the probe searches contemporaneous gameplay
payloads, excluding channel-1 packet 1012 itself, for:

- All unique byte permutations of its encoded four-byte word, up to 24.
- The corresponding plaintext Float32 in little- or big-endian order.

Strict matches require the same source gameplay chunk and both clocks.
A separately reported, weaker context allows exact extra-clock equality
across other chunk/playback contexts, including keyframes. This is a
byte-coincidence probe, not a unit association or an HP decoder. No
epsilon or nearest-frame join is used.

| Sample | Candidate state anchors | Unique extra-clock ticks | Strict-context records | Extra-clock-only records | Payload bytes searched | Coincident records |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 592 | 81 | 2,160 | 366 | 67,011 | 0 |
| 2 | 467 | 63 | 1,748 | 250 | 71,541 | 0 |
| 3 | 469 | 67 | 2,021 | 181 | 43,450 | 0 |
| 4 | 463 | 69 | 2,809 | 338 | 90,283 | 0 |
| Total | 1,991 | 280 | 8,738 | 1,135 | 272,285 | 0 |

These are 9,873 distinct gameplay records in the stated contexts. The
negative result rejects no general HP format: other codecs, representations,
conditional positions, bit packing or intervening state changes remain
possible. It does rule out simply copying one of these matched words into
a claimed gameplay health decoder. Even a positive coincidence would need
separate entity binding and field-semantic evidence.

The initial search led to packet 309 and the independently corroborated
clock above. Its remaining record boundaries, entity references and data
fields still require decoding. Do not assign HP, damage, movement or stat
semantics from the payload's frequent byte patterns or apparent record sizes.

## Reproduce

```sh
python tools/replay-research/packet309_clock_research.py /path/to/*.rofl
python tools/replay-research/packet309_clock_research.py /path/to/*.rofl --probe-health-words
python -m unittest discover -s tools/replay-research -p 'test_*.py'
dotnet run --project RiotAutoLogin.Tests/RiotAutoLogin.Tests.csproj -c Release -- --replay-check /path/to/match.rofl
# Or use the portable Linux CI artifact:
./RiotAutoLogin.Tests --replay-check /path/to/match.rofl
```

The clock audit streams records and emits aggregate counts, without
identities or payload dumps. The optional health probe buffers bounded
query patterns using the existing catalog budget. All 127 Python
regressions passed. The added Python/C# regressions cover literal clocks,
opaque tails, unknown/truncated/nonfinite headers, one-ULP and signed-zero
conflicts, channel/chunk scope, exact profile rejection, cache absence,
conditional-anchor exclusion and the distinction between byte coincidence
and an established HP field. Synthetic tests remain separate from the
real corpus observations.
