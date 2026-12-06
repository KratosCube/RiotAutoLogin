"""Offline exact-HP anchor validation and gameplay field-occurrence research.

External Float32 bit labels are assertions supplied by the researcher. Coincident
bytes and surviving witness tables do not establish gameplay HP semantics.
"""
from collections import Counter
import argparse
import hashlib
import json
import math
from pathlib import Path
import struct

from champion_health_research import (FIRST, OPENING_BYTE_LABELS, ambiguity_witnesses,
                                      audit, decode_prefix)
from rofl_transport import Replay, ReplayError, iter_blocks

FIELDS = {'maximum': 2, 'current': 10}


def extend_labels(pairs):
    """Apply exact external labels atomically, retaining a bijective codec."""
    labels = dict(OPENING_BYTE_LABELS)
    inverse = {plain: raw for raw, plain in labels.items()}
    for raw, bits in pairs:
        if len(raw) != 4 or len(bits) != 4:
            raise ReplayError('An exact anchor must contain four bytes')
        value, = struct.unpack('<f', bits)
        if not 0 <= value <= 20000:
            raise ReplayError('Nonfinite or out-of-range external HP anchor')
        for encoded, plain in zip(raw, bits):
            if labels.get(encoded, plain) != plain or inverse.get(plain, encoded) != encoded:
                raise ReplayError('External anchors conflict with a byte permutation')
            labels[encoded] = plain
            inverse[plain] = encoded
    return labels


def research(path, static, anchors=None):
    baseline = audit(path, static)  # Exact profile, container, roster and bounds.
    observations = [] if anchors is None else anchors.get('observations')
    if not isinstance(observations, list) or len(observations) > 64:
        raise ReplayError('Expected at most 64 exact external observations')
    if anchors is not None:
        with path.open('rb') as source:
            digest = hashlib.file_digest(source, 'sha256').hexdigest()
        if anchors.get('replaySha256') != digest:
            raise ReplayError('External anchors belong to another replay')
    requested = {}
    for item in observations:
        try:
            key = (item['chunk'], item['blockOffset'], item['field'])
            bits = bytes.fromhex(item['valueBitsLE'])
            if (type(key[0]) is not int or type(key[1]) is not int or key[0] < 0 or key[1] < 0 or
                    key[2] not in FIELDS or len(bits) != 4 or
                    item.get('sourceKind') != 'independent-exact-float32' or
                    not isinstance(item.get('evidence'), str) or not item['evidence'].strip()):
                raise ValueError()
        except (KeyError, TypeError, ValueError) as error:
            raise ReplayError('Invalid exact external anchor or provenance') from error
        if key in requested:
            raise ReplayError('Duplicate external observation')
        requested[key] = bits

    snapshots, pairs, matched = [], [], set()
    witnesses = ambiguity_witnesses()
    disagreements = Counter()
    ceiling_separated = Counter()
    differing_byte_positions = Counter()
    query_words = set()
    total = 0
    with Replay(path, 18, extra_clock=True) as replay:
        for chunk in replay.chunks:
            body = replay.read_chunk(chunk)
            if chunk.kind not in (1, 2):
                continue
            for block in iter_blocks(body, replay.limits.blocks - total, True):
                total += 1
                if chunk.kind != 2 or block.channel != 1 or block.packet_id != 1012 or not FIRST <= block.entity_id < FIRST + 10:
                    continue
                payload = bytes(block.payload)
                if decode_prefix(payload) is None:
                    continue
                snapshots.append(payload)
                for field, offset in FIELDS.items():
                    word = payload[offset:offset + 4]
                    key = (chunk.sequence, block.offset, field)
                    if key in requested:
                        matched.add(key)
                        pairs.append((word, requested[key]))
                        query_words.add(word)
                    a, b = [word.translate(table) for table in witnesses.values()]
                    if a != b:
                        disagreements[field] += 1
                        for position, byte in enumerate(word):
                            if len({table[byte] for table in witnesses.values()}) > 1:
                                differing_byte_positions[field, position] += 1
                        left, right = struct.unpack('<f', a)[0], struct.unpack('<f', b)[0]
                        if math.isfinite(left) and math.isfinite(right) and math.ceil(left) != math.ceil(right):
                            ceiling_separated[field] += 1
    if matched != set(requested):
        raise ReplayError('An anchor did not uniquely select a supported champion snapshot')
    labels = extend_labels(pairs)
    survivors = [name for name, table in witnesses.items()
                 if all(word.translate(table) == bits for word, bits in pairs)]

    # Nonzero, varied words reduce trivial matches. A match is still just a
    # byte occurrence; masks, entity semantics and field codecs need validation.
    query_words = {word for word in query_words if len(set(word)) >= 3}
    occurrences = Counter()
    total = 0
    with Replay(path, 18, extra_clock=True) as replay:
        for chunk in replay.chunks:
            body = replay.read_chunk(chunk)
            if chunk.kind not in (1, 2):
                continue
            for block in iter_blocks(body, replay.limits.blocks - total, True):
                total += 1
                if chunk.kind != 1 or block.channel != 1 or not FIRST <= block.entity_id < FIRST + 10:
                    continue
                payload = bytes(block.payload)
                for word in query_words:
                    offset = payload.find(word)
                    while offset >= 0:
                        family = (block.packet_id, len(payload), offset)
                        if family not in occurrences and len(occurrences) >= replay.limits.profile_keys:
                            raise ReplayError('Gameplay occurrence catalog limit exceeded')
                        occurrences[family] += 1
                        offset = payload.find(word, offset + 1)
    from champion_health_research import partial_float
    return {
        'schemaVersion': 1,
        'status': 'candidate HP prefix; externally asserted exact anchors',
        'snapshots': len(snapshots), 'externalObservations': len(pairs),
        'newByteLabels': len(labels) - len(OPENING_BYTE_LABELS),
        'witnessDisagreementsByField': dict(disagreements),
        'disagreementsSeparatedByMathematicalCeiling': dict(ceiling_separated),
        'disagreementBytePositions': [dict(field=k[0], floatByteOffset=k[1], count=v)
                                      for k, v in sorted(differing_byte_positions.items())],
        'witnessesConsistentWithExternalAnchors': survivors,
        'fieldsCoveredAfterAnchors': {field: sum(partial_float(p[offset:offset + 4], labels) is not None
                                                for p in snapshots) for field, offset in FIELDS.items()},
        'fieldsCoveredBeforeAnchors': {field: baseline['counts'][field + 'Decoded'] for field in FIELDS},
        'gameplayQueryWords': len(query_words),
        'candidateGameplayOccurrences': [dict(packet=k[0], length=k[1], offset=k[2], occurrences=v)
                                         for k, v in sorted(occurrences.items())],
        'limitations': ['External anchor truth and independence require human verification.',
                       'Surviving witnesses are not an exhaustive set of possible codecs.',
                       'Byte occurrences do not establish HP gameplay fields or a shared codec.',
                       'No death state, mana, energy or damage amount is inferred.'],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('replay', type=Path)
    parser.add_argument('--champions', type=Path, required=True)
    parser.add_argument('--anchors', type=Path)
    args = parser.parse_args()
    try:
        result = research(args.replay, json.loads(args.champions.read_text()),
                          json.loads(args.anchors.read_text()) if args.anchors else None)
        print(json.dumps(result, indent=2))
    except (OSError, ValueError, TypeError, AttributeError) as error:
        parser.error(str(error))


if __name__ == '__main__':
    main()
