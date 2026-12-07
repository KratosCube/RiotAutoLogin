"""Extract and audit observed lane-minion events from the pinned ROFL2 profile."""
from __future__ import annotations

import argparse
from bisect import bisect_left, bisect_right
from collections import Counter, defaultdict
from dataclasses import dataclass, field
import json
import math
from pathlib import Path
import re
import struct

from packet_coverage import BUILD, FINGERPRINT
from minion_identity_research import DISCOVERY_ID_LABELS, ID_BYTE_LABELS, MinionIdentity, identify
from minion_lifecycle_research import (
    CLEANUP_ID_LABELS, DISCOVERY_CLEANUP_LABELS, clock_before,
    corroborating_cleanup, matches_cleanup_reference,
)
from rofl_transport import Replay, ReplayError, iter_blocks


# Broad regions around the six observed base exits. These identify the lane
# of origin from the first position, never reclassify a travelling minion.
SPAWN_REGIONS = {
    (100, "bot"): (2000, 1150),
    (100, "top"): (1150, 2100),
    (100, "mid"): (2200, 2200),
    (200, "mid"): (12750, 12750),
    (200, "top"): (12750, 13700),
    (200, "bot"): (13750, 12750),
}
EARLY_LANE_LABELS = {
    0xC2: (100, "bot"), 0x9A: (100, "top"), 0x5F: (100, "mid"),
    0x42: (200, "mid"), 0x24: (200, "top"), 0x39: (200, "bot"),
}
READER = Path(__file__).resolve().parents[2] / "RiotAutoLogin/Services/ReplayMapReader.cs"


def position_codec() -> bytes:
    match = re.search(r'byte\[\] Codec = Convert\.FromHexString\("([0-9a-fA-F]{512})"\)',
                      READER.read_text(encoding="utf-8"))
    if not match:
        raise ReplayError("Cannot locate the pinned spatial codec in the native reader")
    return bytes.fromhex(match[1])


@dataclass(frozen=True)
class Clock:
    chunk: int
    time: float
    extra: float


@dataclass
class Minion:
    start: Clock
    early_lane: tuple[int, str] | None
    initial: tuple[Clock, tuple[float, float]] | None = None
    ends: list[Clock] = field(default_factory=list)
    snapshots: list[tuple[Clock, tuple[float, float] | None]] = field(default_factory=list)
    movement: list[tuple[Clock, float, list[tuple[float, float]]]] = field(default_factory=list)
    identity: MinionIdentity | None = None
    identity_conflict: bool = False
    cleanups: list[Clock] = field(default_factory=list)
    object_snapshots: list[Clock] = field(default_factory=list)


def minion_record(payload, snapshot: bool) -> bool:
    low, high = (11, 15) if snapshot else (15, 21)
    return low <= len(payload) <= high and payload[4] == 0x35


def path_at(data: bytes, offset: int, count: int):
    """Match the native waypoint grammar and decode the observed point followed by its route."""
    if not 1 <= count <= 64:
        return None
    bitmap = offset
    offset += (2 * count + 5) // 8
    points = []
    axes = [0, 0]
    for index in range(2 * count):
        delta_index = index - 2
        delta = (delta_index >= 0 and
                 data[bitmap + delta_index // 8] & (1 << (delta_index % 8)))
        width = 1 if delta else 2
        if offset + width > len(data):
            return None
        value = struct.unpack_from("<b" if delta else "<h", data, offset)[0]
        axis = index % 2
        axes[axis] = axes[axis] + value if delta else value
        offset += width
        if axis == 1:
            x, z = 7358 + 2 * axes[0], 7412 + 2 * axes[1]
            if not (0 <= x <= 15000 and 0 <= z <= 15000):
                return None
            points.append((x, z))
    return points, offset


def position(payload: bytes, entity: int, codec: bytes):
    data = payload.translate(codec)
    if len(data) >= 16:
        x, z, dx, dz = struct.unpack_from("<4f", data, len(data) - 16)
        if 50 < x <= 15000 and 50 < z <= 15000 and abs(dx * dx + dz * dz - 1) < 1e-6:
            return x, z
    at = data.rfind(struct.pack("<I", entity))
    if at < 9 or at + 8 >= len(data) or data[at - 7] != 2 or data[at - 1] != 0:
        return None
    count, _, speed = struct.unpack_from("<HIf", data, at - 2)
    if count % 2 or not 0 < speed < 3000:
        return None
    path = path_at(data, at + 8, count // 2)
    if path is not None and path[1] == len(data):
        return path[0][0]
    return None


def movement_group(data: bytes):
    at = 0
    points = []
    while at < len(data):
        if len(data) - at < 10 or len(points) >= 512:
            return None
        flags, entity, speed = struct.unpack_from("<HIf", data, at)
        if flags >> 8 not in (0, 2) or not 0x40000000 <= entity < 0x41000000 or not 0 <= speed <= 3000:
            return None
        path = path_at(data, at + 10 + (flags & 1), (flags & 255) >> 1)
        if path is None:
            return None
        route, at = path
        points.append((entity, speed, route))
    return points or None


UNSHIFT = bytes((value - 0x97) % 256 for value in range(256))


def movement_routes(payload):
    if len(payload) > 65536:
        return None
    data = bytes(payload).translate(UNSHIFT)
    chosen = None
    for start in range(3, min(12, len(data) - 12)):
        suffix = data[start:]
        group = movement_group(suffix[::2] + suffix[1::2][::-1])
        if group is not None:
            if chosen is not None:
                return None
            chosen = group
    return chosen


def spawn_lane(point):
    if point is None:
        return None
    matches = [lane for lane, center in SPAWN_REGIONS.items()
               if math.dist(point, center) <= 400]
    return matches[0] if len(matches) == 1 else None


def scan(replay, codec, include_movement, identity_labels=ID_BYTE_LABELS,
         cleanup_labels=CLEANUP_ID_LABELS):
    minions = {}
    snapshots = defaultdict(set)
    key_positions = defaultdict(dict)
    object_presence = defaultdict(set)
    snapshot_entities = set()
    other_creations = set()
    counts = Counter()
    ambiguous = set()
    blocks = 0
    for chunk in replay.chunks:
        if chunk.kind not in (1, 2):
            replay.read_chunk(chunk)
            continue
        for block in iter_blocks(replay.read_chunk(chunk), replay.limits.blocks - blocks, True):
            blocks += 1
            if block.timestamp < 0:
                continue
            entity = block.entity_id
            gameplay = chunk.kind == 1
            if gameplay and include_movement and (block.channel, block.packet_id) == (2, 96):
                group = movement_routes(block.payload)
                counts["movementGroupsRejected" if group is None else "movementGroupsParsed"] += 1
                for target, speed, route in group or ():
                    minion = minions.get(target)
                    if minion is not None and not minion.ends and block.timestamp >= minion.start.time:
                        minion.movement.append(
                            (Clock(chunk.sequence, block.timestamp, block.extra_clock), speed, route))
                continue
            if (block.channel != 1 or block.packet_id not in (117, 187, 189, 1012, 1197)
                    or not 0x40000000 <= entity < 0x41000000):
                continue
            at = Clock(chunk.sequence, block.timestamp, block.extra_clock)
            payload = block.payload
            if block.packet_id == 187:
                if gameplay and payload and payload[0] & 4 == 0:
                    other_creations.add(entity)
                continue
            minion = minions.get(entity)
            if block.packet_id == 117:
                if minion is None and entity not in snapshot_entities:
                    continue
                if not matches_cleanup_reference(payload, entity, cleanup_labels):
                    counts["cleanupIdentityUnknown"] += 1
                    continue
                counts["gameplayCleanupIdentityMatched" if gameplay else
                       "snapshotObjectIdentityMatched"] += 1
                if gameplay and minion is not None and not clock_before(at, minion.start):
                    minion.cleanups.append(at)
                elif not gameplay:
                    object_presence[at].add(entity)
                continue
            if block.packet_id == 189:
                if not minion_record(payload, snapshot=not gameplay):
                    counts["unrecognized189Records"] += 1
                    continue
                if gameplay:
                    if entity in minions:
                        ambiguous.add(entity)
                        continue
                    early = EARLY_LANE_LABELS.get(payload[9]) if len(payload) == 15 and payload[10] == 0xe4 else None
                    identity = identify(payload, entity, labels=identity_labels)
                    counts["creationIdentityMatched" if identity else "creationIdentityUnknown"] += 1
                    if identity is not None:
                        counts["creationKindCandidate" if identity.kind_candidate else "creationKindUnknown"] += 1
                    minions[entity] = Minion(at, early, identity=identity)
                else:
                    snapshots[at].add(entity)
                    snapshot_entities.add(entity)
                    identity = identify(payload, entity, snapshot=True, labels=identity_labels)
                    counts["snapshotIdentityMatched" if identity else "snapshotIdentityUnknown"] += 1
                    minion = minions.get(entity)
                    if minion is not None and minion.identity is not None and identity is not None:
                        matched = minion.identity.marker == identity.marker
                        counts["snapshotKindMatchesCreation" if matched else "snapshotKindConflictsCreation"] += 1
                        minion.identity_conflict |= not matched
                continue
            minion = minions.get(entity)
            if gameplay and minion is not None:
                if block.packet_id == 1197 and at.time >= minion.start.time:
                    minion.ends.append(at)
                elif (block.packet_id == 1012 and minion.initial is None and at.chunk == minion.start.chunk
                      and 0 <= at.time - minion.start.time <= 0.1
                      and 0 <= at.extra - minion.start.extra <= 0.1
                      and (point := position(bytes(payload), entity, codec)) is not None):
                    minion.initial = at, point
            elif not gameplay and block.packet_id == 1012 and (minion is not None or entity in snapshots.get(at, ())):
                point = position(bytes(payload), entity, codec)
                if point is not None:
                    key_positions[at][entity] = point

    counts["ambiguousCreationEntities"] = len(ambiguous)
    for entity in ambiguous:
        del minions[entity]
    for at, entities in snapshots.items():
        for entity in entities:
            minion = minions.get(entity)
            if minion is None:
                counts["snapshotsWithoutKnownCreation"] += 1
                counts["snapshotsWithOtherObjectCreation"] += int(entity in other_creations)
                continue
            minion.snapshots.append((at, key_positions.get(at, {}).get(entity)))
    for at, entities in object_presence.items():
        for entity in entities:
            if entity in minions:
                minions[entity].object_snapshots.append(at)
    return minions, snapshots, counts


def spawn_waves(creations):
    """Cluster recorded start times. No scheduled waves or minion count are assumed."""
    groups = []
    for time, lane in sorted(creations, key=lambda creation: creation[0]):
        if not groups or time - groups[-1]["lastCreation"] > 8:
            groups.append({"firstCreation": time, "lastCreation": time, "byTeamLane": Counter()})
        wave = groups[-1]
        wave["lastCreation"] = time
        key = f"{lane[0]}-{lane[1]}" if lane else "unknown"
        wave["byTeamLane"][key] += 1
    return groups


def cross_check_movement(minion, counts):
    movement = sorted(minion.movement, key=lambda observation: observation[0].time)
    times = [at.time for at, _, _ in movement]
    for snapshot, point in minion.snapshots:
        if point is None:
            continue
        index = bisect_left(times, snapshot.time)
        neighbors = movement[max(0, index - 1):index + 1]
        if not neighbors:
            continue
        at, _, route = min(neighbors, key=lambda item: abs(item[0].time - snapshot.time))
        if abs(at.time - snapshot.time) <= 0.1:
            counts["nearCoincidentPositionPairs"] += 1
            if math.dist(route[0], point) <= 50:
                counts["nearCoincidentPositionPairsWithin50Units"] += 1


def audit(path: Path, include_movement=False, details=False, identity_labels=ID_BYTE_LABELS,
          cleanup_labels=CLEANUP_ID_LABELS):
    with path.open("rb") as source:
        header = source.read(14)
    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD or header[6:14] != FINGERPRINT:
            raise ReplayError("Minion research requires the exact pinned build and fingerprint")
        minions, snapshots, counts = scan(replay, position_codec(), include_movement,
                                         identity_labels, cleanup_labels)
    lanes = Counter()
    kinds = Counter()
    records = []
    creations = []
    cleanup_delays = []
    last_keyframe = max(snapshots, key=lambda at: at.time, default=None)
    for alias, (entity, minion) in enumerate(minions.items(), 1):
        lane = spawn_lane(minion.initial[1] if minion.initial else None)
        kind = minion.identity.kind_candidate if minion.identity and not minion.identity_conflict else None
        kinds[kind or "unknown"] += 1
        creations.append((minion.start.time, lane))
        if lane is not None:
            lanes[lane] += 1
        if minion.early_lane is not None and lane is not None:
            counts["earlyLaneMatches" if minion.early_lane == lane else "earlyLaneConflicts"] += 1
        if minion.initial is not None:
            counts["creationPositions"] += 1
        end = minion.ends[0] if len(minion.ends) == 1 else None
        cleanup = corroborating_cleanup(minion.ends, minion.cleanups)
        if cleanup is not None:
            counts["corroboratedActivityEnds"] += 1
            cleanup_delays.append(cleanup.time - end.time)
        elif end is not None:
            counts["activityEndsWithoutCorroboratingCleanup"] += 1
        if not minion.ends:
            counts["openLifecycle"] += 1
            if last_keyframe is not None:
                if clock_before(last_keyframe, minion.start):
                    counts["openBornAfterLastKeyframe"] += 1
                elif entity in snapshots[last_keyframe]:
                    counts["openPresentAtLastKeyframe"] += 1
                else:
                    counts["openMissingAtLastKeyframe"] += 1
        counts["uniqueRemovalCandidates" if end else "missingOrAmbiguousRemoval"] += 1
        for at, observed in snapshots.items():
            present = entity in observed
            if present:
                counts["keyframePresenceObservations"] += 1
            if clock_before(at, minion.start) or (end is not None and clock_before(end, at)):
                if present:
                    counts["keyframePresenceOutsideCandidateLifetime"] += 1
                elif end is not None and minion.start.time < at.time < end.time:
                    counts["sameTickEndBeforeKeyframe"] += 1
            elif (end is not None and clock_before(minion.start, at) and
                  clock_before(at, end) and not present):
                counts["candidateLifetimeMissingKeyframePresence"] += 1
        live_snapshots = {at for at, _ in minion.snapshots}
        for at in minion.object_snapshots:
            if end is not None and cleanup is not None and clock_before(end, at) and clock_before(at, cleanup):
                counts["postEndObjectSnapshots"] += 1
                counts["postEndObjectSnapshotsWithoutLivePresence"] += int(at not in live_snapshots)
            if cleanup is not None and clock_before(cleanup, at):
                counts["objectSnapshotsAfterCleanup"] += 1
        counts["keyframePositions"] += sum(point is not None for _, point in minion.snapshots)
        if minion.movement:
            counts["minionsWithGameplayPositions"] += 1
            counts["gameplayPositions"] += len(minion.movement)
            cross_check_movement(minion, counts)
        if details:
            if cleanup is not None:
                lifecycle_status = "corroboratedEnd"
            elif end is not None:
                lifecycle_status = "endCandidate"
            elif minion.ends:
                lifecycle_status = "ambiguousEnd"
            else:
                lifecycle_status = "open"
            records.append({
                "minion": alias,
                "team": lane[0] if lane else None,
                "laneOfOrigin": lane[1] if lane else None,
                "kindCandidate": kind,
                "kindEvidence": "candidate" if kind else "unknown",
                "creation": clock_json(minion.start),
                "removalCandidate": clock_json(end) if end else None,
                "lifecycle": {
                    "status": lifecycle_status,
                    "activityEnd": clock_json(end) if end else None,
                    "cleanup": clock_json(cleanup) if cleanup else None,
                    "cleanupObservations": [clock_json(at) for at in minion.cleanups],
                    "endCause": "unknown",
                    "lastLiveSnapshot": clock_json(max(live_snapshots, key=lambda at: at.time))
                                        if live_snapshots else None,
                },
                "initialPosition": observation_json(*minion.initial) if minion.initial else None,
                "keyframes": [observation_json(at, point) for at, point in minion.snapshots],
                "movement": [{**observation_json(at, route[0]), "speed": speed, "waypoints": route}
                             for at, speed, route in minion.movement],
            })

    waves = spawn_waves(creations)
    report = {
        "schema": "riotautologin-minion-wave-research/v1",
        "clientBuild": BUILD,
        "status": "research",
        "identityByteLabels": len(identity_labels),
        "cleanupByteLabels": len(cleanup_labels),
        "cleanupDelaySecondsRange": [min(cleanup_delays), max(cleanup_delays)] if cleanup_delays else None,
        "auditedGameplayMovement": include_movement,
        "creationRecords": len(minions),
        "classifiedBySpawnPosition": {f"{team}-{lane}": count for (team, lane), count in sorted(lanes.items())},
        "candidateKindCounts": dict(sorted(kinds.items())),
        "unclassifiedSpawn": len(minions) - sum(lanes.values()),
        "keyframesWithObservations": len(snapshots),
        "reconstructedSpawnWaves": len(waves),
        "waveSizeCounts": dict(sorted(Counter(sum(wave["byTeamLane"].values()) for wave in waves).items())),
        "audit": dict(sorted(counts.items())),
    }
    if details:
        wave_starts = [wave["firstCreation"] for wave in waves]
        for wave in waves:
            wave["candidateKindsByTeamLane"] = defaultdict(Counter)
        for record in records:
            time = record["creation"]["time"]
            # One-based number of the latest wave starting at or before creation.
            record["reconstructedWave"] = bisect_right(wave_starts, time)
            group = f'{record["team"]}-{record["laneOfOrigin"]}'
            wave = waves[record["reconstructedWave"] - 1]
            wave["candidateKindsByTeamLane"][group][record["kindCandidate"] or "unknown"] += 1
        report["waves"] = waves
        report["minions"] = records
    return report


def clock_json(at):
    return {"chunk": at.chunk, "time": at.time, "extraClock": at.extra}


def observation_json(at, point):
    return {**clock_json(at), "position": point}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--movement", action="store_true", help="Also decode gameplay positions from packet 96")
    parser.add_argument("--details", action="store_true", help="Include local per-minion observations")
    parser.add_argument("--discovery-id-labels", action="store_true",
                        help="Use only ID labels frozen from the first research replay")
    parser.add_argument("--discovery-cleanup-labels", action="store_true",
                        help="Use only packet-117 reference labels from the first research replay")
    args = parser.parse_args()
    try:
        labels = DISCOVERY_ID_LABELS if args.discovery_id_labels else ID_BYTE_LABELS
        cleanup_labels = DISCOVERY_CLEANUP_LABELS if args.discovery_cleanup_labels else CLEANUP_ID_LABELS
        reports = [audit(path, args.movement, args.details, labels, cleanup_labels) for path in args.replays]
    except (OSError, ReplayError) as error:
        parser.error(str(error))
    print(json.dumps(reports, indent=2))


if __name__ == "__main__":
    main()
