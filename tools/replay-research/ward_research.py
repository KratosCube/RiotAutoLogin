"""Find ward-sequence hypotheses in a saved replay; never emit map positions.

Sequence hypothesis informed by Danmoreng/league-replay-analyzer,
docs/packet-ward-semantic-findings.md. No upstream patch profile is applied.
Matching one game's counters is evidence to investigate, not semantic proof.
"""
from __future__ import annotations

import argparse
from collections import Counter, deque
from dataclasses import dataclass, field
import json
from pathlib import Path

from rofl_transport import Replay, ReplayError, inspect


@dataclass
class Owner:
    slot: int
    index: int
    offset: int
    used: set = field(default_factory=set)


def reference(replay: Replay, profile: dict):
    roster = profile['candidateRoster']
    scores = roster['topRunScores']
    if not scores or (len(scores) > 1 and scores[0][0] == scores[1][0]):
        raise ReplayError('No unique candidate roster; cannot compare participant counters')
    ids = roster['entityIds']
    try:
        stats = json.loads(replay.metadata['statsJson'])
        counts = [int(s['WARD_PLACED']) for s in stats]
    except (ValueError, KeyError, TypeError, RecursionError) as error:
        raise ReplayError('Ward counters unavailable') from error
    if len(ids) != 10 or len(counts) != 10 or any(not 0 <= v <= 10000 for v in counts):
        raise ReplayError('Expected ten bounded participant ward counters')
    return {ident: index for index, ident in enumerate(ids)}, counts


def discover(replay: Replay, profile: dict, channel: int = 1, window: int = 32):
    slots, expected = reference(replay, profile)
    latest = {}
    candidates = {}
    last_group = None
    for index, (chunk, block) in enumerate(replay.game_blocks()):
        # Both recorded clocks must match. Never link across chunks/timestamps.
        group = (chunk.sequence, block.timestamp, block.extra_clock)
        if group != last_group:
            latest.clear()
            last_group = group
        if block.channel != channel:
            continue
        if block.entity_id in slots and 2 <= len(block.payload) <= 4:
            latest[block.packet_id] = Owner(slots[block.entity_id], index, block.offset)
        if len(block.payload) != 3 or block.entity_id in slots or block.entity_id < 0x40000000:
            continue
        marker = (block.packet_id, block.payload[2])
        for owner_packet, owner in latest.items():
            if index - owner.index > window or marker in owner.used:
                continue
            owner.used.add(marker)
            key = (owner_packet, *marker)
            if key not in candidates:
                if len(candidates) >= 4096:
                    raise ReplayError('Candidate search limit exceeded')
                candidates[key] = [0] * len(slots)
            candidates[key][owner.slot] += 1
    results = []
    for (owner_packet, marker_packet, marker_byte), actual in candidates.items():
        if sum(v > 0 for v in actual) < 7:
            continue
        results.append({'ownerPacket': owner_packet, 'markerPacket': marker_packet,
                        'markerByte': marker_byte, 'countsByCandidateSlot': actual,
                        'absoluteCounterError': sum(abs(a - b) for a, b in zip(actual, expected))})
    results.sort(key=lambda r: (r['absoluteCounterError'], r['ownerPacket'], r['markerPacket'], r['markerByte']))
    return {'schema': 'riotautologin-ward-sequence-research/v1', 'researchOnly': True,
            'semanticStatus': 'candidate', 'positionAvailable': False,
            'participantOrderAssumed': True, 'expectedWardCounts': expected,
            'independentReplayValidation': False, 'windowBlocks': window,
            'channel': channel, 'candidates': results[:20]}


def extract(replay: Replay, slots: dict, owner_packet: int, marker_packet: int,
            marker_byte: int, channel: int = 1, window: int = 32):
    """Explicit candidate grammar, with byte provenance and unknown lifetimes."""
    owner = None
    last_group = None
    recent = deque(maxlen=window)
    used_entities = set()
    for index, (chunk, block) in enumerate(replay.game_blocks()):
        group = (chunk.sequence, block.timestamp, block.extra_clock)
        if group != last_group:
            owner = None
            recent.clear()
            last_group = group
        if block.channel != channel:
            continue
        if block.packet_id == owner_packet and block.entity_id in slots and 2 <= len(block.payload) <= 4:
            owner = Owner(slots[block.entity_id], index, block.offset)
        if (block.packet_id == marker_packet and len(block.payload) == 3
                and block.payload[2] == marker_byte and owner
                and index - owner.index <= window and block.entity_id >= 0x40000000
                and block.entity_id not in slots):
            if block.entity_id in used_entities:
                raise ReplayError('Repeated entity in a placement hypothesis; grammar needs review')
            if len(used_entities) >= 10000:
                raise ReplayError('Candidate event limit exceeded')
            used_entities.add(block.entity_id)
            related = [{'packetId': p.packet_id, 'offset': p.offset,
                        'length': len(p.payload)} for p in recent if p.entity_id == block.entity_id]
            yield {'status': 'candidate', 'recordedTime': block.timestamp,
                   'extraClock': block.extra_clock, 'candidateSlot': owner.slot,
                   'entityId': block.entity_id, 'position': None, 'removedAt': None,
                   'wardType': None, 'source': {'chunkSequence': chunk.sequence,
                   'chunkId': chunk.id, 'channel': channel, 'ownerPacket': owner_packet,
                   'ownerOffset': owner.offset, 'markerPacket': marker_packet,
                   'markerOffset': block.offset, 'relatedPackets': related}}
            owner = None
        recent.append(block)


def removal_candidates(replay: Replay, profile: dict, placements: list, channel: int = 1):
    """Counter-test conservative kill hypotheses; expiration is not inferred."""
    slots, _ = reference(replay, profile)
    try:
        expected = [int(s['WARD_KILLED']) for s in json.loads(replay.metadata['statsJson'])]
    except (ValueError, KeyError, TypeError) as error:
        raise ReplayError('Ward removal counters unavailable') from error
    if len(expected) != 10 or any(not 0 <= v <= 10000 for v in expected):
        raise ReplayError('Expected ten bounded ward removal counters')
    tracked = {p['entityId']: p for p in placements}
    latest, groups, last_group = {}, {}, None
    for index, (chunk, block) in enumerate(replay.game_blocks()):
        group = (chunk.sequence, block.timestamp, block.extra_clock)
        if group != last_group:
            latest.clear()
            last_group = group
        if block.channel != channel:
            continue
        if block.entity_id in slots and len(block.payload) in (6, 7):
            latest[block.packet_id] = Owner(slots[block.entity_id], index, block.offset)
        if block.entity_id not in tracked or len(block.payload) not in (21, 28, 29):
            continue
        if block.timestamp < tracked[block.entity_id]['recordedTime']:
            continue
        for owner_packet, owner in latest.items():
            key = (owner_packet, block.packet_id, len(block.payload))
            if key not in groups:
                if len(groups) >= 4096:
                    raise ReplayError('Removal search limit exceeded')
                groups[key] = {'counts': [0] * len(slots), 'entities': set(), 'duplicates': 0, 'maxGap': 0}
            row = groups[key]
            row['maxGap'] = max(row['maxGap'], index - owner.index)
            if block.entity_id in row['entities']:
                row['duplicates'] += 1
                continue
            row['entities'].add(block.entity_id)
            row['counts'][owner.slot] += 1
    candidates = []
    for (owner, packet, length), row in groups.items():
        counts = row['counts']
        candidates.append({'killerOwnerPacket': owner, 'removalPacket': packet,
                           'payloadLength': length, 'countsByCandidateSlot': counts,
                           'maxPacketGap': row['maxGap'],
                           'duplicateEntitySignals': row['duplicates'],
                           'absoluteCounterError': sum(abs(a - b) for a, b in zip(counts, expected))})
    candidates.sort(key=lambda r: (r['absoluteCounterError'], r['duplicateEntitySignals'],
                                  r['killerOwnerPacket'], r['removalPacket'], r['payloadLength']))
    return {'status': 'candidate', 'expectedWardKillCounts': expected,
            'expirationDecoded': False, 'activeAtTimeAvailable': False,
            'candidates': candidates[:20]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('replay', type=Path)
    parser.add_argument('--chunk-header-bytes', required=True, choices=(17, 18), type=int)
    parser.add_argument('--extra-block-clock', action='store_true')
    parser.add_argument('--channel', type=int, choices=range(16), default=1)
    parser.add_argument('--owner-packet', type=lambda v: int(v, 0))
    parser.add_argument('--marker-packet', type=lambda v: int(v, 0))
    parser.add_argument('--marker-byte', type=lambda v: int(v, 0))
    parser.add_argument('--research-removals', action='store_true',
                        help='Also search conservative kill hypotheses for the explicit placement grammar')
    args = parser.parse_args()
    supplied = [args.owner_packet, args.marker_packet, args.marker_byte]
    if any(v is not None for v in supplied) and not all(v is not None for v in supplied):
        parser.error('Supply all three candidate grammar fields, or omit all three for discovery')
    if any(v is not None and not 0 <= v <= limit for v, limit in zip(supplied, [65535, 65535, 255])):
        parser.error('Candidate grammar field outside its wire range')
    if args.research_removals and args.owner_packet is None:
        parser.error('Removal research requires an explicit placement grammar')
    try:
        with Replay(args.replay, args.chunk_header_bytes, extra_clock=args.extra_block_clock) as replay:
            profile = inspect(replay)
            if args.owner_packet is None:
                result = discover(replay, profile, args.channel)
            else:
                slots, expected = reference(replay, profile)
                events = list(extract(replay, slots, *supplied, channel=args.channel))
                counts = Counter(e['candidateSlot'] for e in events)
                result = {'schema': 'riotautologin-ward-evidence-research/v1',
                          'researchOnly': True, 'positionAvailable': False,
                          'participantOrderAssumed': True, 'expectedWardCounts': expected,
                          'observedCandidateCounts': [counts[i] for i in range(len(slots))],
                          'events': events}
                if args.research_removals:
                    result['removalResearch'] = removal_candidates(replay, profile, events, args.channel)
            print(json.dumps(result, indent=2, allow_nan=False))
    except (OSError, ReplayError) as error:
        parser.exit(1, f'Ward research failed: {error}\n')


if __name__ == '__main__':
    main()
