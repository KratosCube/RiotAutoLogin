"""Audit complete partial-codec source references, including known lane minions."""
from collections import Counter, defaultdict

from minion_damage_research import end_reference_matches, source_reference_labels
from minion_lifecycle_research import clock_before, corroborating_cleanup


FIRST_PLAYER = 0x40000151


def source_context(actor, at, minions, target_teams, player_teams):
    if FIRST_PLAYER <= actor < FIRST_PLAYER + 10:
        return "player", player_teams[actor - FIRST_PLAYER], None
    source = minions.get(actor)
    if source is None or clock_before(at, source.start):
        return "unknown", None, None
    phase = "withinCandidateLifetime"
    if len(source.ends) == 1:
        if source.ends[0] == at:
            phase = "atActivityEnd"
        elif clock_before(source.ends[0], at):
            phase = "afterActivityEnd"
        if len(source.cleanups) == 1:
            if source.cleanups[0] == at:
                phase = "atObjectCleanup"
            elif clock_before(source.cleanups[0], at):
                phase = "afterObjectCleanup"
    return "laneMinion", target_teams.get(actor), phase


def audit_references(minions, references, ends, target_teams, player_teams,
                     metadata_cs, baseline_assignments, details=False, unsupported_frames=()):
    counts = Counter()
    trailing = defaultdict(Counter)
    known_frames = defaultdict(set)
    unknown_frames = set(unsupported_frames)
    minion_sources = set()
    post_end_delays = []
    minion_observations = []
    aliases = {entity: index + 1 for index, entity in enumerate(minions)}
    for (victim, at), observations in references.items():
        for reference in observations:
            actor = reference.actor
            kind, team, phase = source_context(actor, at, minions, target_teams, player_teams)
            counts[f"{kind}ReferenceRecords"] += 1
            trailing[kind][reference.trailing_bytes] += 1
            if kind == "laneMinion":
                minion_sources.add(actor)
                if details:
                    minion_observations.append({
                        "minion": aliases[victim], "sourceMinionCandidate": aliases[actor],
                        "time": at.time, "extraClock": at.extra, "chunk": at.chunk,
                        "sourcePhase": phase, "referenceBytes": reference.reference_bytes,
                        "trailingOpaqueBytes": reference.trailing_bytes,
                        "sourceEvidence": "candidate",
                    })
                if phase == "afterActivityEnd":
                    counts["minionReferencesAfterActivityEnd"] += 1
                    post_end_delays.append(at.time - minions[actor].ends[0].time)
                elif phase == "afterObjectCleanup":
                    counts["minionReferencesAfterObjectCleanup"] += 1
            if team is None or target_teams[victim] is None or team == target_teams[victim]:
                counts["referenceTeamOrIdentityUnresolved"] += 1
                unknown_frames.add((victim, at))
            else:
                known_frames[(victim, at)].add(actor)
    player_counts = [0] * 10
    player_assignments = {}
    records = []
    for victim, minion in minions.items():
        if len(minion.ends) != 1:
            continue
        at = minion.ends[0]
        key = victim, at
        actors = known_frames.get(key, set())
        actor = None
        if corroborating_cleanup(minion.ends, minion.cleanups) is None:
            status = "uncorroboratedEnd"
        elif key in unknown_frames:
            status = "unknownReferenceContext"
        elif not actors:
            status = "noSupportedReference"
        elif len(actors) != 1:
            status = "multipleSourceReferences"
        else:
            candidate, = actors
            payload = ends.get(key, b"")
            if FIRST_PLAYER <= candidate < FIRST_PLAYER + 10 and len(payload) < 11:
                status = "unsupportedShortPlayerEnd"
            elif not end_reference_matches(payload, candidate):
                status = "endReferenceMismatch"
            else:
                actor = candidate
                status = "corroboratedReferenceSource"
        counts[status] += 1
        kind, phase = None, None
        if actor is not None:
            kind, _, phase = source_context(actor, at, minions, target_teams, player_teams)
            counts[f"{kind}EndSourceCandidates"] += 1
            if kind == "player":
                slot = actor - FIRST_PLAYER
                player_counts[slot] += 1
                player_assignments[victim] = slot
            elif phase == "afterActivityEnd":
                counts["minionEndSourcesAfterOwnActivityEnd"] += 1
        if details:
            records.append({
                "minion": aliases[victim], "time": at.time, "extraClock": at.extra, "chunk": at.chunk,
                "sourceKindCandidate": kind,
                "sourcePlayerCandidate": actor - FIRST_PLAYER + 1 if kind == "player" else None,
                "sourceMinionCandidate": aliases[actor] if kind == "laneMinion" else None,
                "sourcePhase": phase,
                "status": status,
                "lastHitEvidence": "candidate" if kind == "player" else "unknown",
            })
    new = player_assignments.keys() - baseline_assignments.keys()
    removed = baseline_assignments.keys() - player_assignments.keys()
    changed = sum(player_assignments[victim] != baseline_assignments[victim]
                  for victim in player_assignments.keys() & baseline_assignments.keys())
    result = {
        "sourceByteLabels": len(source_reference_labels()),
        "unsupportedReferenceFrames": len(unsupported_frames),
        "distinctKnownMinionSources": len(minion_sources),
        "trailingBytesBySourceKind": {kind: dict(sorted(values.items())) for kind, values in trailing.items()},
        "postEndSourceDelaySecondsRange": [min(post_end_delays), max(post_end_delays)] if post_end_delays else None,
        "baselinePlayerCandidates": len(baseline_assignments),
        "playerSourceCandidates": len(player_assignments),
        "newPlayerCandidates": len(new),
        "baselineCandidatesNoLongerSelected": len(removed),
        "playerAssignmentsChanged": changed,
        "metadataMinusPlayerCandidates": sum(metadata_cs) - sum(player_counts),
        "playersExceedingMetadata": sum(found > expected for found, expected in zip(player_counts, metadata_cs)),
        "counts": dict(sorted(counts.items())),
    }
    if details:
        result["events"] = records
        result["minionSourceObservations"] = minion_observations
    return result
