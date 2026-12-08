from pathlib import Path
import tempfile
import unittest

from minion_identity_research import canonical_varint
from minion_wave_research import Clock, Minion
from rofl_transport import ReplayError
from test_champion_health_research import fixture
from test_minion_credit_research import initial_position
from test_minion_identity_research import identity_fixture
from test_replay_research import block
from unit_reference_research import (
    DISCOVERY_REFERENCE_LABELS, REFERENCE_LABELS, audit_records, research, unit_reference,
)


def reference_fixture(entity, words=bytes(20), header=0x70):
    inverse = {plain: raw for raw, plain in REFERENCE_LABELS.items()}
    raw = bytes(inverse[value] for value in canonical_varint(entity & 0x3fffffff))
    return bytes([header]) + raw + words


class UnitReferenceTests(unittest.TestCase):
    def test_two_and_three_byte_ids_decode_without_using_the_envelope(self):
        for entity in (0x40000151, 0x4000015a, 0x4000a9d1, 0x40012345):
            for header in range(0x70, 0x78):
                result = unit_reference(reference_fixture(entity, header=header))
                self.assertEqual(result.entity, entity)
                self.assertEqual(result.reference_bytes, len(canonical_varint(entity & 0x3fffffff)))

    def test_trailing_words_are_opaque_even_when_they_look_numeric(self):
        words = bytes.fromhex("95827258fdfdfdfdfdfdfdfdd51ffdfdd51ffdfd")
        result = unit_reference(reference_fixture(0x40000151, words))
        self.assertEqual(result.opaque_words, tuple(words[i:i + 4] for i in range(0, 20, 4)))

    def test_unknown_symbols_are_not_filled_by_envelope_or_permutation(self):
        plain = next(value for raw, value in REFERENCE_LABELS.items()
                     if raw not in DISCOVERY_REFERENCE_LABELS and 0 < value < 128)
        payload = reference_fixture(0x40000000 | plain << 7 | 0x51)
        self.assertIsNone(unit_reference(payload, DISCOVERY_REFERENCE_LABELS))
        self.assertIsNotNone(unit_reference(payload))
        self.assertEqual(len(REFERENCE_LABELS), 255)
        self.assertEqual(len(set(REFERENCE_LABELS.values())), 255)
        self.assertNotIn(0, REFERENCE_LABELS.values())

    def test_shape_bounds_and_canonical_reference_are_required(self):
        payload = reference_fixture(0x40000151)
        for damaged in (payload[:-1], payload + b"\x00", b"\x78" + payload[1:],
                        payload[:1] + b"\x00\x80" + payload[3:]):
            self.assertIsNone(unit_reference(damaged))
        identity = {value: value for value in range(256)}
        for raw in (b"\x81\x00", b"\x80\x80\x00", b"\x80\x80\x80\x08"):
            self.assertIsNone(unit_reference(b"\x70" + raw + bytes(20), identity))

    def test_envelope_conflict_remains_unresolved(self):
        at = Clock(0, 1, 11)
        report = audit_records([(1, at, 0x40000151, reference_fixture(0x40000152))], {}, details=True)
        self.assertEqual(report["counts"]["envelopeConflicts"], 1)
        self.assertEqual(report["counts"].get("identityMatches", 0), 0)
        self.assertEqual(report["events"], [])

    def test_notice_after_activity_end_is_not_a_respawn_or_health_value(self):
        entity = 0x40000301
        end = Clock(0, 1, 11)
        minion = Minion(Clock(0, .1, 10.1), None, ends=[end])
        report = audit_records([(1, Clock(0, 1.1, 11.1), entity, reference_fixture(entity))], {entity: minion})
        self.assertEqual(report["counts"]["minionNoticesAfterActivityEnd"], 1)
        self.assertEqual(minion.ends, [end])
        self.assertEqual(report["decodedNumericFields"], [])

    def test_normal_rofl_pipeline_joins_keyframe_identity_and_minion_presence(self):
        entity = 0x40000301
        creation = block(identity_fixture(entity, 0x91, 5), entity=entity,
                         packet=189, clock=.5, extra=10.5)
        creation += block(initial_position(), entity=entity, packet=1012, clock=.533, extra=10.533)
        notice = block(reference_fixture(entity), entity=entity, packet=933, clock=.6, extra=10.6)
        snapshot = block(identity_fixture(entity, 0x91, 5, snapshot=True), entity=entity,
                         packet=189, clock=1, extra=11)
        snapshot += block(reference_fixture(entity), entity=entity, packet=933, clock=1, extra=11)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(fixture([(1, creation + notice), (2, snapshot)]))
            report = research(path, details=True)
        self.assertEqual(report["counts"]["identityMatches"], 2)
        self.assertEqual(report["counts"]["minionKeyframePresenceMatches"], 1)
        self.assertEqual(report["minionsWithGameplayNotice"], 1)
        self.assertAlmostEqual(report["firstNoticeDelaySecondsRange"][0], .1, places=5)
        self.assertEqual([event["unit"] for event in report["events"]], [1, 1])

    def test_missing_notice_or_missing_presence_remains_a_gap(self):
        entity = 0x40000301
        minion = Minion(Clock(0, .1, 10.1), None)
        report = audit_records([(2, Clock(1, 1, 11), entity, reference_fixture(entity))], {entity: minion})
        self.assertEqual(report["counts"]["minionKeyframeWithout189Presence"], 1)
        self.assertEqual(report["minionsWithoutGameplayNotice"], 1)
        self.assertIsNone(report["firstNoticeDelaySecondsRange"])

    def test_dead_object_snapshot_requires_both_recorded_lifecycle_bounds(self):
        entity = 0x40000301
        at = Clock(1, 2, 12)
        minion = Minion(Clock(0, .1, 10.1), None, ends=[Clock(0, 1, 11)],
                        cleanups=[Clock(2, 5.008, 15.008)], object_snapshots=[at])
        records = [(2, at, entity, reference_fixture(entity)),
                   (2, Clock(3, 6, 16), entity, reference_fixture(entity))]
        report = audit_records(records, {entity: minion})
        self.assertEqual(report["counts"]["minionKeyframesAtOrAfterEndBeforeCleanup"], 1)
        self.assertEqual(report["counts"]["minionKeyframesWithoutExplainedLifecycleContext"], 1)
        self.assertEqual(report["counts"]["minionKeyframe117IdentityMatches"], 1)
        self.assertEqual(report["endedKeyframeDelaySecondsRange"], [1, 1])
        minion.cleanups.clear()
        report = audit_records(records[:1], {entity: minion})
        self.assertEqual(report["counts"]["minionKeyframesWithoutExplainedLifecycleContext"], 1)

    def test_other_builds_and_fingerprints_are_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            for raw in (fixture([], build="16.24.841.8428"), fixture([], fingerprint=bytes(8))):
                path.write_bytes(raw)
                with self.assertRaisesRegex(ReplayError, "exact pinned build and fingerprint"):
                    research(path)

    def test_equal_extra_clock_uses_recorded_order_without_clamping_timestamps(self):
        entity = 0x40000301
        end = Clock(1, 60.00025, 85)
        at = Clock(2, 60, 85)
        minion = Minion(Clock(0, 1, 26), None, ends=[end],
                        cleanups=[Clock(3, 64.00825, 89.008)])
        report = audit_records([(2, at, entity, reference_fixture(entity))], {entity: minion})
        self.assertEqual(report["counts"]["minionKeyframesAtOrAfterEndBeforeCleanup"], 1)
        self.assertEqual(report["counts"]["minionKeyframesResolvedByRecordedClockOrder"], 1)
        self.assertLess(report["endedKeyframeDelaySecondsRange"][0], 0)
        self.assertEqual(end.time, 60.00025)


if __name__ == "__main__":
    unittest.main()
