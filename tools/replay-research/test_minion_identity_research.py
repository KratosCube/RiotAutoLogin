import unittest
from pathlib import Path
import tempfile

from minion_identity_research import ID_BYTE_LABELS, canonical_varint, identify
from minion_type_validation import composition_evidence
from minion_wave_research import audit
from rofl_transport import ReplayError
from test_champion_health_research import fixture
from test_replay_research import block


def identity_fixture(entity, marker, offset, snapshot=False):
    inverse = {value: raw for raw, value in ID_BYTE_LABELS.items()}
    encoded = bytes(inverse[value] for value in canonical_varint(entity & 0x3fffffff))
    payload = b"\x16" * 4 + b"\x35" + b"\x16" * (offset - 5) + encoded + bytes([marker])
    # Padding is synthetic and deliberately has no assigned ID label.
    return payload + b"\x16" * ((11 if snapshot else 15) - len(payload))


class MinionIdentityTests(unittest.TestCase):
    def test_requires_matching_canonical_id_before_reading_type(self):
        for offset in (5, 6):
            for marker, kind in ((0x91, "melee"), (0xd1, "ranged"),
                                 (0x5a, "siege"), (0x1a, "super")):
                payload = identity_fixture(0x40000301, marker, offset)
                identity = identify(payload, 0x40000301)
                self.assertEqual((identity.id_offset, identity.kind_candidate), (offset, kind))
                self.assertIsNone(identify(payload, 0x40000302))
                self.assertIsNone(identify(payload, 0x50000301))

    def test_snapshot_offset_missing_labels_and_unknown_marker(self):
        payload = identity_fixture(0x40000301, 0x16, 5, snapshot=True)
        identity = identify(payload, 0x40000301, snapshot=True)
        self.assertEqual(identity.marker, 0x16)
        self.assertIsNone(identity.kind_candidate)
        labels = dict(ID_BYTE_LABELS)
        del labels[payload[5]]
        self.assertIsNone(identify(payload, 0x40000301, snapshot=True, labels=labels))
        self.assertIsNone(identify(payload[:7], 0x40000301, snapshot=True))
        self.assertIsNone(identify(identity_fixture(0x40000301, 0x91, 6),
                                   0x40000301, snapshot=True))

    def test_id_codec_is_partial_and_bijective(self):
        self.assertEqual(len(ID_BYTE_LABELS), 231)
        self.assertEqual(len(set(ID_BYTE_LABELS.values())), 231)
        self.assertEqual(canonical_varint(128), b"\x80\x01")

    def test_multiple_possible_id_offsets_remain_unknown(self):
        inverse = {value: raw for raw, value in ID_BYTE_LABELS.items()}
        encoded = bytes([inverse[1]])
        payload = b"\x16" * 4 + b"\x35" + encoded * 2 + b"\x91" + b"\x16" * 7
        self.assertIsNone(identify(payload, 0x40000001))

    def test_inhibitor_context_requires_prior_opposing_team_event(self):
        report = {"minions": [
            {"kindCandidate": "super", "reconstructedWave": 2, "team": 100,
             "laneOfOrigin": "mid", "creation": {"time": 20}},
        ]}
        before = composition_evidence(report, [(19, 200)])
        same_team = composition_evidence(report, [(19, 100)])
        future = composition_evidence(report, [(21, 200)])
        same_time = composition_evidence(report, [(20, 200)])
        self.assertEqual(before["superCandidateContext"],
                         {"withPriorEnemyInhibitorDestruction": 1})
        for result in (same_team, future, same_time):
            self.assertEqual(result["superCandidateContext"],
                             {"withoutPriorEnemyInhibitorDestruction": 1})

    def test_conflicting_snapshot_withholds_type_in_normal_export(self):
        entity = 0x40000301
        creation = block(identity_fixture(entity, 0x91, 5), entity=entity,
                         packet=189, clock=0.5, extra=10)
        snapshot = block(identity_fixture(entity, 0xd1, 5, snapshot=True), entity=entity,
                         packet=189, clock=1, extra=11)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(fixture([(1, creation), (2, snapshot)]))
            report = audit(path, details=True)
            self.assertEqual(report["audit"]["snapshotKindConflictsCreation"], 1)
            self.assertEqual(report["candidateKindCounts"], {"unknown": 1})
            self.assertIsNone(report["minions"][0]["kindCandidate"])
            self.assertEqual(report["minions"][0]["kindEvidence"], "unknown")
            path.write_bytes(fixture([(1, creation)], build="16.24.0.0"))
            with self.assertRaises(ReplayError):
                audit(path)


if __name__ == "__main__":
    unittest.main()
