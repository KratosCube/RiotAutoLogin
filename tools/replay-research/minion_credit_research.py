"""Cross-check partial minion end-source candidates with identity-bound damage."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path

from minion_damage_research import (
    DISCOVERY_TARGET_LABELS, TARGET_ID_LABELS, damage_reference, damage_source, end_source_candidate,
)
from minion_source_reference_audit import audit_references
from minion_lifecycle_research import corroborating_cleanup
from minion_wave_research import BUILD, FINGERPRINT, Clock, position_codec, scan, spawn_lane
from rofl_transport import Replay, ReplayError


def credit_candidate(minion, candidate, damage_sources, target_team, player_teams):
    if corroborating_cleanup(minion.ends, minion.cleanups) is None:
        return None, "uncorroboratedEnd"
    if candidate is None:
        return None, "unknownEndSource"
    if target_team is None:
        return None, "unknownTargetTeam"
    if player_teams[candidate] == target_team:
        return None, "sameTeamEndSource"
    if not damage_sources:
        return None, "noSupportedDamageSource"
    if len(damage_sources) != 1:
        return None, "multipleDamageSources"
    if candidate not in damage_sources:
        return None, "conflictingDamageSource"
    return candidate, "corroboratedSourceCandidate"


def research(path, details=False, labels=TARGET_ID_LABELS, source_references=False):
    with path.open("rb") as stream:
        header = stream.read(14)
    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD or header[6:14] != FINGERPRINT:
            raise ReplayError("Minion credit research requires the exact pinned build and fingerprint")
        try:
            roster = json.loads(replay.metadata["statsJson"])
            if len(roster) != 10:
                raise ReplayError("Expected ten roster entries")
            teams = [int(player["TEAM"]) for player in roster]
            metadata_cs = [int(player["MINIONS_KILLED"]) for player in roster]
        except (KeyError, TypeError, ValueError) as error:
            raise ReplayError("Missing or invalid team/CS metadata") from error
        if Counter(teams) != Counter({100: 5, 200: 5}) or any(not 0 <= count <= 10000 for count in metadata_cs):
            raise ReplayError("Unsupported team layout or CS counter")

        minions, _, _ = scan(replay, position_codec(), include_movement=False)
        target_teams = {}
        for entity, minion in minions.items():
            lane = spawn_lane(minion.initial[1]) if minion.initial else None
            target_teams[entity] = lane[0] if lane else None
        damage_frames = defaultdict(set)
        reference_frames = defaultdict(list)
        unsupported_reference_frames = set()
        end_frames = {}
        counts = Counter()
        for chunk, block in replay.game_blocks():
            entity = block.entity_id
            if block.channel != 1 or entity not in minions or block.packet_id not in (530, 1197):
                continue
            at = Clock(chunk.sequence, block.timestamp, block.extra_clock)
            key = entity, at
            if block.packet_id == 1197:
                end_frames[key] = bytes(block.payload)
                continue
            if source_references:
                reference = damage_reference(block.payload, entity, labels)
                if reference is not None:
                    reference_frames[key].append(reference)
                else:
                    unsupported_reference_frames.add(key)
            source = damage_source(block.payload, entity, labels)
            if source is None:
                counts["damageRecordsUnsupported"] += 1
                continue
            counts["damageRecordsIdentityMatched"] += 1
            if target_teams[entity] is None or teams[source] == target_teams[entity]:
                counts["damageRecordsTeamRejected"] += 1
                continue
            damage_frames[key].add(source)

    supported = [0] * 10
    assignments = {}
    end_groups = Counter()
    candidate_groups = Counter()
    records = []
    for alias, (entity, minion) in enumerate(minions.items(), 1):
        if len(minion.ends) != 1:
            counts["minionsWithoutUniqueEnd"] += 1
            continue
        at = minion.ends[0]
        end_groups[at] += 1
        candidate = end_source_candidate(end_frames.get((entity, at), b""))
        source, reason = credit_candidate(
            minion, candidate, damage_frames.get((entity, at), set()), target_teams[entity], teams)
        counts[reason] += 1
        if source is not None:
            assignments[entity] = source
            supported[source] += 1
            candidate_groups[at] += 1
        if details:
            records.append({
                "minion": alias, "time": at.time, "extraClock": at.extra, "chunk": at.chunk,
                "playerCandidate": source + 1 if source is not None else None,
                "lastHitEvidence": "candidate" if source is not None else "unknown",
                "status": reason,
            })
    counts["simultaneousEndGroups"] = sum(count > 1 for count in end_groups.values())
    counts["supportedCandidatesInSimultaneousEndGroups"] = sum(
        count for at, count in candidate_groups.items() if end_groups[at] > 1)
    gaps = [expected - found for expected, found in zip(metadata_cs, supported)]
    report = {
        "clientBuild": BUILD,
        "status": "research",
        "targetByteLabels": len(labels),
        "metadataMinionsKilled": sum(metadata_cs),
        "supportedSourceCandidates": sum(supported),
        "metadataMinusCandidates": sum(gaps),
        "playersExceedingMetadata": sum(gap < 0 for gap in gaps),
        "counts": dict(sorted(counts.items())),
    }
    if source_references:
        report["sourceReferenceAudit"] = audit_references(
            minions, reference_frames, end_frames, target_teams, teams, metadata_cs, assignments,
            details, unsupported_reference_frames)
    if details:
        report["players"] = [
            {"player": index + 1, "metadataMinionsKilled": expected,
             "supportedSourceCandidates": found, "difference": expected - found}
            for index, (expected, found) in enumerate(zip(metadata_cs, supported))
        ]
        report["events"] = records
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--details", action="store_true", help="Include local anonymous player slots and events")
    parser.add_argument("--discovery-target-labels", action="store_true",
                        help="Use only target-ID labels frozen from discovery sample 1")
    parser.add_argument("--source-references", action="store_true",
                        help="Also audit complete partial-codec references, including known minion sources")
    args = parser.parse_args()
    labels = DISCOVERY_TARGET_LABELS if args.discovery_target_labels else TARGET_ID_LABELS
    try:
        reports = [research(path, args.details, labels, args.source_references) for path in args.replays]
    except (OSError, ReplayError) as error:
        parser.error(str(error))
    print(json.dumps(reports, indent=2))


if __name__ == "__main__":
    main()
