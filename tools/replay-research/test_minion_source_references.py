import json
from pathlib import Path
import struct
import tempfile
import unittest

from minion_credit_research import research
from minion_damage_research import (
    DamageReference, damage_reference, damage_source, end_reference_matches,
    partial_reference, source_codes, source_reference_labels,
)
from minion_source_reference_audit import FIRST_PLAYER, audit_references, source_context
from minion_wave_research import Clock, Minion, position_codec
from rofl_transport import ReplayError
from test_champion_health_research import fixture
from test_minion_credit_research import damage_fixture, initial_position
from test_minion_identity_research import identity_fixture
from test_minion_lifecycle_research import cleanup_fixture, replay_fixture
from test_replay_research import block


def reference_fixture(target, raw_source, tail=4):
    return damage_fixture(target, 0)[:-6] + raw_source + bytes(tail)


class MinionSourceReferenceTests(unittest.TestCase):
    def test_partial_reference_requires_known_canonical_bounded_bytes(self):
        labels = source_reference_labels()
        raw = bytes([source_codes()[0], source_codes()[2], 0x25])
        self.assertEqual(partial_reference(raw + b"opaque", 0, labels), (0x4000a9d1, 3))
        for payload, offset in ((raw[:-1], 0), (b"\xff" + raw, 0), (raw, -1), (raw, 4)):
            self.assertIsNone(partial_reference(payload, offset, labels))
        identity = {value: value for value in range(256)}
        for payload in (b"\x80\x00", b"\x80\x80\x80\x08", b"\x81" * 5):
            self.assertIsNone(partial_reference(payload, 0, identity))

    def test_source_field_boundary_prevents_long_reference_becoming_a_player(self):
        target = 0x40000301
        raw = bytes([source_codes()[0], source_codes()[2], 0x25])
        for tail in (0, 4, 6):
            payload = reference_fixture(target, raw, tail)
            self.assertEqual(damage_reference(payload, target), DamageReference(0x4000a9d1, 3, tail))
            self.assertIsNone(damage_source(payload, target))
            self.assertIsNone(damage_reference(payload, target + 1))
        self.assertIsNone(damage_reference(reference_fixture(target, b"\xff\x25"), target))

    def test_complete_player_references_leave_undecoded_tail_opaque(self):
        target = 0x40000301
        for slot in range(10):
            for tail in (0, 3, 4, 5, 6):
                payload = reference_fixture(target, bytes([source_codes()[slot], 0x25]), tail)
                self.assertEqual(damage_reference(payload, target), DamageReference(FIRST_PLAYER + slot, 2, tail))
        payload = damage_fixture(target, 0)
        self.assertEqual(damage_reference(payload, target).reference_bytes, 2)
        self.assertIsNone(damage_reference(payload[:-6], target))

    def test_end_suffix_checks_all_bytes_but_is_not_standalone_attribution(self):
        payload = bytes(7) + b"\xf6\x39\xeb"
        self.assertTrue(end_reference_matches(payload, 0x4000a9d1))
        self.assertFalse(end_reference_matches(payload, 0x4000a9d2))
        self.assertFalse(end_reference_matches(payload, 0x5000a9d1))
        self.assertFalse(end_reference_matches(b"\xeb", 0x4000a9d1))
        # A player-like suffix is not proof of a player source. The separate
        # damage field must identify the complete source before this check.
        self.assertTrue(end_reference_matches(payload, FIRST_PLAYER + 2))

    def test_source_context_preserves_late_hits_without_backdating_creation(self):
        actor = 0x4000a9d1
        source = Minion(Clock(0, .1, 10.1), None, ends=[Clock(0, .7, 10.7)],
                        cleanups=[Clock(1, 4.708, 14.708)])
        minions, teams = {actor: source}, {actor: 200}
        player_teams = [100] * 5 + [200] * 5
        for at, expected in (
                (Clock(0, 0, 10), ("unknown", None, None)),
                (Clock(0, .2, 10.2), ("laneMinion", 200, "withinCandidateLifetime")),
                (Clock(0, .7, 10.7), ("laneMinion", 200, "atActivityEnd")),
                (Clock(0, 1, 11), ("laneMinion", 200, "afterActivityEnd")),
                (Clock(1, 4.708, 14.708), ("laneMinion", 200, "atObjectCleanup")),
                (Clock(2, 5, 15), ("laneMinion", 200, "afterObjectCleanup"))):
            self.assertEqual(source_context(actor, at, minions, teams, player_teams), expected)

    def test_unread_or_conflicting_same_frame_sources_block_attribution(self):
        target, at = 0x40000301, Clock(0, 1, 11)
        minion = Minion(Clock(0, .1, 10.1), None, ends=[at], cleanups=[Clock(1, 5.008, 15.008)])
        key = target, at
        refs = {key: [DamageReference(FIRST_PLAYER + 8, 2, 0)]}
        ends = {key: bytes(11) + b"\xa5\xeb"}
        args = ({target: minion}, refs, ends, {target: 100}, [100] * 5 + [200] * 5, [10] * 10, {})
        self.assertEqual(audit_references(*args)["playerSourceCandidates"], 1)
        blocked = audit_references(*args, unsupported_frames={key})
        self.assertEqual(blocked["playerSourceCandidates"], 0)
        self.assertEqual(blocked["counts"]["unknownReferenceContext"], 1)
        refs[key].append(DamageReference(FIRST_PLAYER + 9, 2, 0))
        self.assertEqual(audit_references(*args)["counts"]["multipleSourceReferences"], 1)

    def test_rofl_pipeline_keeps_minion_source_after_its_own_end_out_of_player_cs(self):
        actor, target = 0x4000a9d1, 0x40000301
        start = b""
        inverse = bytes(position_codec().index(value) for value in range(256))
        red_position = (bytes(47) + struct.pack("<4f", 13750, 12750, 1, 0)).translate(inverse)
        for entity, position in ((actor, red_position), (target, initial_position())):
            start += block(identity_fixture(entity, 0x91, 5), entity=entity,
                           packet=189, clock=.1, extra=10.1)
            start += block(position, entity=entity, packet=1012, clock=.133, extra=10.133)
        start += block(b"opaque", entity=actor, packet=1197, clock=.7, extra=10.7)
        raw_source = bytes([source_codes()[0], source_codes()[2], 0x25])
        start += block(reference_fixture(target, raw_source), entity=target, packet=530, clock=1, extra=11)
        start += block(bytes(7) + b"\xf6\x39\xeb", entity=target, packet=1197, clock=1, extra=11)
        cleanup = block(cleanup_fixture(actor), entity=actor, packet=117, clock=4.708, extra=14.708)
        cleanup += block(cleanup_fixture(target), entity=target, packet=117, clock=5.008, extra=15.008)
        raw = replay_fixture([(1, start), (1, cleanup)])
        length = struct.unpack("<I", raw[-4:])[0]
        meta = json.loads(raw[-4 - length:-4])
        roster = json.loads(meta["statsJson"])
        for player in roster:
            player["MINIONS_KILLED"] = 0
        meta["statsJson"] = json.dumps(roster)
        encoded = json.dumps(meta).encode()
        raw = raw[:-4 - length] + encoded + struct.pack("<I", len(encoded))
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(raw)
            report = research(path, details=True, source_references=True)
        self.assertEqual(report["supportedSourceCandidates"], 0)
        audit = report["sourceReferenceAudit"]
        self.assertEqual(audit["playerSourceCandidates"], 0)
        self.assertEqual(audit["counts"]["laneMinionEndSourceCandidates"], 1)
        self.assertEqual(audit["counts"]["minionEndSourcesAfterOwnActivityEnd"], 1)
        event, = (event for event in audit["events"] if event["sourceKindCandidate"] == "laneMinion")
        self.assertEqual(event["lastHitEvidence"], "unknown")
        self.assertIsNone(event["sourcePlayerCandidate"])
        self.assertEqual(len(audit["minionSourceObservations"]), 1)

    def test_new_build_or_fingerprint_never_reuses_source_profile_automatically(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            for raw in (fixture([], build="16.24.841.8428"), fixture([], fingerprint=bytes(8))):
                path.write_bytes(raw)
                with self.assertRaisesRegex(ReplayError, "exact pinned build and fingerprint"):
                    research(path, source_references=True)


if __name__ == "__main__":
    unittest.main()
