"""Decode only the corroborated internal clock in pinned channel-2 packet 309."""
from __future__ import annotations

import argparse
from collections import Counter
import itertools
import json
import math
from pathlib import Path
import struct

from packet_coverage import BUILD, FINGERPRINT
from rofl_transport import Replay, ReplayError


def packet_clock(payload):
    # These are observed raw discriminator bits, not an interpreted count/mask.
    if len(payload) < 6 or payload[0] & 1 or not 0x18 <= payload[1] <= 0x1b:
        return None
    raw = bytes((value - 0x7e) & 255 for value in payload[2:6])
    value, = struct.unpack("<f", raw)
    return value if math.isfinite(value) else None


def audit_records(records):
    counts = Counter()
    labels = set()
    minimum = maximum = None
    for kind, channel, packet, extra, payload in records:
        if (kind, channel, packet) != (1, 2, 309):
            continue
        counts["observed"] += 1
        minimum = min(minimum, len(payload)) if minimum is not None else len(payload)
        maximum = max(maximum, len(payload)) if maximum is not None else len(payload)
        clock = packet_clock(payload)
        if clock is None:
            counts["unparsed"] += 1
        elif struct.pack("<f", clock) != struct.pack("<f", extra):
            # Keep zero signs and one-ULP disagreements; do not use a tolerance.
            counts["clockConflicts"] += 1
        else:
            counts["matched"] += 1
            labels.update(payload[2:6])
    return {
        "schema": "riotautologin-packet309-clock/v1", "researchOnly": True,
        "build": BUILD, "fingerprint": FINGERPRINT.hex(),
        "counts": {key: counts[key] for key in ("observed", "matched", "unparsed", "clockConflicts")},
        "matchedClockByteValues": len(labels),
        "observedPayloadLengthRange": [minimum, maximum] if minimum is not None else None,
        "clockEvidence": "corroborated", "clockKind": "transportExtraClock",
        "bodyDecoded": False, "healthDecoded": False,
    }


def health_frame_patterns(report, limit=200000):
    from champion_health_research import CORPUS_BYTE_LABELS
    inverse = {plain: raw for raw, plain in CORPUS_BYTE_LABELS.items()}
    frames, anchors, slots = {}, 0, 0
    for event in report["events"]:
        if event["context"] not in ("initialState", "liveKeyframe") or event["fields"] is None:
            continue
        encoded, plain = set(), set()
        for field in ("maximumHpCandidate", "currentHpCandidate"):
            value = event["fields"][field]
            if value is None:
                continue
            word = struct.pack("<f", value)
            if any(byte not in inverse for byte in word):
                continue
            raw = bytes(inverse[byte] for byte in word)
            if len(set(raw)) < 3:
                continue
            encoded.update(bytes(raw[index] for index in order) for order in itertools.permutations(range(4)))
            plain.update((word, word[::-1]))
        if not encoded:
            continue
        anchors += 1
        key = (1 if event["context"] == "initialState" else 2,
               event["chunk"], event["time"], event["extraClock"])
        previous = frames.setdefault(key, (set(), set()))
        slots += len(encoded - previous[0]) + len(plain - previous[1])
        if slots > limit:
            raise ReplayError("Health-word probe pattern budget exceeded")
        previous[0].update(encoded)
        previous[1].update(plain)
    return frames, anchors


def probe_records(records, frames, anchors):
    by_clock = {}
    for (kind, chunk, time, extra), patterns in frames.items():
        by_clock.setdefault(extra, []).append((kind, chunk, time, patterns))
    counts = Counter()
    contexts = {name: Counter() for name in ("sameChunkBothClocks", "sameExtraClockOnly")}
    matches = Counter()
    for kind, chunk, time, extra, channel, packet, payload in records:
        if kind != 1 or (channel, packet) == (1, 1012) or extra not in by_clock:
            continue
        counts["recordsSearched"] += 1
        counts["payloadBytesSearched"] += len(payload)
        data = bytes(payload)
        selected = {name: (set(), set()) for name in contexts}
        for source_kind, source_chunk, source_time, patterns in by_clock[extra]:
            name = ("sameChunkBothClocks" if source_kind == 1 and source_chunk == chunk and source_time == time
                    else "sameExtraClockOnly")
            selected[name][0].update(patterns[0])
            selected[name][1].update(patterns[1])
        for name, patterns in selected.items():
            if not patterns[0] and not patterns[1]:
                continue
            contexts[name]["recordsSearched"] += 1
            found = False
            for encoding, needles in zip(("prefixBytePermutations", "plainFloat32"), patterns):
                if any(data.find(needle) >= 0 for needle in needles):
                    matches[(name, channel, packet, encoding)] += 1
                    found = True
            contexts[name]["recordsWithCoincidences"] += found
    return {
        "candidateStateAnchors": anchors, "anchorTicks": len(by_clock),
        "counts": {key: counts[key] for key in ("recordsSearched", "payloadBytesSearched")},
        "contexts": {name: dict(sorted(values.items())) for name, values in contexts.items()},
        "coincidences": [{"context": name, "channel": channel, "packet": packet,
                          "encoding": encoding, "records": count}
                         for (name, channel, packet, encoding), count in sorted(matches.items())],
        "unitAssociationEstablished": False, "healthSemanticsEstablished": False,
    }


def health_word_probe(path):
    from minion_health_research import research as minion_health
    report = minion_health(path, details=True)
    frames, anchors = health_frame_patterns(report)
    del report
    with Replay(path, 18, extra_clock=True) as replay:
        records = ((chunk.kind, chunk.sequence, block.timestamp, block.extra_clock,
                    block.channel, block.packet_id, block.payload) for chunk, block in replay.game_blocks())
        return probe_records(records, frames, anchors)


def research(path, probe_health=False):
    with path.open("rb") as stream:
        header = stream.read(14)
    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD or header[6:14] != FINGERPRINT:
            raise ReplayError("Packet-309 clock research requires the exact pinned build and fingerprint")
        report = audit_records((chunk.kind, block.channel, block.packet_id, block.extra_clock, block.payload)
                               for chunk, block in replay.game_blocks())
    if probe_health:
        report["healthWordProbe"] = health_word_probe(path)
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--probe-health-words", action="store_true",
                        help="Search contemporaneous gameplay payloads for covered minion HP-word coincidences")
    args = parser.parse_args()
    try:
        print(json.dumps([research(path, args.probe_health_words) for path in args.replays], indent=2))
    except (OSError, ReplayError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
