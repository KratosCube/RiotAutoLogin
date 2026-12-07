"""Falsify fixed-position substitution models for candidate opening HP fields.

Known static base HP is a hypothesis label for these gameplay messages. A failure
rejects that model under that assumption; it does not prove HP is absent.
"""
import argparse
from collections import defaultdict
import json
from pathlib import Path
import struct

from champion_health_research import FIRST, audit
from rofl_transport import Replay, ReplayError


def position_candidates(records):
    """Necessary per-byte constraints, not a complete joint decoder search."""
    if not records:
        return [[], [], [], []]
    size = len(records[0][0])
    if any(len(payload) != size or len(bits) != 4 for payload, bits in records):
        raise ReplayError('Group must have one payload size and four-byte labels')
    result = []
    for float_byte in range(4):
        positions = []
        for offset in range(size):
            forward, inverse = {}, {}
            for payload, bits in records:
                encoded, decoded = payload[offset], bits[float_byte]
                if forward.get(encoded, decoded) != decoded or inverse.get(decoded, encoded) != encoded:
                    break
                forward[encoded], inverse[decoded] = decoded, encoded
            else:
                positions.append(offset)
        result.append(positions)
    return result


def probe(paths, static, packets):
    if not packets or any(type(packet) is not int or not 0 <= packet <= 65535 for packet in packets):
        raise ReplayError('Choose valid packet IDs')
    groups = defaultdict(list)
    ambiguous = 0
    for path in paths:
        audit(path, static)  # Existing exact-profile, metadata and static-data validation.
        with Replay(path, 18, extra_clock=True) as replay:
            roster = json.loads(replay.metadata['statsJson'])
            openings = defaultdict(list)
            for _, block in replay.game_blocks():
                if (block.channel != 1 or block.packet_id not in packets or block.timestamp != 0 or
                        not FIRST <= block.entity_id < FIRST + 10):
                    continue
                if len(block.payload) > 1024:
                    raise ReplayError('Opening hypothesis payload exceeds 1024 bytes')
                key = (block.packet_id, len(block.payload), block.entity_id - FIRST)
                openings[key].append(bytes(block.payload))
            for (packet, length, player), values in openings.items():
                if len(values) != 1:
                    ambiguous += 1
                    continue
                hp = static['data'][roster[player]['SKIN']]['stats']['hp']
                groups[packet, length].append((values[0], struct.pack('<f', hp)))
    result = []
    for (packet, size), records in sorted(groups.items()):
        positions = position_candidates(records)
        result.append(dict(packet=packet, length=size, observations=len(records),
                           distinctLabels=len({bits for _, bits in records}),
                           candidatePositionsByFloatByte=positions,
                           rejectedByPerByteConstraints=any(not p for p in positions)))
    return {'schemaVersion': 1, 'replays': len(paths), 'ambiguousOpeningGroups': ambiguous,
            'hypothesis': 'Opening gameplay HP equals static base HP at fixed byte positions within each packet-length group.',
            'groups': result,
            'limitations': ['Per-byte candidates do not establish a joint substitution or field semantics.',
                            'Failure does not exclude conditional positions, another representation or a different HP value.',
                            'No native HP codec is derived from this probe.']}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('replays', type=Path, nargs='+')
    parser.add_argument('--champions', type=Path, required=True)
    parser.add_argument('--packets', type=int, nargs='+', required=True)
    args = parser.parse_args()
    try:
        print(json.dumps(probe(args.replays, json.loads(args.champions.read_text()), args.packets), indent=2))
    except (OSError, ValueError, TypeError, KeyError) as error:
        parser.error(str(error))


if __name__ == '__main__':
    main()
