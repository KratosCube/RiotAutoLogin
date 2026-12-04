# Offline replay research

`byte_codec.py` provides a separate numeric decoding primitive for externally
supplied, known-plaintext byte substitutions. Tables are immutable, contradictory
or non-bijective labels are rejected, and unknown bytes return no value. It
supports explicit-endian finite Float32 values and bounded canonical VarUInt32
values. Each field needs its own validated codec and build provenance; successful
numeric decoding does not identify a gameplay field or prove world coordinates.
No attachment-derived tables are distributed with these tools.

`record_tail.py` builds on these codecs to read a caller-established partial
record tail: an opaque prefix, a raw team byte, an independently expected
VarUInt32 identity and an explicitly optional Float32 time. It checks identity
against the envelope, keeps omitted times distinct from zero and preserves the
uninterpreted prefix. Build validation, mode selection, identity masks and team
labels remain the caller's responsibility. The module deliberately contains no
patch-specific mode bits, numeric tables or semantic profile.

`selector_record.py` decodes caller-defined selector headers and following scalar
fields. A choice can carry an inline constant (consuming no body bytes), a
substituted UInt8 or a canonical VarUInt32. Scalar order is explicit and can
differ from selector bit order. Unknown choices or symbols return no result;
truncated, overlapping and trailing fields are rejected. Reserved header bits
remain opaque. This is a bounded parsing primitive, with synthetic fixtures only;
callers must independently establish the build and every field interpretation.

Standalone research tools, separate from the C#/WPF application. They read saved
ROFL2 files, never run the client, and make no network or Riot API requests.
Python 3.11+ is required. Only compressed chunks need `zstandard`.

```sh
python -m pip install -r tools/replay-research/requirements.txt
python -m unittest discover -s tools/replay-research -p 'test_*.py' -v
```

Keep replays, EXEs and generated reports outside the repository or inside the
ignored `tools/replay-research/private/` directory. Reports can contain match
metadata and entity identifiers; review them before sharing. No user replay,
client bytes, player identifiers or attachment-derived profile is bundled.

## Explicit transport layouts

Select the chunk header size and whether blocks carry an additional float clock.
These are research inputs, not an automatic claim of support for a patch. An
incorrect layout fails rather than falling back or skipping malformed blocks.
The two clocks are preserved separately; their gameplay meaning is not assumed.
Only game-data chunks are framed into packets; other chunks are decompressed and
validated for size but remain opaque.

```sh
python tools/replay-research/rofl_transport.py /path/to/match.rofl --chunk-header-bytes 18 --extra-block-clock
python tools/replay-research/ward_research.py /path/to/match.rofl --chunk-header-bytes 18 --extra-block-clock
```

The first command reports transport counts and packet families. The second
searches for a short champion-owner packet followed by an entity marker in the
same chunk and at the same recorded clocks, within a bounded packet window. It
compares each hypothesis with all ten end-game `WARD_PLACED` counters. Roster
identity/order is a hypothesis; zero counter error on one replay is not a
validated semantic decoder. A unique candidate roster is required.

To inspect an explicit candidate, pass the `ownerPacket`, `markerPacket` and
`markerByte` values returned by discovery as `--owner-packet`, `--marker-packet`
and `--marker-byte`. Numeric arguments accept decimal or `0x` notation. This
emits candidate placements and related packet offsets/lengths for further
investigation. `--research-removals` also compares conservative kill-sequence
hypotheses with the ten `WARD_KILLED` counters. All outputs remain research-only.
Kill-owner pairing uses the latest owner from the same chunk and both clocks;
its packet gap is reported rather than silently limited to the shorter placement
window. Repeated removal signals are exposed and are not counted twice.

There are **no decoded ward coordinates, subtypes, expirations or active-ward
maps**. Missing values stay null. Never estimate ward positions from player
positions or label a ward as alive merely because no removal was decoded.
Packet IDs from a different patch are not reused as semantic labels.

## Verification and next gate

Synthetic tests cover signed compact entity deltas, timestamp/channel handling,
both explicit chunk layouts, the extra clock, truncated fields, resource limits,
Zstandard size/trailing-data checks, owner changes, duplicate entities and
cross-time/chunk isolation. They do not prove gameplay semantics. Compressed
payload sizes and file boundaries are checked; the 256-byte signature area is
located but **not cryptographically verified**.

A map requires independently labelled placements with coordinates, verification
on additional replays, and a version-bound codec with source provenance. First
isolate related spawn/state packet families, test byte/field transformations
against independent anchors and held-out examples, then establish owner identity
and coordinate accuracy. Counter equality and correlations between two opaque
byte lanes cannot establish X/Y values. Removal/expiration is a separate gate.

References (grammar and research context; no patch profile is imported):

- [ROFL-X block grammar](https://github.com/Toastaspiring/ROFL-X/blob/88954be66da506f188fbd134944fdfd8334ad846/src/rofl/block.rs)
- [ROFL-X file-only exploration](https://github.com/Toastaspiring/ROFL-X/blob/88954be66da506f188fbd134944fdfd8334ad846/docs/EXPLORE.md)
- [Replay ward sequence research](https://github.com/Danmoreng/league-replay-analyzer/blob/955974a68adc0d08b26cca7d4e9411d6219d786c/docs/packet-ward-semantic-findings.md)
