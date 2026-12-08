from pathlib import Path
import struct
import tempfile
import unittest

from packet309_clock_research import audit_records, health_frame_patterns, packet_clock, probe_records, research
from rofl_transport import ReplayError
from test_champion_health_research import fixture
from test_replay_research import block
from test_minion_credit_research import initial_position
from test_minion_health_research import prefix as health_prefix
from test_minion_identity_research import identity_fixture


def header(value):
    return b"\x88\x18" + bytes((byte + 0x7e) & 255 for byte in struct.pack("<f", value))


class Packet309ClockTests(unittest.TestCase):
    def test_literal_clock_and_opaque_remainder(self):
        raw = bytes.fromhex("88187e7efebd")
        self.assertEqual(packet_clock(raw), 1)
        self.assertEqual(packet_clock(raw + bytes(range(255))), 1)
        self.assertIsNone(packet_clock(raw[:5]))

    def test_unknown_discriminator_or_nonfinite_clock_is_unparsed(self):
        for raw in (b"\x89" + header(1)[1:], b"\x88\x1c" + header(1)[2:],
                    header(float("inf")), header(float("nan"))):
            self.assertIsNone(packet_clock(raw))

    def test_bit_identity_preserves_signed_zero_and_one_ulp_conflicts(self):
        next_float = struct.unpack("<f", struct.pack("<I", 0x3f800001))[0]
        records = [(1, 2, 309, 1, header(1)),
                   (1, 2, 309, next_float, header(1)),
                   (1, 2, 309, 0.0, header(-0.0)),
                   (1, 2, 309, -0.0, header(-0.0))]
        report = audit_records(records)
        self.assertEqual(report["counts"], {"observed": 4, "matched": 2, "unparsed": 0, "clockConflicts": 2})

    def test_keyframes_other_channels_and_other_families_are_excluded(self):
        records = [(2, 2, 309, 1, header(1)), (1, 1, 309, 1, header(1)),
                   (1, 2, 96, 1, header(1)), (1, 2, 309, 1, b"short")]
        report = audit_records(records)
        self.assertEqual(report["counts"]["observed"], 1)
        self.assertEqual(report["counts"]["unparsed"], 1)
        self.assertEqual(report["matchedClockByteValues"], 0)
        self.assertFalse(report["bodyDecoded"])
        self.assertFalse(report["healthDecoded"])

    def test_only_matched_clocks_contribute_observed_codec_bytes(self):
        report = audit_records([(1, 2, 309, 1, header(1)), (1, 2, 309, 2, header(3))])
        self.assertEqual(report["matchedClockByteValues"], 3)
        self.assertEqual(report["counts"]["clockConflicts"], 1)

    def test_normal_rofl_pipeline_keeps_internal_and_playback_clocks_separate(self):
        gameplay = block(header(30), entity=0, packet=309, channel=2, clock=.5, extra=30)
        gameplay += block(header(31), entity=0, packet=309, channel=2, clock=.6, extra=32)
        keyframe = block(header(30), entity=0, packet=309, channel=2, clock=0, extra=30)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(fixture([(2, keyframe), (1, gameplay)]))
            report = research(path)
        self.assertEqual(report["counts"]["observed"], 2)
        self.assertEqual(report["counts"]["matched"], 1)
        self.assertEqual(report["counts"]["clockConflicts"], 1)
        self.assertEqual(report["clockKind"], "transportExtraClock")

    def test_unverified_builds_and_fingerprints_are_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            for raw in (fixture([], build="16.24.841.8428"), fixture([], fingerprint=bytes(8))):
                path.write_bytes(raw)
                with self.assertRaisesRegex(ReplayError, "exact pinned build and fingerprint"):
                    research(path)

    def test_probe_keeps_strict_and_extra_clock_only_contexts_separate(self):
        frames = {(1, 4, 10, 20): ({b"abcd"}, set())}
        records = [(1, 4, 10, 20, 1, 530, b"xabcd"),
                   (1, 5, 10.1, 20, 2, 309, b"abcd"),
                   (1, 4, 10, 21, 1, 530, b"abcd"),
                   (1, 4, 10, 20, 1, 1012, b"abcd"),
                   (2, 4, 10, 20, 1, 530, b"abcd")]
        report = probe_records(records, frames, 1)
        self.assertEqual(report["counts"]["recordsSearched"], 2)
        for context in ("sameChunkBothClocks", "sameExtraClockOnly"):
            self.assertEqual(report["contexts"][context]["recordsSearched"], 1)
            self.assertEqual(report["contexts"][context]["recordsWithCoincidences"], 1)
        self.assertFalse(report["healthSemanticsEstablished"])

    def test_probe_never_uses_equal_word_hypotheses_as_absolute_health_labels(self):
        report = {"events": [{"context": "initialState", "chunk": 1, "time": 1, "extraClock": 2,
                              "fields": {"maximumHpCandidate": None, "currentHpCandidate": None,
                                         "relativeHpCandidate": 1}}]}
        frames, anchors = health_frame_patterns(report)
        self.assertEqual((frames, anchors), ({}, 0))
        report["events"][0]["fields"]["maximumHpCandidate"] = 605
        frames, anchors = health_frame_patterns(report)
        self.assertEqual(anchors, 1)
        with self.assertRaisesRegex(ReplayError, "pattern budget"):
            health_frame_patterns(report, limit=1)

    def test_probe_positive_byte_coincidence_is_not_a_gameplay_hp_decoder(self):
        entity = 0x40000301
        birth = block(identity_fixture(entity, 0x91, 5), entity=entity,
                      packet=189, clock=.5, extra=10.5)
        birth += block(health_prefix(605, 605) + initial_position()[14:], entity=entity,
                       packet=1012, clock=.533, extra=10.533)
        birth += block(b"other" + health_prefix(605, 605)[2:6], entity=0,
                       packet=999, clock=.533, extra=10.533)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(fixture([(1, birth)]))
            report = research(path, probe_health=True)
        probe = report["healthWordProbe"]
        self.assertEqual(probe["candidateStateAnchors"], 1)
        self.assertEqual(probe["coincidences"][0]["packet"], 999)
        self.assertFalse(probe["unitAssociationEstablished"])
        self.assertFalse(report["healthDecoded"])


if __name__ == "__main__":
    unittest.main()
