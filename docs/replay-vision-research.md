# Replay-based ward maps: feasibility checkpoint

> **Historical checkpoint (superseded):** This document describes the earlier feasibility stage. See [the full decoding handoff](replay-decoding-handoff.md) and [native map integration](native-replay-map.md) for the later V11 research and native implementation. Statements below about missing coordinate/lifetime decoding apply to the historical stage only.

Status: investigated on 2026-12-04; no replay importer or active-ward map is shipped.

## Available sources

- Match-V5 ward events preserve time, actor and type, without reliable coordinates, unique ward identities or complete removal times. The [Riot ward-position request](https://github.com/RiotGames/developer-relations/issues/160) remains open with a match-v5 label. Player snapshot positions must not be used as ward coordinates.
- Riot's documented [Replay API](https://developer.riotgames.com/docs/lol#replay-api) controls playback, camera, rendering and recording. It is not a documented historical list of ward objects.
- [RoflLens](https://github.com/ss26367098/rofllens) has an offline object/ward-spawn decoder with coordinates and owner/entity identifiers. Its current semantic profile targets exactly **16.14.794.5912**, including protocol and client executable SHA-256 checks. A different patch is not supported merely because its replay container can be read. Semantic decoding needs the user's exact matching League of Legends.exe and optional Python/emulation dependencies.

Source inspection pinned to RoflLens commit `62a475a8f05e7dfa94df5990758be2156c892496`:

- [Capabilities](https://github.com/ss26367098/rofllens/blob/62a475a8f05e7dfa94df5990758be2156c892496/src/rofllens/capabilities.py)
- [Semantic profile contract](https://github.com/ss26367098/rofllens/blob/62a475a8f05e7dfa94df5990758be2156c892496/docs/semantic-decoders.md)
- [Vision lifecycle implementation](https://github.com/ss26367098/rofllens/blob/62a475a8f05e7dfa94df5990758be2156c892496/src/rofllens/vision.py)
- [Upstream vision tests](https://github.com/ss26367098/rofllens/blob/62a475a8f05e7dfa94df5990758be2156c892496/tests/test_rofllens.py)

## What was actually verified

Inspected the CLI, capability registry, lifecycle tracker and tests. Ran the three isolated upstream VisionLifecycleTests against the original pinned models/errors/vision modules: all passed, with no external packages, replay download, client launch, client modification or Riot API calls. These tests cover destroy-marker pairing, unmatched duplicate markers and an unresolved removal at replay end. They do **not** validate binary replay decoding, coordinates against a replay, or another patch.

The tracker records removal association as `coordinate_latest_active` with `directIdMatch: false`. Multiple wards at one position can be ambiguous. A ward emitted as active at the end is one with no matched removal in that tracker's input, not independent proof it survived. Missing expiration/removal must remain unknown. The other inspected project, [league-replay-analyzer](https://github.com/Danmoreng/league-replay-analyzer), explicitly does not currently have a validated runtime coordinate decoder; its minimap fixtures cannot serve as imported game evidence.

## Next validation gate

1. Read one user-provided .rofl file's metadata and full client build first. A matching executable can be inspected as an inert file to research a new profile; a matching version alone is not a supported semantic profile. Do not launch the client.
2. For an exactly supported build, run the pinned decoder offline with the matching client binary. Verify the replay belongs to the reviewed match and map owner object IDs to the correct participants.
3. Compare placements and removal/expiration behavior against that replay. Keep direct observations, heuristic pairings and missing ends separate. Reject malformed files, non-finite/out-of-bounds coordinates and patch/hash mismatches.
4. A first map can show **observed placements up to the slider time**, with event timestamps/types and source provenance. An **active wards at time T** mode requires validated lifetimes and must visibly represent unknown removal times. Coverage areas require separate terrain/visibility evidence and are not implied by coordinates alone.

A future importer should be explicit, bounded and cancellable, run outside the UI thread, retain source/build/schema provenance, and store replay-derived data separately from API histories. Unsupported builds must report unsupported; they must never produce a fixture or estimated-position fallback. No Python runtime, emulator, third-party decoder or client executable was bundled into this developer preview.

## Standalone research tools

The [offline research tools](../tools/replay-research/README.md) provide a bounded ROFL2 transport reader and counter-tested ward-sequence discovery. Chunk header size and the optional additional block clock are explicit inputs. Placement/removal candidates retain provenance and remain research-only even when all participant counters agree. Coordinates, subtype, expiration and active-at-time are not decoded. Synthetic tests exercise malformed input, resource limits, compact framing and attribution boundaries. These tools run separately from the WPF application and do not require a game client or Riot API key. Real replay inputs, generated reports and client binaries are not included.
