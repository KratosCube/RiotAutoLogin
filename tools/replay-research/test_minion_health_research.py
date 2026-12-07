from pathlib import Path
import struct
import tempfile
import unittest

from champion_health_research import CORPUS_BYTE_LABELS
from minion_health_research import audit_records, health_fields, positive_finite_word, research
from minion_wave_research import Clock, Minion
from rofl_transport import ReplayError
from test_champion_health_research import fixture
from test_minion_credit_research import initial_position
from test_minion_identity_research import identity_fixture
from test_replay_research import block


def prefix(maximum=605, current=550):
    inverse = {plain: raw for raw, plain in CORPUS_BYTE_LABELS.items()}
    return b"\xbf\x74" + bytes(inverse[value] for value in struct.pack("<fff", maximum, 0, current))


class MinionHealthTests(unittest.TestCase):
    def test_partial_values_provide_a_deficit_and_fraction_not_damage(self):
        fields = health_fields(prefix())
        self.assertEqual(fields["maximumHpCandidate"], 605)
        self.assertEqual(fields["currentHpCandidate"], 550)
        self.assertEqual(fields["deficitCandidate"], 55)
        self.assertAlmostEqual(fields["relativeHpCandidate"], 550 / 605)
        self.assertEqual(fields["relativeHpEvidence"], "reconstructed")
        self.assertEqual(fields["fieldSemanticsEvidence"], "candidate")

    def test_fields_remain_independently_nullable(self):
        raw = prefix()
        unknown_maximum = raw[:2] + b"\x80" + raw[3:]
        self.assertNotIn(0x80, CORPUS_BYTE_LABELS)
        fields = health_fields(unknown_maximum)
        self.assertIsNone(fields["maximumHpCandidate"])
        self.assertEqual(fields["currentHpCandidate"], 550)
        self.assertIsNone(fields["relativeHpCandidate"])

    def test_equal_unknown_words_do_not_silently_assume_a_shared_full_codec(self):
        word = bytes.fromhex("f585800d")
        raw = b"\xbf\x74" + word + bytes([0xf5]) * 4 + word
        fields = health_fields(raw)
        self.assertTrue(fields["equalEncodedFields"])
        self.assertIsNone(fields["relativeHpCandidate"])
        self.assertIsNone(fields["maximumHpCandidate"])
        hypothesis = health_fields(raw, shared_codec_hypothesis=True)
        self.assertEqual(hypothesis["relativeHpCandidate"], 1)
        self.assertEqual(hypothesis["relativeHpEvidence"], "candidate")
        self.assertTrue(hypothesis["sharedUnknownByteMappingsAssumed"])
        self.assertIsNone(hypothesis["maximumHpCandidate"])
        self.assertIsNone(hypothesis["currentHpCandidate"])

    def test_equal_zero_negative_or_nonfinite_words_never_prove_full_health(self):
        labels = {value: value for value in range(256)}
        for value in (0, -1, float("nan"), float("inf")):
            word = struct.pack("<f", value)
            raw = b"\xbf\x74" + word + bytes(4) + word
            self.assertIsNone(health_fields(raw, labels, True)["relativeHpCandidate"])

    def test_known_exponent_must_bound_all_unknown_bits(self):
        self.assertTrue(positive_finite_word(b"\x80\x80\x80\x0d", {0x0d: 0x43}))
        self.assertFalse(positive_finite_word(b"\x80\x80\x80\x0d", {0x0d: 0x7f}))
        self.assertFalse(positive_finite_word(b"\x80\x80\x80\x0d", {}))

    def test_contradictory_covered_values_are_preserved_without_clamping(self):
        fields = health_fields(prefix(500, 640), shared_codec_hypothesis=True)
        self.assertEqual(fields["currentHpCandidate"], 640)
        self.assertTrue(fields["coveredFieldOrderConflict"])
        self.assertIsNone(fields["relativeHpCandidate"])
        self.assertIsNone(fields["deficitCandidate"])

    def test_duplicates_coalesce_but_conflicting_prefixes_never_select_a_winner(self):
        entity, at = 0x40000301, Clock(0, .533, 10.533)
        minion = Minion(Clock(0, .5, 10.5), None, initial=(at, (2000, 1150)))
        records = [(1, at, entity, prefix()), (1, at, entity, prefix())]
        same = audit_records(records, {entity: minion}, details=True)
        self.assertEqual(same["byContext"]["initialState"]["samples"], 1)
        self.assertEqual(same["counts"]["duplicateSupportedRecords"], 1)
        records[1] = (1, at, entity, prefix(605, 500))
        for chosen in (records, list(reversed(records))):
            report = audit_records(chosen, {entity: minion}, details=True)
            self.assertEqual(report["byContext"]["initialState"]["conflictingPrefixes"], 1)
            self.assertIsNone(report["events"][0]["fields"])

    def test_nonzero_post_end_field_is_not_rewritten_to_zero(self):
        entity, at = 0x40000301, Clock(1, 2, 12)
        minion = Minion(Clock(0, .5, 10.5), None, ends=[Clock(0, 1, 11)])
        report = audit_records([(2, at, entity, prefix())], {entity: minion}, details=True)
        self.assertEqual(report["counts"]["samplesOutsideCandidateActivityBounds"], 1)
        self.assertEqual(report["events"][0]["context"], "keyframeWithoutLivePresence")
        self.assertEqual(report["events"][0]["lifecycleContext"], "afterActivityEnd")
        self.assertEqual(report["events"][0]["fields"]["currentHpCandidate"], 550)
        self.assertEqual(len(minion.ends), 1)

    def test_changed_maximum_and_missing_spatial_tail_do_not_replace_observed_values(self):
        entity, initial, later = 0x40000301, Clock(0, .533, 10.533), Clock(1, 1, 11)
        minion = Minion(Clock(0, .5, 10.5), None, initial=(initial, (2000, 1150)),
                        snapshots=[(later, None)])
        records = [(1, initial, entity, prefix(605, 605)), (2, later, entity, prefix(675, 620))]
        report = audit_records(records, {entity: minion}, details=True)
        sample = report["events"][1]
        self.assertEqual(sample["context"], "liveKeyframe")
        self.assertFalse(sample["maximumMatchesOpeningEncoding"])
        self.assertEqual(sample["fields"]["maximumHpCandidate"], 675)
        self.assertAlmostEqual(sample["fields"]["relativeHpCandidate"], 620 / 675)

    def test_observation_budget_and_unsupported_prefixes_are_explicit(self):
        entity = 0x40000301
        minion = Minion(Clock(0, .5, 10.5), None)
        records = [(1, Clock(0, .6, 10.6), entity, b"other"),
                   (1, Clock(0, .7, 10.7), entity, prefix())]
        report = audit_records(records, {entity: minion}, limit=1)
        self.assertEqual(report["counts"]["unsupportedPrefixes"], 1)
        with self.assertRaisesRegex(ReplayError, "budget exceeded"):
            audit_records(records + [(1, Clock(0, .8, 10.8), entity, prefix())], {entity: minion}, limit=1)

    def test_normal_rofl_pipeline_exports_recorded_initial_and_keyframe_samples(self):
        entity = 0x40000301
        creation = block(identity_fixture(entity, 0x91, 5), entity=entity,
                         packet=189, clock=.5, extra=10.5)
        creation += block(prefix(605, 605) + initial_position()[14:], entity=entity,
                          packet=1012, clock=.533, extra=10.533)
        snapshot = block(identity_fixture(entity, 0x91, 5, snapshot=True), entity=entity,
                         packet=189, clock=1, extra=11)
        snapshot += block(prefix() + initial_position()[14:], entity=entity, packet=1012, clock=1, extra=11)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            path.write_bytes(fixture([(1, creation), (2, snapshot)]))
            report = research(path, details=True)
        self.assertEqual(report["byContext"]["initialState"]["bothCovered"], 1)
        self.assertEqual(report["byContext"]["liveKeyframe"]["coveredDeficitSamples"], 1)
        self.assertEqual(report["events"][1]["kindCandidate"], "melee")
        self.assertFalse(report["damageAmountsDecoded"])
        self.assertFalse(report["continuousHealthAvailable"])
        self.assertEqual(report["newByteLabelsInferred"], 0)

    def test_unverified_builds_and_fingerprints_are_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "synthetic.rofl"
            for raw in (fixture([], build="16.24.841.8428"), fixture([], fingerprint=bytes(8))):
                path.write_bytes(raw)
                with self.assertRaisesRegex(ReplayError, "exact pinned build and fingerprint"):
                    research(path)


if __name__ == "__main__":
    unittest.main()
