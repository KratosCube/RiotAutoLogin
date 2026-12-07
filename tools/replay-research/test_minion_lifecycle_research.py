import json
from pathlib import Path
import struct
import tempfile
import unittest

from lane_state_research import Trace, active_at, validate
from minion_identity_research import canonical_varint
from minion_lifecycle_research import (
    CLEANUP_ID_LABELS, clock_before, corroborating_cleanup, matches_cleanup_reference,
)
from minion_wave_research import Clock, audit
from test_champion_health_research import fixture
from test_minion_identity_research import identity_fixture
from test_replay_research import block


def cleanup_fixture(entity, header=0xf8):
    inverse = {plain: raw for raw, plain in CLEANUP_ID_LABELS.items()}
    return bytes([header]) + bytes(inverse[value] for value in canonical_varint(entity & 0x3fffffff))


def replay_fixture(chunks):
    raw = fixture(chunks)
    length = struct.unpack("<I", raw[-4:])[0]
    meta = json.loads(raw[-4 - length:-4])
    meta["gameLength"] = 10000
    encoded = json.dumps(meta).encode()
    return raw[:-4 - length] + encoded + struct.pack("<I", len(encoded))


class MinionLifecycleTests(unittest.TestCase):
    def test_cleanup_reference_requires_exact_id_and_complete_body(self):
        entity = 0x40000301
        payload = cleanup_fixture(entity)
        self.assertTrue(matches_cleanup_reference(payload, entity))
        self.assertFalse(matches_cleanup_reference(payload, entity + 1))
        self.assertFalse(matches_cleanup_reference(payload[:-1], entity))
        self.assertFalse(matches_cleanup_reference(payload + b"\x00", entity))
        self.assertFalse(matches_cleanup_reference(cleanup_fixture(entity, 0), entity))
        labels = dict(CLEANUP_ID_LABELS)
        del labels[payload[1]]
        self.assertFalse(matches_cleanup_reference(payload, entity, labels))
        self.assertEqual(len(CLEANUP_ID_LABELS), len(set(CLEANUP_ID_LABELS.values())))

    def test_pair_requires_both_observed_clocks_and_unique_signals(self):
        end = Clock(1, 1, 20)
        cleanup = Clock(3, 5.008, 24.008)
        self.assertEqual(corroborating_cleanup([end], [cleanup]), cleanup)
        for ends, cleanups in (
                ([], [cleanup]), ([end], []), ([end, end], [cleanup]),
                ([end], [cleanup, cleanup]), ([end], [Clock(3, 5.008, 25)]),
                ([end], [Clock(3, 8, 24.008)])):
            self.assertIsNone(corroborating_cleanup(ends, cleanups))

    def test_same_extra_clock_uses_source_order_without_rewriting_playback_time(self):
        end = Clock(1, 60.00025, 85)
        snapshot = Clock(2, 60, 85)
        self.assertTrue(clock_before(end, snapshot))
        self.assertFalse(clock_before(snapshot, end))
        trace = Trace(100, "mid", 1, 1, end.time, [], [], [],
                      start_clock=Clock(0, 1, 26), end_clock=end)
        self.assertTrue(active_at(trace, 60))
        self.assertFalse(active_at(trace, 60, snapshot))
        self.assertEqual(end.time, 60.00025)
        self.assertTrue(clock_before(Clock(2, 59, 84), end))

    def test_reference_count_uses_recorded_frame_clock_at_death_boundary(self):
        end = Clock(1, 60.00025, 85)
        ended = Trace(100, "mid", 1, 1, end.time, [59], [(3000, 3000)], [],
                      start_clock=Clock(0, 1, 26), end_clock=end)
        alive = Trace(100, "mid", 1, 1, float("inf"), [59], [(3000, 3000)],
                      [{"time": 60, "chunk": 2, "extraClock": 85, "position": (3000, 3000)}])
        report = validate([ended, alive], [3])["byMaxObservationAgeSeconds"]["3"]
        self.assertEqual(report["exactGroupCountMatches"], 6)
        self.assertEqual(report["groupCountComparisons"], 6)

    def test_packet_187_origin_is_reported_without_inventing_a_wave_creation(self):
        entity = 0x40000301
        other_creation = block(b"\x00", entity=entity, packet=187, clock=1, extra=20)
        presence = block(identity_fixture(entity, 0x91, 5, snapshot=True), entity=entity,
                         packet=189, clock=2, extra=21)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(replay_fixture([(1, other_creation), (2, presence)]))
            report = audit(path)
            self.assertEqual(report["creationRecords"], 0)
            self.assertEqual(report["audit"]["snapshotsWithOtherObjectCreation"], 1)
            self.assertEqual(report["reconstructedSpawnWaves"], 0)

    def test_keyframe_117_is_object_serialization_and_cannot_close_lifecycle(self):
        entity = 0x40000301
        creation = block(identity_fixture(entity, 0x91, 5), entity=entity,
                         packet=189, clock=1, extra=20)
        death = block(b"opaque", entity=entity, packet=1197, clock=2, extra=21)
        cleanup = block(cleanup_fixture(entity), entity=entity, packet=117, clock=6.008, extra=25.008)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(replay_fixture([(1, creation + death), (2, cleanup)]))
            report = audit(path, details=True)
            self.assertEqual(report["minions"][0]["lifecycle"]["status"], "endCandidate")
            self.assertEqual(report["audit"].get("corroboratedActivityEnds", 0), 0)
            path.write_bytes(replay_fixture([(1, creation + death), (1, cleanup)]))
            report = audit(path, details=True)
            self.assertEqual(report["minions"][0]["lifecycle"]["status"], "corroboratedEnd")
            self.assertEqual(report["audit"]["corroboratedActivityEnds"], 1)
            self.assertEqual(report["minions"][0]["lifecycle"]["endCause"], "unknown")


if __name__ == "__main__":
    unittest.main()
