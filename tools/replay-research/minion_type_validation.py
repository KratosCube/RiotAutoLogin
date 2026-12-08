"""Audit candidate minion classes against snapshots, formations and inhibitor events."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path

from minion_wave_research import BUILD, FINGERPRINT, audit
from rofl_transport import Replay, ReplayError, iter_blocks


ANNOUNCEMENT_SIGNATURE = bytes([0x5b] + [0x76] * 8 + [1] * 4)


def inhibitor_destructions(path):
    """Reuse the native initial identity and exact-clock three-signal criteria."""
    with path.open("rb") as source:
        header = source.read(14)
    inhibitors, short_objects = set(), set()
    views = defaultdict(list)
    signals = defaultdict(int)
    total = 0
    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD or header[6:14] != FINGERPRINT:
            raise ReplayError("Candidate types require the exact pinned build and fingerprint")
        for chunk in replay.chunks:
            if chunk.kind not in (1, 2):
                replay.read_chunk(chunk)
                continue
            for block in iter_blocks(replay.read_chunk(chunk), replay.limits.blocks - total, True):
                total += 1
                entity, packet, time = block.entity_id, block.packet_id, block.timestamp
                if block.channel != 1 or not 0x4000012b <= entity < 0x40000151:
                    continue
                payload = bytes(block.payload)
                if chunk.kind == 2:
                    if time == 0:
                        if packet == 947 and payload == b"\x91":
                            inhibitors.add(entity)
                        if packet == 1012 and payload == b"\xbe\x71\xa6":
                            short_objects.add(entity)
                    if time <= 61 and packet == 66 and payload in (b"\x77\x8f", b"\x77\xdb"):
                        views[entity].append((time, 100 if payload[1] == 0x8f else 200))
                    continue
                key = (entity, chunk.sequence, time, block.extra_clock)
                if (packet == 172 and len(payload) == 116 and payload[1] == 0x36
                        and payload[2:15] == ANNOUNCEMENT_SIGNATURE):
                    signals[key] |= 1
                elif packet == 947 and payload == b"\x80":
                    signals[key] |= 2
                elif packet == 47 and 3 <= len(payload) <= 6:
                    signals[key] |= 4

    events = []
    for (entity, _, time, _), flags in signals.items():
        if flags != 7 or entity not in inhibitors & short_objects or not views[entity]:
            continue
        first_time = min(at for at, _ in views[entity])
        teams = {team for at, team in views[entity] if at == first_time}
        if len(teams) == 1:
            events.append((time, teams.pop()))
    return sorted(set(events))


def composition_evidence(report, inhibitor_events):
    opening = defaultdict(Counter)
    first_siege = None
    super_context = Counter()
    super_by_lane = Counter()
    for minion in report["minions"]:
        kind = minion["kindCandidate"]
        if minion["reconstructedWave"] == 1:
            opening[(minion["team"], minion["laneOfOrigin"])][kind or "unknown"] += 1
        if kind == "siege":
            wave = minion["reconstructedWave"]
            first_siege = wave if first_siege is None else min(first_siege, wave)
        if kind == "super":
            time = minion["creation"]["time"]
            prior = any(at < time and team == 300 - minion["team"]
                        for at, team in inhibitor_events)
            super_context["withPriorEnemyInhibitorDestruction" if prior else
                          "withoutPriorEnemyInhibitorDestruction"] += 1
            super_by_lane[f'{minion["team"]}-{minion["laneOfOrigin"]}'] += 1
    return {
        "openingTeamLaneGroups": len(opening),
        "openingGroupsWithThreeMeleeThreeRanged": sum(
            counts == Counter(melee=3, ranged=3) for counts in opening.values()),
        "firstSiegeCandidateSpawnWave": first_siege,
        "corroboratedInhibitorDestructions": len(inhibitor_events),
        "superCandidateContext": dict(sorted(super_context.items())),
        "superCandidatesByTeamLane": dict(sorted(super_by_lane.items())),
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    args = parser.parse_args()
    reports = []
    try:
        for path in args.replays:
            events = inhibitor_destructions(path)
            report = audit(path, details=True)
            result = composition_evidence(report, events)
            result["candidateKindCounts"] = report["candidateKindCounts"]
            result["identityAudit"] = {key: value for key, value in report["audit"].items()
                                       if "Identity" in key or "Kind" in key}
            reports.append(result)
    except (OSError, ReplayError) as error:
        parser.error(str(error))
    print(json.dumps(reports, indent=2))


if __name__ == "__main__":
    main()
