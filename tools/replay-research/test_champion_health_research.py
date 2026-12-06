"""Synthetic boundary and provenance checks for partial health research."""
import json
from pathlib import Path
import struct
import tempfile
import unittest

from champion_health_research import (
    BUILD, FINGERPRINT, FIRST, OPENING_BYTE_LABELS, CORPUS_BYTE_LABELS, STATIC_VERSION,
    ambiguity_witnesses, audit, decode_prefix, paired_death_intervals, partial_float, gameplay_word_search,
)
from rofl_transport import ReplayError


def encoded(value):
    inverse = {plain: raw for raw, plain in OPENING_BYTE_LABELS.items()}
    return bytes(inverse[byte] for byte in struct.pack('<f', value))


def prefix(maximum=640, current=640):
    return b'\xbf\x74' + encoded(maximum) + b'\xf5' * 4 + encoded(current)


def block(packet, payload, time, player=0, extra=12, channel=1):
    return (bytes([channel]) + struct.pack('<ffIHI', time, extra, len(payload), packet,
                                         FIRST + player) + payload)


def fixture(chunks, build=BUILD, fingerprint=FINGERPRINT):
    build = build.encode('ascii')
    raw = b'RIOT' + struct.pack('<H', 2) + fingerprint + bytes([len(build)]) + build
    for index, (kind, body) in enumerate(chunks):
        raw += struct.pack('<IIBIIB', index + 1, index + 2, kind, len(body), 0, 4) + body
    roster = [{'SKIN': f'Test{i}', 'TEAM': 100 if i < 5 else 200} for i in range(10)]
    metadata = json.dumps({'statsJson': json.dumps(roster), 'gameLength': 4000}).encode()
    return raw + bytes(256) + metadata + struct.pack('<I', len(metadata))


def static():
    return {'version': STATIC_VERSION, 'data': {
        f'Test{i}': {'stats': {'hp': 640}} for i in range(10)}}


class HealthResearchTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.path = Path(self.directory.name) / 'synthetic.rofl'

    def run_audit(self, chunks, **options):
        self.path.write_bytes(fixture(chunks, **options))
        return audit(self.path, static())

    def test_partial_float_does_not_guess_unknown_byte_or_truncation(self):
        self.assertEqual(partial_float(encoded(500)), 500)
        self.assertEqual(partial_float(encoded(0)), 0)
        for raw in (b'', b'\xf5' * 3, b'\xf5' * 5, b'\x00' + b'\xf5' * 3):
            self.assertIsNone(partial_float(raw))
        self.assertIsNone(partial_float(bytes(4), {0: 255}))

    def test_opening_labels_do_not_uniquely_determine_a_full_codec(self):
        a, b = ambiguity_witnesses().values()
        self.assertEqual(len(set(a)), 256)
        self.assertEqual(len(set(b)), 256)
        self.assertEqual(sum(x != y for x, y in zip(a, b)), 8)
        for key, value in OPENING_BYTE_LABELS.items():
            self.assertEqual((a[key], b[key]), (value, value))

    def test_prefix_fields_fail_independently_and_remainder_is_not_consumed(self):
        raw = prefix(640, 500)
        self.assertEqual(decode_prefix(raw).maximum_candidate, 640)
        self.assertEqual(decode_prefix(raw).current_candidate, 500)
        changed = raw[:10] + b'\x00' + raw[11:]
        self.assertEqual(decode_prefix(changed).maximum_candidate, 640)
        self.assertIsNone(decode_prefix(changed).current_candidate)
        self.assertEqual(decode_prefix(raw + b'uninterpreted'), decode_prefix(raw))
        for size in range(14):
            self.assertIsNone(decode_prefix(raw[:size]))
        self.assertIsNone(decode_prefix(b'\xbe\x74' + raw[2:]))

    def test_ambiguous_returns_do_not_manufacture_dead_intervals(self):
        self.assertEqual(dict(paired_death_intervals([(0, 1)], {0: [2, 3]}, 4)), {})
        result = paired_death_intervals([(0, 1), (0, 3)], {0: [2]}, 4)
        self.assertEqual(result[0], [(1, 2), (3, 4)])

    def test_both_clocks_and_chunk_identity_are_required_for_death_context(self):
        opening = b''.join(block(1012, prefix(), 0, player=i) for i in range(10))
        for chunks in (
            [(2, opening), (1, block(67, bytes(5), .5) + block(1183, bytes(2), .5, extra=13)),
             (2, block(1012, prefix(current=0), 1))],
            [(2, opening), (1, block(67, bytes(5), .5)),
             (1, block(1183, bytes(2), .5)), (2, block(1012, prefix(current=0), 1))],
        ):
            result = self.run_audit(chunks)
            self.assertEqual(result['pairedDeathContexts'], 0)
            self.assertEqual(result['counts']['zeroOutsideDeathContext'], 1)

    def test_positive_state_after_death_is_preserved_and_report_omits_identities(self):
        opening = b''.join(block(1012, prefix(), 0, player=i) for i in range(10))
        death = block(67, bytes(5), .5) + block(1183, bytes(2), .5)
        fountain = (block(1098, b'\x50' + bytes.fromhex('e13b6424e1aa2424'), 3) +
                    block(415, b'x', 3) + block(631, b'x', 3))
        result = self.run_audit([(2, opening), (1, death),
            (2, block(1012, prefix(current=500), 1)),
            (2, block(1012, prefix(current=0), 2)), (1, fountain)])
        counts = result['counts']
        self.assertEqual(counts['openingBaseHealthMatches'], 10)
        self.assertEqual(counts['nonzeroEncodedCurrentInsideDeathContext'], 1)
        self.assertEqual(counts['zeroInsideDeathContext'], 1)
        self.assertEqual(result['pairedDeathContexts'], 1)
        self.assertEqual(result['fountainTripletContexts'], 1)
        self.assertNotIn('Test0', json.dumps(result))
        self.assertNotIn('synthetic.rofl', json.dumps(result))
        self.assertNotIn(str(FIRST), json.dumps(result))

    def test_duplicate_opening_is_not_counted_as_a_validation_match(self):
        initial = block(1012, prefix(), 0)
        result = self.run_audit([(2, initial + initial)])
        self.assertEqual(result['counts']['openingBaseHealthChecks'], 0)
        self.assertEqual(result['counts']['openingMissingOrAmbiguous'], 10)
        self.assertEqual(result['completeTenChampionKeyframes'], 0)

    def test_expanded_direct_labels_preserve_legacy_and_witness_ambiguity(self):
        self.assertEqual(len(CORPUS_BYTE_LABELS), 28)
        self.assertEqual(len(set(CORPUS_BYTE_LABELS.values())), 28)
        self.assertTrue(all(CORPUS_BYTE_LABELS[k] == v for k, v in OPENING_BYTE_LABELS.items()))
        for table in ambiguity_witnesses().values():
            self.assertTrue(all(table[k] == v for k, v in CORPUS_BYTE_LABELS.items()))
        inverse = {plain: raw for raw, plain in CORPUS_BYTE_LABELS.items()}
        word = bytes(inverse[b] for b in struct.pack('<f', 769))
        payload = b'\xbf\x74' + word + b'\xf5' * 4 + word
        self.assertIsNone(decode_prefix(payload).current_candidate)
        self.assertEqual(decode_prefix(payload, CORPUS_BYTE_LABELS).current_candidate, 769)
        self.assertEqual(len(OPENING_BYTE_LABELS), 17)

    def test_gameplay_word_search_respects_chunk_channel_entity_and_offset(self):
        word = encoded(640)
        self.path.write_bytes(fixture([
            (2, block(1012, prefix(), 0)),
            (1, block(444, b'x' + word + b'y', 1) +
                block(445, word, 1, channel=2) + block(446, word, 1, player=10)),
        ]))
        result = gameplay_word_search(self.path, {word})
        self.assertEqual(result['championGameplayRecords'], 1)
        self.assertEqual(result['championGameplayBytes'], 6)
        self.assertEqual(result['occurrences'], [{'packet': 444, 'length': 6, 'offset': 1, 'count': 1}])

    def test_expanded_audit_reports_labels_without_changing_original_set(self):
        self.path.write_bytes(fixture([(2, block(1012, prefix(), 0))]))
        report = audit(self.path, static(), CORPUS_BYTE_LABELS, scan_gameplay=True)
        self.assertEqual(report['directByteLabels'], 28)
        self.assertEqual(report['openingByteLabels']['f5'], '00')
        self.assertEqual(report['gameplaySnapshotWordSearch']['occurrences'], [])

    def test_profile_and_static_data_mismatch_fail_closed(self):
        for options in ({'build': '16.23.999.999'}, {'fingerprint': bytes(8)}):
            with self.assertRaises(ReplayError):
                self.run_audit([], **options)
        self.path.write_bytes(fixture([]))
        for data in ([], {'version': 'latest', 'data': {}},
                     {'version': STATIC_VERSION, 'data': {}}):
            with self.assertRaises(ReplayError):
                audit(self.path, data)


if __name__ == '__main__':
    unittest.main()
