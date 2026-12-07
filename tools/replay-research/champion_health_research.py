"""Offline, partial champion-health snapshot research for the pinned ROFL profile.

This does not expose runtime HP or infer alive/dead state. Output is aggregate:
no replay names, champion/player identities, entity IDs or payloads are exported.
Unknown byte labels remain unknown; plausible arithmetic extensions are not used.
"""
from __future__ import annotations

import argparse
from bisect import bisect_right
from collections import Counter, defaultdict
from dataclasses import dataclass
import json
import math
from pathlib import Path
import struct

from rofl_transport import Replay, ReplayError, iter_blocks


BUILD = "16.23.841.8428"
FINGERPRINT = bytes.fromhex("8bbfcd5af2bc92db")
STATIC_VERSION = "16.23.1"
FIRST = 0x40000151
# Direct opening-base-HP labels only, derived from patch-specific public data.
# No label is accepted merely because a guessed full codec looks plausible.
OPENING_BYTE_LABELS = {
    0xf5: 0x00, 0x85: 0x80, 0x39: 0x22, 0x6d: 0x44, 0x12: 0x1b,
    0xd4: 0x09, 0xd3: 0x11, 0xf9: 0x20, 0xfd: 0xc0, 0x19: 0x23,
    0x99: 0x27, 0x52: 0x1d, 0xb3: 0x16, 0xf8: 0x28, 0x13: 0x13,
    0x3e: 0xfa, 0x0d: 0x43,
}


# Additional direct opening labels from four later local replay samples.
# Both witnesses also fit these labels. This remains a partial candidate codec.
CORPUS_BYTE_LABELS = {**OPENING_BYTE_LABELS,
    0xed: 0x40, 0xb9: 0x26, 0x53: 0x15, 0xf2: 0x18, 0x93: 0x17,
    0xd9: 0x21, 0x54: 0x0d, 0x72: 0x1c, 0x18: 0x2b, 0x74: 0x0c, 0x94: 0x0f,
}


@dataclass(frozen=True)
class HealthPrefix:
    maximum_candidate: float | None
    current_candidate: float | None


def partial_float(raw: bytes, labels=OPENING_BYTE_LABELS) -> float | None:
    if len(raw) != 4 or any(byte not in labels for byte in raw):
        return None
    value, = struct.unpack('<f', bytes(labels[byte] for byte in raw))
    return value if math.isfinite(value) and value >= 0 else None


def decode_prefix(payload: bytes, labels=OPENING_BYTE_LABELS) -> HealthPrefix | None:
    # Prefix-only research: the variable-length remainder is NOT decoded here.
    if len(payload) < 14 or payload[:2] != b'\xbf\x74':
        return None
    return HealthPrefix(partial_float(payload[2:6], labels), partial_float(payload[10:14], labels))


def ambiguity_witnesses() -> dict[str, bytes]:
    """Two different full permutations that fit all direct opening labels.

    These are counterexamples to uniquely identifying a codec from base HP.
    They are NOT proposed decoders, and are never used by decode_prefix.
    """
    tables = {}
    for name, offset, bit_xor, subtract_from, final_xor in (
            ('extensionA', 52, 4, 119, 40), ('extensionB', 53, 44, 127, 0)):
        values = []
        for raw in range(256):
            value = (offset - (raw ^ 62)) & 255
            rotated = ((value << 3) | (value >> 5)) & 255
            values.append(((subtract_from - (rotated ^ bit_xor)) & 255) ^ final_xor)
        tables[name] = bytes(values)
    return tables


def paired_death_intervals(deaths, returns, duration):
    """Use recorded death-packet pairs and fountain triplets as context only.

    Unlike the native respawn decoder this audit does not corroborate a fountain
    position. Ambiguous return markers leave the interval unknown. The native
    decoder's labels must not be inferred from these simpler research contexts.
    """
    result = defaultdict(list)
    by_player = defaultdict(list)
    for player, time in deaths:
        by_player[player].append(time)
    for player, times in by_player.items():
        times = sorted(set(times))
        markers = sorted(set(returns.get(player, [])))
        for index, start in enumerate(times):
            limit = times[index + 1] if index + 1 < len(times) else duration
            lo, hi = bisect_right(markers, start), bisect_right(markers, limit)
            matches = [t for t in markers[lo:hi] if t < limit]
            if len(matches) == 1:
                result[player].append((start, matches[0]))
            elif not matches and index + 1 == len(times):
                # Terminal interval is censored, not a measured respawn time.
                result[player].append((start, duration))
    return result


def audit(path: Path, static: dict, labels=OPENING_BYTE_LABELS, scan_gameplay=False, word_search_scope='champion', audit_wards=False) -> dict:
    if not isinstance(static, dict) or static.get('version') != STATIC_VERSION or not isinstance(static.get('data'), dict):
        raise ReplayError("Expected the patch-specific champion data file")
    with path.open('rb') as source:
        header = source.read(14)
    if header[6:14] != FINGERPRINT:
        raise ReplayError("Unsupported replay fingerprint")

    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD:
            raise ReplayError("Unsupported replay build")
        roster = json.loads(replay.metadata.get('statsJson', '[]'))
        if not isinstance(roster, list) or len(roster) != 10:
            raise ReplayError("Expected a ten-player roster")
        try:
            teams = [int(player['TEAM']) for player in roster]
            base_hp = [float(static['data'][player['SKIN']]['stats']['hp']) for player in roster]
            duration = float(replay.metadata['gameLength']) / 1000
        except (KeyError, TypeError, ValueError) as error:
            raise ReplayError("Missing required roster or champion-data fields") from error
        if (Counter(teams) != Counter({100: 5, 200: 5}) or
                not all(math.isfinite(hp) and hp > 0 for hp in base_hp) or
                not math.isfinite(duration) or not 0 < duration <= 10800):
            raise ReplayError("Invalid roster or replay duration")

        snapshots = []
        snapshot_slots = defaultdict(Counter)
        initial = defaultdict(list)
        deaths = defaultdict(int)
        returns = defaultdict(int)
        family_counts = Counter()
        total = 0
        for chunk in replay.chunks:
            if chunk.kind not in (1, 2):
                replay.read_chunk(chunk)
                continue
            for block in iter_blocks(replay.read_chunk(chunk), replay.limits.blocks - total, True):
                total += 1
                if total > replay.limits.blocks:
                    raise ReplayError("Block limit exceeded")
                if block.channel != 1 or not FIRST <= block.entity_id < FIRST + 10:
                    continue
                if not 0 <= block.timestamp <= duration:
                    raise ReplayError("Champion observation outside replay duration")
                player = block.entity_id - FIRST
                payload = bytes(block.payload)
                family_counts[chunk.kind, block.packet_id, len(payload)] += 1
                clock = (chunk.sequence, player, block.timestamp, block.extra_clock)
                if chunk.kind == 2 and block.packet_id == 1012:
                    prefix = decode_prefix(payload, labels)
                    snapshot_slots[chunk.sequence][player] += 1
                    snapshots.append((player, block.timestamp, payload, prefix))
                    if block.timestamp == 0:
                        initial[player].append(prefix)
                elif chunk.kind == 1:
                    if block.packet_id == 67 and len(payload) == 5:
                        deaths[clock] |= 1
                    elif block.packet_id == 1183 and len(payload) >= 2:
                        deaths[clock] |= 2
                    if block.packet_id in (415, 631) and payload:
                        returns[clock] |= 2 if block.packet_id == 415 else 4
                    elif block.packet_id == 1098 and len(payload) in (9, 13):
                        known = payload[0] == 0x50 if len(payload) == 9 else payload[0] in (0x56, 0x5a, 0x5c, 0x5e)
                        tail = bytes.fromhex('e13b6424e1aa2424' if teams[player] == 100 else 'eb74d024eb749424')
                        if known and payload[-8:] == tail:
                            returns[clock] |= 1

        death_times = [(key[1], key[2]) for key, bits in deaths.items() if bits == 3]
        return_times = defaultdict(list)
        for key, bits in returns.items():
            if bits == 7:
                return_times[key[1]].append(key[2])
        intervals = paired_death_intervals(death_times, return_times, duration)
        counts = Counter(dict.fromkeys((
            'openingMissingOrAmbiguous', 'openingBaseHealthChecks', 'openingBaseHealthMatches',
            'snapshots', 'unsupportedPrefixes', 'supportedPrefixes', 'maximumDecoded',
            'currentDecoded', 'candidateOrderViolations', 'reservedWordZero',
            'zeroCurrentCandidates', 'zeroInsideDeathContext', 'zeroOutsideDeathContext',
            'snapshotsInsideDeathContext', 'nonzeroEncodedCurrentInsideDeathContext',
        ), 0))
        opening_labels, inverse = {}, {}
        for player in range(10):
            prefixes = initial[player]
            if len(prefixes) != 1 or prefixes[0] is None:
                counts['openingMissingOrAmbiguous'] += 1
                continue
            prefix = prefixes[0]
            counts['openingBaseHealthChecks'] += 1
            counts['openingBaseHealthMatches'] += (prefix.maximum_candidate == base_hp[player]
                                                   and prefix.current_candidate == base_hp[player])
        previous_words = {}
        death_nonzero_ages = []
        death_context_checks = Counter()
        for player, time, payload, prefix in sorted(snapshots, key=lambda row: (row[1], row[0])):
            counts['snapshots'] += 1
            if prefix is None:
                counts['unsupportedPrefixes'] += 1
                continue
            counts['supportedPrefixes'] += 1
            counts['maximumDecoded'] += prefix.maximum_candidate is not None
            counts['currentDecoded'] += prefix.current_candidate is not None
            counts['candidateOrderViolations'] += (prefix.maximum_candidate is not None and
                prefix.current_candidate is not None and prefix.current_candidate > prefix.maximum_candidate)
            counts['reservedWordZero'] += payload[6:10] == b'\xf5' * 4
            context = next(((start, end) for start, end in intervals[player] if start < time < end), None)
            during_death = context is not None
            word = payload[10:14]
            if context is not None and word != b'\xf5' * 4:
                death_nonzero_ages.append(time - context[0])
                death_context_checks['censoredAtReplayEnd' if context[1] == duration else 'endsAtFountainContext'] += 1
                previous = previous_words.get(player)
                if previous is not None and previous[0] < time:
                    death_context_checks['sameAsPreviousSnapshot' if previous[1] == word else 'differentFromPreviousSnapshot'] += 1
                else:
                    death_context_checks['previousSnapshotUnavailable'] += 1
            previous_words[player] = (time, word)
            zero = prefix.current_candidate == 0
            counts['zeroCurrentCandidates'] += zero
            counts['zeroInsideDeathContext'] += zero and during_death
            counts['zeroOutsideDeathContext'] += zero and not during_death
            counts['snapshotsInsideDeathContext'] += during_death
            counts['nonzeroEncodedCurrentInsideDeathContext'] += during_death and payload[10:14] != b'\xf5' * 4
            if time == 0 and len(initial[player]) == 1:
                for encoded, decoded in zip(payload[2:6], struct.pack('<f', base_hp[player])):
                    if ((encoded in opening_labels and opening_labels[encoded] != decoded) or
                            (decoded in inverse and inverse[decoded] != encoded)):
                        raise ReplayError("Opening health labels contradict a byte substitution")
                    opening_labels[encoded], inverse[decoded] = decoded, encoded

        witnesses = ambiguity_witnesses()
        trial_counts = {name: Counter({'physicalChecks': 0, 'physicalMatches': 0})
                        for name in witnesses}
        disagreements = 0
        for _, _, payload, prefix in snapshots:
            if prefix is None:
                continue
            trials = []
            for name, table in witnesses.items():
                maximum, current = (struct.unpack('<f', payload[offset:offset + 4].translate(table))[0]
                                    for offset in (2, 10))
                trials.append((maximum, current))
                trial_counts[name]['physicalChecks'] += 1
                trial_counts[name]['physicalMatches'] += 0 <= current <= maximum <= 20000 and maximum >= 100
            disagreements += trials[0] != trials[1]

        report = {
            'build': BUILD,
            'status': 'research-only partial field interpretation',
            'counts': dict(counts),
            'nonzeroDeathContextChecks': dict(death_context_checks),
            'nonzeroDeathContextAgeSeconds': {
                'minimum': min(death_nonzero_ages) if death_nonzero_ages else None,
                'maximum': max(death_nonzero_ages) if death_nonzero_ages else None},
            'directByteLabels': len(labels),
            'keyframesWithChampionState': len(snapshot_slots),
            'completeTenChampionKeyframes': sum(
                slots == Counter({player: 1 for player in range(10)})
                for slots in snapshot_slots.values()),
            'openingByteLabelsObserved': len(opening_labels),
            'openingByteLabels': {format(k, '02x'): format(v, '02x') for k, v in sorted(opening_labels.items())},
            'pairedDeathContexts': len(death_times),
            'fountainTripletContexts': sum(map(len, return_times.values())),
            'ambiguityWitnesses': {
                'differentEncodedByteMappings': sum(a != b for a, b in zip(*witnesses.values())),
                'snapshotsWithDifferentTrialValues': disagreements,
                'trials': [
                    {'name': name, 'directLabelsMatched': sum(table[k] == v for k, v in labels.items()),
                     **trial_counts[name]} for name, table in witnesses.items()
                ],
                'conclusion': 'Passing opening labels and physical bounds does not uniquely establish the full codec.',
            },
            'limitations': [
                'Opening checks reuse discovery labels and are not an independent holdout.',
                'Nonzero values can persist in death contexts; do not infer alive state.',
                'Unknown bytes are null; no candidate full codec is applied.',
                'Snapshots are sparse; no gameplay HP stream or resources are decoded.',
                'The prefix remainder and middle word have no asserted semantics.',
            ],
            'championPacketFamilies': [
                {'chunkKind': kind, 'channel': 1, 'packet': packet,
                 'length': length, 'count': count}
                for (kind, packet, length), count in sorted(family_counts.items())
            ],
        }

        if scan_gameplay:
            words = {payload[offset:offset + 4] for _, _, payload, prefix in snapshots
                     if prefix is not None for offset in (2, 10)
                     if len(set(payload[offset:offset + 4])) >= 3}
            report['gameplaySnapshotWordSearch'] = gameplay_word_search(path, words, word_search_scope)
        if audit_wards:
            report['wardHealthPrefixCandidates'] = ward_health_audit(path, labels)
        return report


def gameplay_word_search(path, words, scope='champion'):
    """Find byte coincidences, without assigning gameplay field semantics."""
    if scope not in ('champion', 'all'):
        raise ReplayError('Unsupported word-search scope')
    occurrences = Counter()
    records = payload_bytes = total = champion_records = champion_bytes = 0
    with Replay(path, 18, extra_clock=True) as replay:
        for chunk in replay.chunks:
            body = replay.read_chunk(chunk)
            if chunk.kind not in (1, 2):
                continue
            for block in iter_blocks(body, replay.limits.blocks - total, True):
                total += 1
                champion = block.channel == 1 and FIRST <= block.entity_id < FIRST + 10
                if chunk.kind != 1 or scope == 'champion' and not champion:
                    continue
                if champion:
                    champion_records += 1
                    champion_bytes += len(block.payload)
                records += 1
                payload = bytes(block.payload)
                payload_bytes += len(payload)
                for offset in range(len(payload) - 3):
                    if payload[offset:offset + 4] in words:
                        key = (block.channel, block.packet_id, len(payload), offset,
                               'champion' if FIRST <= block.entity_id < FIRST + 10 else 'other',
                               block.channel == 1 and block.packet_id == 1012 and payload.startswith(b'\xbf\x74'))
                        if key not in occurrences and len(occurrences) >= replay.limits.profile_keys:
                            raise ReplayError('Gameplay word-search catalog limit exceeded')
                        occurrences[key] += 1
    results = []
    for key, count in sorted(occurrences.items()):
        entry = dict(packet=key[1], length=key[2], offset=key[3], count=count)
        if scope == 'all':
            entry.update(channel=key[0], entityClass=key[4], healthPrefixCandidate=key[5])
        results.append(entry)
    return {'queryWords': len(words), 'scope': scope,
            'championGameplayRecords': champion_records, 'championGameplayBytes': champion_bytes,
            'selectedGameplayRecords': records, 'selectedGameplayBytes': payload_bytes,
            'occurrences': results,
            'interpretation': 'Exact byte occurrences only; absence does not exclude other encodings or changed values.'}



def ward_health_audit(path, labels):
    """Correlate candidate fields with separately joined ward-placement signals.

    Called by audit after profile/roster validation. Types use the documented
    name discriminator; alternate Farsight forms still require inventory evidence.
    """
    placements, creations, states = {}, {}, {}
    notifications = defaultdict(list)
    endings = defaultdict(set)
    total = notification_count = 0
    def unique(store, key, value, limit):
        if key not in store and len(store) >= limit:
            raise ReplayError('Ward health correlation limit exceeded')
        store[key] = value if key not in store or store[key] == value else None

    with Replay(path, 18, extra_clock=True) as replay:
        roster = json.loads(replay.metadata['statsJson'])
        for chunk in replay.chunks:
            body = replay.read_chunk(chunk)
            if chunk.kind not in (1, 2):
                continue
            last_owner = None
            for block in iter_blocks(body, replay.limits.blocks - total, True):
                total += 1
                if chunk.kind != 1 or block.channel != 1:
                    continue
                clock = (chunk.sequence, block.timestamp, block.extra_clock)
                key = (clock, block.entity_id)
                payload = bytes(block.payload)
                if block.packet_id == 1143 and FIRST <= block.entity_id < FIRST + 10 and 2 <= len(payload) <= 4:
                    last_owner = (clock, block.entity_id - FIRST, total)
                elif block.packet_id == 338 and len(payload) == 3 and payload[2] == 238 and last_owner is not None:
                    if last_owner[0] == clock and total - last_owner[2] <= 32:
                        unique(placements, key, last_owner[1], replay.limits.profile_keys)
                        last_owner = None
                elif block.packet_id == 187 and len(payload) > 21 and not payload[0] & 4:
                    code = payload[21]
                    kind = ('Control' if code in (0x40, 0x83) else
                            'Trinket' if code in (0xda, 0x42, 0x85) else
                            'Support' if code in (0xf2, 0x7d, 0x3a) else 'Unknown')
                    if payload[21:].startswith(bytes.fromhex('6cd7ee2cca0ac60cb71fca8e')):
                        kind = 'Farsight literal'
                    unique(creations, key, kind, replay.limits.profile_keys)
                elif block.packet_id == 1012:
                    unique(states, key, decode_prefix(payload, labels), replay.limits.profile_keys)
                elif block.packet_id == 530:
                    notification_count += 1
                    if notification_count > replay.limits.profile_keys:
                        raise ReplayError('Ward notification correlation limit exceeded')
                    notifications[block.entity_id].append((clock, payload[4:8], payload[-4:]))
                elif block.packet_id == 1197:
                    if block.entity_id not in endings and len(endings) >= replay.limits.profile_keys:
                        raise ReplayError('Ward ending correlation limit exceeded')
                    endings[block.entity_id].add(clock)
    results = Counter()
    packet_contexts = Counter()
    packet_histogram = Counter()
    tail_groups = Counter()
    entity_births = Counter(key[1] for key in placements)
    missing = 0
    for key, owner in placements.items():
        kind, state = creations.get(key), states.get(key)
        if owner is None or kind is None or state is None:
            missing += 1
            continue
        results[kind, state.maximum_candidate, state.current_candidate] += 1
        if kind not in ('Trinket', 'Support', 'Control'):
            continue
        birth, entity = key
        if entity_births[entity] != 1:
            packet_contexts['ambiguousEntityLifetimes'] += 1
            continue
        observed = [(clock, word, tail) for clock, word, tail in notifications[entity] if clock[1] >= birth[1]]
        packet_histogram[len(observed)] += 1
        for clock, word, tail in observed:
            packet_contexts['total'] += 1
            packet_contexts['atPlacement' if clock == birth else 'afterOrOtherPlacementClock'] += 1
            at_end = clock in endings[entity]
            packet_contexts['atObservedEnd' if at_end else 'withoutMatchingObservedEnd'] += 1
            if word == bytes.fromhex('8e0b959d'):
                packet_contexts['fixedWord4to8'] += 1
                tail_groups[kind, tail.hex()] += 1
                packet_contexts['fixedWordAtObservedEnd' if at_end else 'fixedWordWithoutObservedEnd'] += 1
    owner_counts = Counter(owner for owner in placements.values() if owner is not None)
    return {'placementCandidates': len(placements), 'unresolvedJoins': missing,
            'knownNamePacket530Contexts': dict(packet_contexts),
            'knownNamePacket530CountHistogram': {str(k): v for k, v in sorted(packet_histogram.items())},
            'fixedWordNotificationTailGroups': [dict(type=kind, tailWord=tail, count=count)
                                               for (kind, tail), count in sorted(tail_groups.items())],
            'ownerCountersMatchMetadata': all(owner_counts[i] == int(p.get('WARD_PLACED', -1))
                                              for i, p in enumerate(roster)),
            'values': [dict(type=kind, maximumCandidate=maximum, currentCandidate=current, count=count)
                       for (kind, maximum, current), count in sorted(results.items(), key=lambda item: str(item[0]))],
            'interpretation': 'Prefix-field candidates at placement, not damage or a continuous ward-health stream.'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('replays', type=Path, nargs='+')
    parser.add_argument('--champions', type=Path, required=True,
                        help='Local public Data Dragon champion.json for 16.23.1; no automatic download')
    parser.add_argument('--extended-opening-labels', action='store_true',
                        help='Use 28 direct labels from the expanded discovery corpus')
    parser.add_argument('--scan-snapshot-words', action='store_true',
                        help='Search gameplay champion payloads for exact snapshot words')
    parser.add_argument('--word-search-scope', choices=('champion', 'all'), default='champion',
                        help='Include all gameplay channels/entities when explicitly requested')
    parser.add_argument('--audit-ward-health', action='store_true',
                        help='Correlate candidate state fields with ward placement signals')
    args = parser.parse_args()
    try:
        static = json.loads(args.champions.read_text())
        report = {'schemaVersion': 1, 'samples': [audit(path, static, CORPUS_BYTE_LABELS if args.extended_opening_labels else OPENING_BYTE_LABELS,
                                                      args.scan_snapshot_words, args.word_search_scope, args.audit_ward_health) for path in args.replays]}
        print(json.dumps(report, indent=2))
    except (OSError, ValueError, TypeError, ReplayError) as error:
        parser.error(str(error))


if __name__ == '__main__':
    main()
