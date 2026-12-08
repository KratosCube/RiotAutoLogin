"""Identity-only decoding of packet 933 for the exact 16.23 replay profile."""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass
import json
from pathlib import Path

from minion_damage_research import partial_reference
from minion_lifecycle_research import clock_before, corroborating_cleanup
from minion_wave_research import BUILD, FINGERPRINT, Clock, position_codec, scan
from rofl_transport import Replay, ReplayError, iter_blocks

# Direct envelope-ID labels from every supported packet-933 record in sample 1.
# These labels apply only to the reference field, never to the twenty opaque bytes.
DISCOVERY_REFERENCE_LABELS = {
    0x00: 0x70, 0x01: 0x73, 0x02: 0x25, 0x03: 0x59, 0x04: 0x24,
    0x05: 0x27, 0x07: 0x8e, 0x08: 0xba, 0x09: 0x2b, 0x0a: 0xae,
    0x0b: 0xfe, 0x0c: 0xde, 0x0e: 0x35, 0x0f: 0xd2, 0x10: 0x44,
    0x12: 0xc7, 0x13: 0x7e, 0x14: 0x2a, 0x15: 0x60, 0x16: 0xc2,
    0x17: 0xe1, 0x18: 0x6f, 0x19: 0xe6, 0x1a: 0xd3, 0x1b: 0xbb,
    0x1c: 0x56, 0x1d: 0x62, 0x1e: 0x22, 0x1f: 0xdf, 0x21: 0x31,
    0x22: 0x9d, 0x23: 0x9c, 0x24: 0x8b, 0x25: 0x1c, 0x26: 0x53,
    0x27: 0xc3, 0x28: 0x7c, 0x29: 0xfa, 0x2a: 0x6e, 0x2b: 0xee,
    0x2c: 0xab, 0x2d: 0x52, 0x2e: 0x47, 0x2f: 0x85, 0x30: 0x46,
    0x32: 0x03, 0x34: 0x21, 0x36: 0x95, 0x37: 0x1a, 0x38: 0x92,
    0x39: 0x86, 0x3b: 0xe7, 0x3c: 0xfd, 0x3d: 0xb6, 0x3e: 0x2f,
    0x3f: 0x7a, 0x40: 0x45, 0x41: 0xd9, 0x43: 0x89, 0x44: 0xf4,
    0x45: 0xe3, 0x46: 0xa6, 0x47: 0xce, 0x48: 0x99, 0x49: 0xc4,
    0x4b: 0xdd, 0x4d: 0x7f, 0x4e: 0x20, 0x4f: 0x4a, 0x50: 0xca,
    0x51: 0x3f, 0x52: 0x01, 0x53: 0x0d, 0x54: 0x91, 0x55: 0x16,
    0x56: 0xb8, 0x57: 0x55, 0x58: 0x43, 0x59: 0x17, 0x5a: 0x36,
    0x5b: 0x49, 0x5c: 0xa7, 0x5d: 0x0e, 0x5e: 0x88, 0x5f: 0xa9,
    0x60: 0x18, 0x61: 0xbf, 0x62: 0xa1, 0x63: 0xe8, 0x64: 0xda,
    0x65: 0xd5, 0x66: 0x4c, 0x67: 0x32, 0x69: 0x65, 0x6a: 0xd8,
    0x6b: 0xec, 0x6c: 0x94, 0x6d: 0xe0, 0x6e: 0x06, 0x6f: 0x1d,
    0x70: 0x90, 0x71: 0x98, 0x72: 0x3e, 0x73: 0xb2, 0x75: 0xdb,
    0x76: 0xf0, 0x77: 0x38, 0x78: 0xb1, 0x79: 0x58, 0x7b: 0xf9,
    0x7c: 0x2c, 0x7d: 0x87, 0x7e: 0x10, 0x7f: 0x1b, 0x80: 0xd4,
    0x81: 0x08, 0x82: 0x15, 0x83: 0xf7, 0x84: 0xd6, 0x85: 0x72,
    0x86: 0xd7, 0x87: 0x66, 0x88: 0xb4, 0x89: 0x8c, 0x8a: 0x76,
    0x8b: 0xe9, 0x8c: 0x5e, 0x8d: 0xaf, 0x8e: 0x82, 0x8f: 0x8d,
    0x90: 0xf1, 0x91: 0xfb, 0x92: 0xb3, 0x93: 0xad, 0x94: 0x28,
    0x95: 0xfc, 0x96: 0xa0, 0x97: 0x3b, 0x98: 0xff, 0x99: 0xbe,
    0x9b: 0x0b, 0x9c: 0xb5, 0x9d: 0xa8, 0x9f: 0xcd, 0xa0: 0x33,
    0xa1: 0x81, 0xa2: 0x9a, 0xa3: 0xaa, 0xa4: 0xbc, 0xa5: 0x48,
    0xa7: 0x26, 0xa8: 0xe2, 0xa9: 0x3a, 0xaa: 0x5b, 0xab: 0xc5,
    0xac: 0x12, 0xad: 0x9e, 0xae: 0xac, 0xb0: 0x07, 0xb1: 0x04,
    0xb2: 0xf3, 0xb3: 0x51, 0xb4: 0xef, 0xb5: 0xea, 0xb6: 0x34,
    0xb7: 0xf5, 0xb8: 0xeb, 0xb9: 0x78, 0xba: 0x6c, 0xbc: 0x4b,
    0xbd: 0x23, 0xbe: 0x42, 0xbf: 0xb0, 0xc0: 0xc8, 0xc1: 0xd1,
    0xc2: 0xed, 0xc3: 0xdc, 0xc4: 0xa5, 0xc5: 0x1f, 0xc6: 0x4f,
    0xc8: 0x41, 0xca: 0x9b, 0xcb: 0xb9, 0xcc: 0xcb, 0xcd: 0x67,
    0xce: 0x7b, 0xcf: 0x39, 0xd0: 0xe4, 0xd1: 0x8f, 0xd2: 0xcc,
    0xd3: 0x2e, 0xd4: 0xa2, 0xd5: 0xc9, 0xd6: 0x0a, 0xd7: 0x6a,
    0xd8: 0xd0, 0xd9: 0xa3, 0xda: 0xc0, 0xdb: 0xe5, 0xdc: 0x05,
    0xdd: 0x84, 0xde: 0x5c, 0xdf: 0xf8, 0xe0: 0x0f, 0xe1: 0x69,
    0xe2: 0x80, 0xe3: 0xb7, 0xe4: 0x68, 0xe5: 0xc6, 0xe6: 0x2d,
    0xe7: 0x61, 0xe8: 0x64, 0xe9: 0x5f, 0xea: 0xc1, 0xeb: 0xa4,
    0xec: 0x93, 0xed: 0x8a, 0xee: 0x02, 0xf0: 0x97, 0xf1: 0xbd,
    0xf2: 0x75, 0xf3: 0x74, 0xf4: 0x9f, 0xf5: 0xf6, 0xf6: 0x5d,
    0xf9: 0xf2, 0xfa: 0x3d, 0xfb: 0x77, 0xfc: 0x96, 0xfd: 0x71,
    0xfe: 0x83, 0xff: 0xcf,
}

# Additional direct labels from samples 2 and 4; sample 3 added none.
# One symbol is still unobserved. It is not filled by completing a permutation.
REFERENCE_LABELS = {
    **DISCOVERY_REFERENCE_LABELS,
    0x0d: 0x11, 0x11: 0x30, 0x20: 0x57, 0x31: 0x40, 0x33: 0x79,
    0x35: 0x5a, 0x3a: 0x50, 0x42: 0x1e, 0x4a: 0x63, 0x4c: 0x19,
    0x68: 0x37, 0x74: 0x6d, 0x7a: 0x4e, 0x9a: 0x29, 0x9e: 0x54,
    0xa6: 0x14, 0xaf: 0x6b, 0xbb: 0x4d, 0xc7: 0x3c, 0xc9: 0x13,
    0xef: 0x0c, 0xf7: 0x7d, 0xf8: 0x09,
}


@dataclass(frozen=True)
class UnitReference:
    entity: int
    reference_bytes: int
    opaque_words: tuple[bytes, ...]


def unit_reference(payload, labels=REFERENCE_LABELS):
    """Decode the bounded reference, retaining all other fields as raw words."""
    if len(payload) not in (23, 24) or payload[0] & 0xf8 != 0x70:
        return None
    reference = partial_reference(payload, 1, labels)
    if reference is None:
        return None
    entity, end = reference
    if end not in (3, 4) or len(payload) - end != 20:
        return None
    return UnitReference(entity, end - 1,
                         tuple(bytes(payload[at:at + 4]) for at in range(end, len(payload), 4)))


def audit_records(records, minions, labels=REFERENCE_LABELS, details=False):
    counts, widths, owners = Counter(), Counter(), Counter()
    notices = defaultdict(list)
    snapshot_keys = {(entity, at) for entity, minion in minions.items()
                     for at, _ in minion.snapshots}
    object_keys = {(entity, at) for entity, minion in minions.items()
                   for at in minion.object_snapshots}
    ended_snapshot_delays = []
    aliases = {}
    events = []
    for kind, at, entity, payload in records:
        counts["records"] += 1
        counts["gameplayRecords" if kind == 1 else "keyframeRecords"] += 1
        reference = unit_reference(payload, labels)
        if reference is None:
            counts["unknownOrUnsupportedReferences"] += 1
            continue
        if reference.entity != entity:
            counts["envelopeConflicts"] += 1
            continue
        counts["identityMatches"] += 1
        widths[reference.reference_bytes] += 1
        owner = ("knownLaneMinion" if entity in minions else
                 "championRange" if 0x40000151 <= entity < 0x4000015b else "otherUnit")
        owners[owner] += 1
        if entity in minions:
            minion = minions[entity]
            if kind == 1:
                if clock_before(at, minion.start):
                    counts["minionNoticesBeforeCreation"] += 1
                else:
                    notices[entity].append(at)
                    if len(minion.ends) == 1 and clock_before(minion.ends[0], at):
                        counts["minionNoticesAfterActivityEnd"] += 1
            else:
                counts["minionKeyframe117IdentityMatches" if (entity, at) in object_keys else
                       "minionKeyframeWithout117Identity"] += 1
                if (entity, at) in snapshot_keys:
                    counts["minionKeyframePresenceMatches"] += 1
                else:
                    counts["minionKeyframeWithout189Presence"] += 1
                    cleanup = corroborating_cleanup(minion.ends, minion.cleanups)
                    if (cleanup is not None and not clock_before(at, minion.ends[0])
                            and clock_before(at, cleanup)):
                        counts["minionKeyframesAtOrAfterEndBeforeCleanup"] += 1
                        ended_snapshot_delays.append(at.time - minion.ends[0].time)
                        if at.time < minion.ends[0].time:
                            counts["minionKeyframesResolvedByRecordedClockOrder"] += 1
                    else:
                        counts["minionKeyframesWithoutExplainedLifecycleContext"] += 1
        if details:
            alias = aliases.setdefault(entity, len(aliases) + 1)
            events.append({"unit": alias, "ownerClass": owner, "time": at.time,
                           "extraClock": at.extra, "chunk": at.chunk,
                           "chunkKind": "gameplay" if kind == 1 else "keyframe",
                           "referenceBytes": reference.reference_bytes,
                           "identityEvidence": "recorded", "numericFieldsEvidence": "unknown"})
    delays = [times[0].time - minions[entity].start.time for entity, times in notices.items()]
    result = {
        "schema": "riotautologin-unit-reference-research/v1",
        "build": BUILD, "fingerprint": FINGERPRINT.hex(), "researchOnly": True,
        "referenceByteLabels": len(labels),
        "counts": dict(sorted(counts.items())),
        "referenceWidths": dict(sorted(widths.items())),
        "identityMatchesByOwnerClass": dict(sorted(owners.items())),
        "knownLaneMinions": len(minions),
        "minionsWithGameplayNotice": len(notices),
        "minionsWithoutGameplayNotice": len(minions) - len(notices),
        "duplicateMinionGameplayNotices": sum(max(0, len(times) - 1) for times in notices.values()),
        "firstNoticeDelaySecondsRange": [min(delays), max(delays)] if delays else None,
        "endedKeyframeDelaySecondsRange": ([min(ended_snapshot_delays), max(ended_snapshot_delays)]
                                           if ended_snapshot_delays else None),
        "opaqueWordsAfterReference": 5,
        "decodedNumericFields": [],
    }
    if details:
        result["events"] = events
    return result


def research(path, labels=REFERENCE_LABELS, details=False):
    with path.open("rb") as stream:
        header = stream.read(14)
    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD or header[6:14] != FINGERPRINT:
            raise ReplayError("Unit reference research requires the exact pinned build and fingerprint")
        minions, _, _ = scan(replay, position_codec(), include_movement=False)

        def records():
            blocks = 0
            for chunk in replay.chunks:
                if chunk.kind not in (1, 2):
                    continue
                for block in iter_blocks(replay.read_chunk(chunk), replay.limits.blocks - blocks, True):
                    blocks += 1
                    if block.channel == 1 and block.packet_id == 933:
                        at = Clock(chunk.sequence, block.timestamp, block.extra_clock)
                        yield chunk.kind, at, block.entity_id, block.payload

        return audit_records(records(), minions, labels, details)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--discovery-labels", action="store_true",
                        help="Use only the 232 reference labels frozen from sample 1")
    parser.add_argument("--details", action="store_true",
                        help="Include anonymous identity observations, never opaque words or account data")
    args = parser.parse_args()
    labels = DISCOVERY_REFERENCE_LABELS if args.discovery_labels else REFERENCE_LABELS
    try:
        print(json.dumps([research(path, labels, args.details) for path in args.replays], indent=2))
    except (OSError, ReplayError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
