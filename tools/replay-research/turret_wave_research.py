"""Find review candidates for minion waves reaching a standing outer turret."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass
import json
import math
from pathlib import Path
import re
import struct

from lane_state_research import LANES, estimate_at, project, traces
from minion_wave_research import BUILD, FINGERPRINT, READER, audit
from rofl_transport import Replay, ReplayError, iter_blocks


RADIUS = 750  # Review geometry, not a decoded aggro range.
MIN_ATTACKERS = 3
MAX_AGE = 3
MIN_CONSECUTIVE_SAMPLES = 3
OUTER_SIGNATURE = bytes.fromhex("bf74f58974ad")
ANNOUNCEMENT = bytes.fromhex("5b767676767676767601010101")


@dataclass(frozen=True)
class Turret:
    team: int
    lane: str
    point: tuple[float, float]
    end: float


def read_outer_turrets(path):
    source = READER.with_name("ReplayMapReader.Structures.cs").read_text(encoding="utf-8")
    match = re.search(r"SnapshotPositionCodec = Convert\.FromHexString\((.*?)\);", source, re.S)
    codec = bytes.fromhex("".join(re.findall(r'"([0-9a-f]+)"', match[1]))) if match else b""
    if len(codec) != 256:
        raise ReplayError("Cannot locate the pinned structure coordinate codec")
    with path.open("rb") as stream:
        header = stream.read(14)
    kinds, positions, teams, signals = set(), defaultdict(set), defaultdict(set), defaultdict(int)
    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD or header[6:14] != FINGERPRINT:
            raise ReplayError("Turret wave research requires the exact pinned build and fingerprint")
        duration_ms = replay.metadata.get("gameLength")
        if type(duration_ms) not in (int, float) or not 0 < duration_ms <= 10_800_000:
            raise ReplayError("Invalid game duration")
        blocks = 0
        for chunk in replay.chunks:
            if chunk.kind not in (1, 2):
                continue
            for block in iter_blocks(replay.read_chunk(chunk), replay.limits.blocks - blocks, True):
                blocks += 1
                entity, packet, time = block.entity_id, block.packet_id, block.timestamp
                if block.channel != 1 or not 0x4000012b <= entity < 0x40000151:
                    continue
                payload = bytes(block.payload)
                if chunk.kind == 2 and time == 0:
                    if packet == 1012 and len(payload) == 41 and payload.startswith(OUTER_SIGNATURE):
                        kinds.add(entity)
                    elif packet == 944 and len(payload) == 12:
                        point = struct.unpack(">ff", payload[-8:].translate(codec))
                        if all(0 <= axis <= 15000 for axis in point):
                            positions[entity].add(point)
                    elif packet == 66 and payload in (b"\x77\x8f", b"\x77\xdb"):
                        teams[entity].add(100 if payload[1] == 0x8f else 200)
                elif chunk.kind == 1 and time > 0:
                    clock = (entity, chunk.sequence, time, block.extra_clock)
                    if packet == 172 and len(payload) == 116 and payload[1] in (0x34, 0xb4) and payload[2:15] == ANNOUNCEMENT:
                        signals[clock] |= 1
                    elif packet == 557 and 29 <= len(payload) <= 33:
                        signals[clock] |= 2

    destruction = defaultdict(lambda: math.inf)
    for (entity, _, time, _), flags in signals.items():
        if flags == 3:
            destruction[entity] = min(destruction[entity], time)

    sites = {}
    for entity in kinds:
        if len(positions[entity]) != 1 or len(teams[entity]) != 1:
            continue
        point, = positions[entity]
        team, = teams[entity]
        lanes = [lane for lane in LANES if project(point, lane) is not None]
        if len(lanes) != 1 or (team, lanes[0]) in sites:
            raise ReplayError("Ambiguous outer turret lane")
        sites[(team, lanes[0])] = Turret(team, lanes[0], point, destruction[entity])
    if len(sites) != 6:
        raise ReplayError("Expected six corroborated outer turret sites")
    return sites, duration_ms / 1000


def near_turret(point, turret):
    return math.dist(point, turret.point) <= RADIUS


def episodes(samples):
    """Report contiguous seconds with at least three observed/projected attackers."""
    result = []
    run = []
    for time, count in samples:
        if run and (time != run[-1][0] + 1 or count < MIN_ATTACKERS):
            add_episode(result, run)
            run = []
        if count >= MIN_ATTACKERS:
            run.append((time, count))
    add_episode(result, run)
    return result


def add_episode(result, run):
    if len(run) < MIN_CONSECUTIVE_SAMPLES:
        return
    peak = max(run, key=lambda row: row[1])
    result.append({
        "firstSample": run[0][0],
        "lastSample": run[-1][0],
        "eligibleAt": run[MIN_CONSECUTIVE_SAMPLES - 1][0],
        "peakTime": peak[0],
        "peakMinionsNearTurret": peak[1],
        "visualLabel": None,
    })


def wave_audit(data, sites, duration):
    by_lane = defaultdict(list)
    for trace in data:
        by_lane[(trace.team, trace.lane)].append(trace)
    comparisons = Counter()
    groups = []
    for (team, lane), turret in sorted(sites.items()):
        attackers = by_lane[(300 - team, lane)]
        bound = min(duration, turret.end)
        nearby = Counter()
        for trace in attackers:
            start = math.ceil(trace.classified_at)
            end = math.ceil(min(bound, trace.end, trace.times[-1] + MAX_AGE + 1))
            for time in range(start, end):
                sample = estimate_at(trace, time, MAX_AGE, True)
                if sample is not None and near_turret(sample[1], turret):
                    nearby[time] += 1
        windows = episodes(sorted(nearby.items()))

        # Keyframe positions only validate instantaneous proximity. The
        # multi-second episode criterion is not testable from sparse snapshots.
        keyframes = defaultdict(list)
        for trace in attackers:
            for key in trace.keyframes:
                if key["time"] < bound:
                    keyframes[key["time"]].append(key["position"])
        review = []
        for time, points in sorted(keyframes.items()):
            if any(point is None for point in points):
                comparisons["skippedMissingKeyframePosition"] += 1
                continue
            expected = sum(near_turret(point, turret) for point in points)
            found = 0
            for trace in attackers:
                if not trace.classified_at <= time < trace.end:
                    continue
                sample = estimate_at(trace, time, MAX_AGE, True)
                if sample is not None and near_turret(sample[1], turret):
                    found += 1
            if expected or found:
                comparisons["nonemptyProximityComparisons"] += 1
                comparisons["nonemptyExactCounts"] += int(expected == found)
            positive, detected = expected >= MIN_ATTACKERS, found >= MIN_ATTACKERS
            comparisons[f"reference{'Positive' if positive else 'Negative'}Estimate{'Positive' if detected else 'Negative'}"] += 1
            if expected or found:
                review.append({"time": time, "snapshotCount": expected, "estimatedCount": found,
                               "visualLabel": None})
        groups.append({"defendingTeam": team, "lane": lane, "turretPosition": turret.point,
                       "destructionCandidate": turret.end if math.isfinite(turret.end) else None,
                       "windows": windows, "snapshotReview": review})
    return {"outerTurrets": len(groups),
            "candidateWindows": sum(len(group["windows"]) for group in groups),
            "snapshotComparisons": dict(sorted(comparisons.items())), "groups": groups}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", nargs="+", type=Path)
    parser.add_argument("--review", action="store_true", help="Include local timestamps for visual review")
    args = parser.parse_args()
    reports = []
    try:
        for path in args.replays:
            sites, duration = read_outer_turrets(path)
            report = audit(path, include_movement=True, details=True)
            data = list(traces(report))
            if not data:
                raise ReplayError("No classified lane minions found")
            result = wave_audit(data, sites, duration)
            if not args.review:
                del result["groups"]
            reports.append(result)
    except (OSError, ReplayError) as error:
        parser.error(str(error))
    print(json.dumps(reports, indent=2))


if __name__ == "__main__":
    main()
