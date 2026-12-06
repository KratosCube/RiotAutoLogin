"""Synthetic anchor consistency and bounded selective-search regressions."""
import hashlib
import json
from pathlib import Path
import struct
import tempfile
import unittest

from champion_health_research import OPENING_BYTE_LABELS, ambiguity_witnesses
from health_anchor_research import extend_labels, research
from rofl_transport import ReplayError
from test_champion_health_research import block, fixture, prefix, static


class AnchorResearchTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.path = Path(self.temp.name) / 'private-sample.rofl'
        self.value = struct.pack('<f', 1234)
        table = ambiguity_witnesses()['extensionA']
        self.word = bytes(table.index(byte) for byte in self.value)
        snapshot = prefix()[:10] + self.word
        self.path.write_bytes(fixture([(2, block(1012, snapshot, 0)),
                                       (1, block(444, b'abc' + self.word + b'z', 1))]))
        self.anchors = {'replaySha256': hashlib.sha256(self.path.read_bytes()).hexdigest(),
                        'observations': [{'chunk': 0, 'blockOffset': 0, 'field': 'current',
                                          'valueBitsLE': self.value.hex(),
                                          'sourceKind': 'independent-exact-float32',
                                          'evidence': 'Synthetic external oracle'}]}

    def test_exact_anchor_extends_partial_labels_and_finds_gameplay_occurrence(self):
        report = research(self.path, static(), self.anchors)
        self.assertGreater(report['newByteLabels'], 0)
        self.assertEqual(report['fieldsCoveredBeforeAnchors']['current'], 0)
        self.assertEqual(report['fieldsCoveredAfterAnchors']['current'], 1)
        self.assertEqual(report['candidateGameplayOccurrences'],
                         [{'packet': 444, 'length': 8, 'offset': 3, 'occurrences': 1}])
        output = json.dumps(report)
        for secret in ('private-sample', 'Synthetic external oracle', self.word.hex()):
            self.assertNotIn(secret, output)

    def test_witnesses_do_not_extend_labels_without_external_anchors(self):
        report = research(self.path, static())
        self.assertEqual(report['newByteLabels'], 0)
        self.assertEqual(len(report['witnessesConsistentWithExternalAnchors']), 2)
        self.assertEqual(report['gameplayQueryWords'], 0)

    def test_conflicting_direct_and_inverse_labels_fail_atomically(self):
        original = dict(OPENING_BYTE_LABELS)
        for word, bits in [(b'\xf5' * 4, struct.pack('<f', 500)),
                           (b'\x00' * 4, bytes(4))]:
            with self.assertRaises(ReplayError):
                extend_labels([(word, bits)])
        self.assertEqual(OPENING_BYTE_LABELS, original)

    def test_wrong_replay_and_missing_observation_fail(self):
        self.anchors['replaySha256'] = '0' * 64
        with self.assertRaises(ReplayError):
            research(self.path, static(), self.anchors)
        self.anchors['replaySha256'] = hashlib.sha256(self.path.read_bytes()).hexdigest()
        self.anchors['observations'][0]['blockOffset'] = 1
        with self.assertRaises(ReplayError):
            research(self.path, static(), self.anchors)

    def test_duplicate_and_inexact_labels_fail(self):
        for change in ('duplicate', 'inexact', 'nonfinite'):
            anchors = json.loads(json.dumps(self.anchors))
            if change == 'duplicate':
                anchors['observations'] *= 2
            elif change == 'inexact':
                anchors['observations'][0]['sourceKind'] = 'rounded-hud-number'
            else:
                anchors['observations'][0]['valueBitsLE'] = '0000807f'
            with self.assertRaises(ReplayError):
                research(self.path, static(), anchors)

    def interval_case(self, lower=831, upper=832, low_closed=False, high_closed=True):
        table = ambiguity_witnesses()['extensionA']
        def word(value):
            return bytes(table.index(byte) for byte in struct.pack('<f', value))
        payload = b'\xbf\x74' + word(1400) + b'\xf5' * 4 + word(832)
        self.path.write_bytes(fixture([(2, block(1012, payload, 0))]))
        anchors = {'replaySha256': hashlib.sha256(self.path.read_bytes()).hexdigest(),
                   'observations': [{'chunk': 0, 'blockOffset': 0, 'field': 'current',
                                     'sourceKind': 'independent-hp-interval',
                                     'lower': lower, 'upper': upper,
                                     'lowerInclusive': low_closed, 'upperInclusive': high_closed,
                                     'evidence': 'Synthetic independently bounded observation'}]}
        return anchors

    def test_interval_can_reject_witness_without_adding_byte_labels(self):
        report = research(self.path, static(), self.interval_case())
        self.assertEqual(report['witnessesConsistentWithExternalAnchors'], ['extensionA'])
        self.assertEqual(report['newByteLabels'], 0)
        self.assertEqual(report['fieldsCoveredAfterAnchors']['current'], 0)
        self.assertEqual(report['intervalObservations'], 1)
        self.assertEqual(report['gameplayQueryWords'], 0)

    def test_interval_boundaries_use_explicit_open_and_closed_ends(self):
        # Witness A is exactly 832, witness B is exactly 860.
        for closed in (False, True):
            anchors = self.interval_case(832, 860, closed, closed)
            result = research(self.path, static(), anchors)
            self.assertEqual(len(result['witnessesConsistentWithExternalAnchors']), 2 if closed else 0)

    def test_interval_can_leave_both_candidates_possible(self):
        anchors = self.interval_case(800, 900)
        self.assertEqual(len(research(self.path, static(), anchors)[
            'witnessesConsistentWithExternalAnchors']), 2)

    def test_invalid_or_empty_intervals_are_rejected(self):
        for lower, upper in [(900, 800), (-1, 0), (0, float('inf')), (float('nan'), 800),
                             (True, 800), (832, 832)]:
            anchors = self.interval_case(lower, upper)
            with self.assertRaises(ReplayError):
                research(self.path, static(), anchors)

    def test_interval_conflicts_with_known_labels_are_rejected(self):
        self.path.write_bytes(fixture([(2, block(1012, prefix(), 0))]))
        anchors = self.interval_case(0, 100)
        self.path.write_bytes(fixture([(2, block(1012, prefix(), 0))]))
        anchors['replaySha256'] = hashlib.sha256(self.path.read_bytes()).hexdigest()
        with self.assertRaises(ReplayError):
            research(self.path, static(), anchors)

    def test_repeated_encoded_word_with_disjoint_intervals_is_rejected(self):
        anchors = self.interval_case()
        from rofl_transport import Replay, iter_blocks
        with Replay(self.path, 18, extra_clock=True) as replay:
            payload = bytes(next(iter_blocks(replay.read_chunk(replay.chunks[0]), extra_clock=True)).payload)
        first = block(1012, payload, 0)
        self.path.write_bytes(fixture([(2, first + block(1012, payload, 1))]))
        other = dict(anchors['observations'][0], blockOffset=len(first), lower=859, upper=860)
        anchors['observations'].append(other)
        anchors['replaySha256'] = hashlib.sha256(self.path.read_bytes()).hexdigest()
        with self.assertRaises(ReplayError):
            research(self.path, static(), anchors)

    def test_unknown_profile_rejected_before_anchor_processing(self):
        data = bytearray(self.path.read_bytes())
        data[6] ^= 1
        self.path.write_bytes(data)
        with self.assertRaises(ReplayError):
            research(self.path, static(), self.anchors)


if __name__ == '__main__':
    unittest.main()
