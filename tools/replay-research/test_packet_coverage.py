"""Synthetic catalog checks; no private replay or semantic ground truth."""
from dataclasses import replace
import json
from pathlib import Path
import struct
import tempfile
import unittest

from packet_catalog import DOCUMENTED_FAMILIES, documentation
from packet_coverage import coverage
from rofl_transport import Limits, ReplayError
from test_champion_health_research import fixture
from test_replay_research import block


class PacketCatalogTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.path = Path(directory.name) / "private-match-name.rofl"

    def report(self, chunks, **options):
        self.path.write_bytes(fixture(chunks))
        return coverage([self.path], **options)

    def test_exact_lengths_counts_and_envelope_buckets_not_unit_classes(self):
        body = (block(b"abc", packet=933, entity=0, extra=5)
                + block(b"abcd", packet=933, entity=0x40000151, extra=6)
                + block(b"abc", packet=933, entity=0x40000999, extra=7))
        report = self.report([(1, body)], include_catalog=True)
        row, = report["catalog"]
        self.assertEqual(row["records"], 3)
        self.assertEqual((row["payloadBytes"], row["minimumLength"], row["maximumLength"]), (10, 3, 4))
        self.assertEqual(row["lengthHistogram"], [{"length": 3, "records": 2}, {"length": 4, "records": 1}])
        self.assertEqual(row["ownerClasses"], {"zero": 1, "championRange": 1, "other": 1})
        # All three payloads are unsupported by the identity decoder. Family
        # documentation membership must not label any of them as valid identities.
        self.assertEqual(row["documentation"]["validationStatus"], "documentedSubset")
        self.assertFalse(row["documentation"]["observedRecordsValidated"])

    def test_keyframes_and_channels_do_not_inflate_gameplay_coverage(self):
        report = self.report([
            (2, block(b"snapshot", packet=933, extra=4)),
            (1, block(b"state", packet=309, channel=2, extra=5)
             + block(b"other-channel", packet=309, channel=1, extra=5)),
        ], include_catalog=True, include_keyframes=True)
        self.assertEqual((report["gameplayBlocks"], report["distinctGameplayFamilies"],
                          report["documentedGameplayFamilies"], report["percentOfGameplayFamilies"]), (2, 2, 1, 50))
        self.assertEqual(report["keyframeBlocks"], 1)
        self.assertEqual(report["keyframeCatalog"][0]["packet"], 933)
        self.assertEqual([row["channel"] for row in report["catalog"]], [1, 2])
        self.assertEqual(report["catalog"][0]["documentation"]["validationStatus"], "undocumented")

    def test_empty_gameplay_and_keyframes_only_option(self):
        report = self.report([(2, block(b"x", packet=189, extra=4))], include_keyframes=True)
        self.assertEqual(report["keyframeBlocks"], 1)
        self.assertEqual(report["gameplayBlocks"], 0)
        self.assertIsNone(report["percentOfGameplayFamilies"])
        self.assertNotIn("catalog", report)

    def test_multifile_aggregation_accepts_generator_without_exporting_names(self):
        self.path.write_bytes(fixture([(1, block(b"secret-payload", entity=0x40000999, extra=4))]))
        report = coverage((path for path in [self.path, self.path]), include_catalog=True)
        self.assertEqual((report["replays"], report["gameplayBlocks"]), (2, 2))
        self.assertEqual(report["catalog"][0]["records"], 2)
        encoded = json.dumps(report)
        for secret in (self.path.name, str(self.path.parent), "secret-payload", str(0x40000999), "Test0"):
            self.assertNotIn(secret, encoded)

    def test_cardinality_budget_includes_lengths_and_files(self):
        self.path.write_bytes(fixture([(1, block(b"a", extra=4))]))
        limits = replace(Limits(), profile_keys=3)
        # Same shape across files consumes no new keys.
        self.assertEqual(coverage([self.path, self.path], True, limits=limits)["gameplayBlocks"], 2)
        second = self.path.with_name("second.rofl")
        second.write_bytes(fixture([(1, block(b"ab", extra=4))]))
        with self.assertRaisesRegex(ReplayError, "catalog cardinality"):
            coverage([self.path, second], True, limits=limits)

    def test_keyframes_share_block_budget_and_truncation_is_never_skipped(self):
        chunks = [(2, block(b"snapshot", extra=4)), (1, block(b"game", extra=5))]
        self.path.write_bytes(fixture(chunks))
        with self.assertRaisesRegex(ReplayError, "Block limit"):
            coverage([self.path], True, True, limits=replace(Limits(), blocks=1))
        # A skipped keyframe has no claimed body interpretation; when requested,
        # incomplete framing fails instead of producing a partial catalog.
        chunks[0] = (2, block(b"snapshot", extra=4)[:-1])
        self.path.write_bytes(fixture(chunks))
        self.assertEqual(coverage([self.path])["gameplayBlocks"], 1)
        with self.assertRaisesRegex(ReplayError, "Truncated block payload"):
            coverage([self.path], include_keyframes=True)

    def test_opaque_chunks_still_validate_decompressed_size(self):
        import zstandard
        data = bytearray(fixture([(3, b"opaque")]))
        start = 15 + data[14]
        # Advertise a compressed opaque chunk containing two concatenated frames.
        stored = zstandard.ZstdCompressor().compress(b"opaque") * 2
        struct.pack_into("<I", data, start + 13, len(stored))
        data[start + 18:start + 24] = stored
        self.path.write_bytes(data)
        with self.assertRaisesRegex(ReplayError, "compressed chunk"):
            coverage([self.path])

    def test_profile_rejection_with_catalog_and_keyframes(self):
        for raw in (fixture([], build="16.24.841.8428"), fixture([], fingerprint=bytes(8))):
            self.path.write_bytes(raw)
            with self.assertRaisesRegex(ReplayError, "pinned 16.23"):
                coverage([self.path], True, True)

    def test_registry_preserves_unknowns_dependencies_and_local_provenance(self):
        root = Path(__file__).resolve().parents[2]
        for key in DOCUMENTED_FAMILIES:
            note = documentation(key)
            self.assertTrue(note["knownFields"] and note["unresolvedFields"] and note["dependencies"])
            self.assertFalse(note["completePayloadDecoded"])
            for path in note["references"]:
                self.assertTrue((root / path).is_file(), path)
        self.assertIn((1, 117), DOCUMENTED_FAMILIES)
        unknown = documentation((9, 65535))
        self.assertEqual(unknown["knownFields"], [])
        self.assertEqual(unknown["validationStatus"], "undocumented")
        # Reports cannot accidentally mutate the index used by later files.
        documentation((2, 309))["knownFields"].clear()
        self.assertTrue(documentation((2, 309))["knownFields"])


if __name__ == "__main__":
    unittest.main()
