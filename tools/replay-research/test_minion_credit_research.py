import json
from pathlib import Path
import struct
import tempfile
import unittest

from minion_credit_research import credit_candidate, research
from minion_damage_research import TARGET_ID_LABELS, damage_source, end_source_candidate, source_codes
from minion_identity_research import canonical_varint
from minion_wave_research import Clock, Minion, position_codec
from test_champion_health_research import fixture
from test_minion_identity_research import identity_fixture
from test_minion_lifecycle_research import cleanup_fixture
from test_replay_research import block


def damage_fixture(target, source, offset=8):
    inverse = {plain: raw for raw, plain in TARGET_ID_LABELS.items()}
    encoded = bytes(inverse[value] for value in canonical_varint(target & 0x3fffffff))
    return bytes(offset) + encoded + bytes([0x51, source_codes()[source], 0x25]) + bytes(4)


def initial_position():
    inverse = bytes(position_codec().index(value) for value in range(256))
    return (bytes(47) + struct.pack("<4f", 2000, 1150, 1, 0)).translate(inverse)


class MinionCreditTests(unittest.TestCase):
    def test_target_identity_bounds_source_field_and_preserves_partial_unknowns(self):
        for target in (0x40000301, 0x40012345):
            for offset in (8, 9):
                for source in range(10):
                    payload = damage_fixture(target, source, offset)
                    self.assertEqual(damage_source(payload, target), source)
                    self.assertIsNone(damage_source(payload, target + 1))
        payload = damage_fixture(0x40000301, 8)
        labels = dict(TARGET_ID_LABELS)
        del labels[payload[8]]
        self.assertIsNone(damage_source(payload, 0x40000301, labels))
        self.assertIsNone(damage_source(payload[:-2], 0x40000301))
        self.assertIsNone(damage_source(payload + b"\x00\x00", 0x40000301))

    def test_unknown_and_longer_source_cannot_alias_ninth_champion(self):
        payload = damage_fixture(0x40000301, 8)
        self.assertEqual(payload[-6], 0xcd)
        unknown = payload[:-6] + b"\x3b" + payload[-5:]
        longer = payload[:-6] + b"\x16" + payload[-6:]
        self.assertIsNone(damage_source(unknown, 0x40000301))
        self.assertIsNone(damage_source(longer, 0x40000301))
        self.assertIsNone(end_source_candidate(bytes(8) + b"\xa5\xeb"))
        self.assertEqual(end_source_candidate(bytes(11) + b"\xa5\xeb"), 8)

    def test_credit_requires_agreement_team_and_corroborated_end(self):
        minion = Minion(Clock(0, 0, 10), None, ends=[Clock(1, 1, 11)],
                        cleanups=[Clock(2, 5.008, 15.008)])
        teams = [100] * 5 + [200] * 5
        self.assertEqual(credit_candidate(minion, 8, {8}, 100, teams),
                         (8, "corroboratedSourceCandidate"))
        for candidate, sources, target, reason in (
                (None, {8}, 100, "unknownEndSource"), (8, set(), 100, "noSupportedDamageSource"),
                (8, {9}, 100, "conflictingDamageSource"), (8, {8, 9}, 100, "multipleDamageSources"),
                (8, {8}, None, "unknownTargetTeam"), (8, {8}, 200, "sameTeamEndSource")):
            self.assertEqual(credit_candidate(minion, candidate, sources, target, teams), (None, reason))
        minion.cleanups.clear()
        self.assertEqual(credit_candidate(minion, 8, {8}, 100, teams), (None, "uncorroboratedEnd"))

    def test_simultaneous_victims_join_by_identity_and_clocks(self):
        entity_a, entity_b = 0x40000301, 0x40000302
        start = b""
        finish = b""
        cleanup = b""
        for entity, source, killer in ((entity_a, 8, 0xa5), (entity_b, 9, 0x25)):
            start += block(identity_fixture(entity, 0x91, 5), entity=entity,
                           packet=189, clock=0.5, extra=10)
            start += block(initial_position(), entity=entity, packet=1012, clock=0.533, extra=10.033)
            finish += block(damage_fixture(entity, source), entity=entity, packet=530, clock=1, extra=11)
            finish += block(bytes(11) + bytes([killer, 0xeb]), entity=entity, packet=1197, clock=1, extra=11)
            cleanup += block(cleanup_fixture(entity), entity=entity, packet=117, clock=5.008, extra=15.008)
        raw = fixture([(1, start + finish), (1, cleanup)])
        meta_length = struct.unpack("<I", raw[-4:])[0]
        meta = json.loads(raw[-4 - meta_length:-4])
        roster = json.loads(meta["statsJson"])
        for index, player in enumerate(roster):
            player["MINIONS_KILLED"] = int(index >= 8)
        meta["statsJson"] = json.dumps(roster)
        meta["gameLength"] = 10000
        encoded = json.dumps(meta).encode()
        raw = raw[:-4 - meta_length] + encoded + struct.pack("<I", len(encoded))
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(raw)
            report = research(path, details=True)
            original = block(damage_fixture(entity_b, 9), entity=entity_b,
                             packet=530, clock=1, extra=11)
            changed = block(damage_fixture(entity_b, 9), entity=entity_b,
                            packet=530, clock=1, extra=12)
            self.assertEqual(raw.count(original), 1)
            path.write_bytes(raw.replace(original, changed))
            different_clock = research(path, details=True)
        self.assertEqual(report["supportedSourceCandidates"], 2)
        self.assertEqual(report["counts"]["supportedCandidatesInSimultaneousEndGroups"], 2)
        self.assertEqual([row["playerCandidate"] for row in report["events"]], [9, 10])
        self.assertEqual(different_clock["supportedSourceCandidates"], 1)
        self.assertEqual(different_clock["counts"]["noSupportedDamageSource"], 1)


if __name__ == "__main__":
    unittest.main()
