"""Synthetic-only regression tests; never require a player's replay or client."""
from dataclasses import replace
import json
from pathlib import Path
import random
import struct
import tempfile
from types import SimpleNamespace
import unittest

from rofl_transport import Block, Limits, Replay, ReplayError, inspect, iter_blocks
from ward_research import discover, extract, reference, removal_candidates


def block(payload=b'', entity=0, packet=12, clock=1.5, extra=None, channel=1):
    return (bytes([channel]) + struct.pack('<f', clock)
            + (struct.pack('<f', extra) if extra is not None else b'')
            + struct.pack('<IHI', len(payload), packet, entity) + payload)


def container(bodies, header_bytes=18, metadata=None, compressed=False):
    version = b'0.0.0.0'
    data = b'RIOT' + struct.pack('<H', 2) + bytes(8) + bytes([len(version)]) + version
    for index, body in enumerate(bodies):
        if compressed:
            import zstandard
            stored = zstandard.ZstdCompressor().compress(body)
        else:
            stored = body
        data += struct.pack('<IIBII', index + 1, index + 2, 1, len(body), len(stored) if compressed else 0)
        data += b'\x00' if header_bytes == 18 else b''
        data += stored
    meta = json.dumps(metadata if metadata is not None else {'statsJson': '[]'}).encode()
    return data + bytes(256) + meta + struct.pack('<I', len(meta))


class TransportTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.path = Path(self.directory.name) / 'synthetic.rofl'

    def replay(self, data, header_bytes=18, **options):
        self.path.write_bytes(data)
        replay = Replay(self.path, header_bytes, **options)
        self.addCleanup(replay.close)
        return replay

    def test_absolute_fields_and_channel(self):
        b, = iter_blocks(block(b'abc', entity=0x40000001, packet=65535, channel=7))
        self.assertEqual((b.timestamp, b.channel, b.packet_id, b.entity_id), (1.5, 7, 65535, 0x40000001))
        self.assertEqual(bytes(b.payload), b'abc')

    def test_signed_delta_and_reused_id(self):
        data = block(entity=0x40000001) + bytes([0xF1, 200, 1, 255, 99])
        a, b = iter_blocks(data)
        self.assertAlmostEqual(b.timestamp, 1.7)
        self.assertEqual((b.entity_id, b.packet_id, bytes(b.payload)), (0x40000000, a.packet_id, b'c'))

    def test_signed_delta_wraps(self):
        a, b = iter_blocks(block(entity=0) + bytes([0xF1, 0, 0, 255]))
        self.assertEqual(b.entity_id, 0xFFFFFFFF)

    def test_extra_clock_is_preserved(self):
        b, = iter_blocks(block(b'abc', extra=12.25), extra_clock=True)
        self.assertEqual((b.timestamp, b.extra_clock, bytes(b.payload)), (1.5, 12.25, b'abc'))

    def test_extra_clock_layout_is_explicit(self):
        with self.assertRaises(ReplayError):
            list(iter_blocks(block(b'abc', extra=12.25)))

    def test_nonfinite_either_clock_rejected(self):
        for data, extra in [(block(clock=float('nan')), False), (block(extra=float('inf')), True)]:
            with self.subTest(extra=extra), self.assertRaises(ReplayError):
                list(iter_blocks(data, extra_clock=extra))

    def test_truncation_at_every_field_boundary(self):
        complete = block(b'hello', extra=12.25)
        for size in range(1, len(complete)):
            with self.subTest(size=size), self.assertRaises(ReplayError):
                list(iter_blocks(complete[:size], extra_clock=True))

    def test_block_limit(self):
        with self.assertRaises(ReplayError):
            list(iter_blocks(block() * 2, max_blocks=1))

    def test_both_header_layouts_and_chunk_state_reset(self):
        for size in (17, 18):
            with self.subTest(size=size):
                r = self.replay(container([block(entity=7), block(entity=2)], size), size)
                self.assertEqual([b.entity_id for _, b in r.game_blocks()], [7, 2])

    def test_wrong_header_layout_rejected(self):
        with self.assertRaises(ReplayError):
            list(self.replay(container([block(b'abc')]), 17).game_blocks())

    def test_metadata_boundary_and_type(self):
        good = container([])
        for bad in [good[:-4] + struct.pack('<I', 0xFFFFFFFF), container([], metadata=[])]:
            with self.assertRaises(ReplayError):
                self.replay(bad)

    def test_wrong_magic_format_and_file_limit(self):
        good = container([block()])
        for bad in [b'BAD!' + good[4:], good[:4] + b'\x01\x00' + good[6:]]:
            with self.assertRaises(ReplayError):
                self.replay(bad)
        with self.assertRaises(ReplayError):
            self.replay(good, limits=replace(Limits(), file_bytes=275))

    def test_metadata_and_decoded_and_chunk_limits(self):
        data = container([block(b'abc')])
        for limits in [replace(Limits(), metadata_bytes=1), replace(Limits(), decoded_bytes=1),
                       replace(Limits(), chunks=0), replace(Limits(), chunk_bytes=1)]:
            with self.assertRaises(ReplayError):
                self.replay(data, limits=limits)

    def test_inspection_is_explicitly_nonsemantic(self):
        r = self.replay(container([block(b'abc')]))
        report = inspect(r)
        self.assertEqual(report['semanticStatus'], 'unverified')
        self.assertFalse(report['signatureVerified'])
        self.assertIn('ward positions', report['notDecoded'])

    def test_profile_cardinality_limit(self):
        r = self.replay(container([block(b'abc')]), limits=replace(Limits(), profile_keys=1))
        with self.assertRaises(ReplayError):
            inspect(r)

    def test_compressed_chunks_and_rejected_trailing_frame(self):
        import zstandard
        r = self.replay(container([block(b'hello')], compressed=True))
        self.assertEqual(bytes(next(r.game_blocks())[1].payload), b'hello')
        c = r.chunks[0]
        raw = self.path.read_bytes()
        extra = zstandard.ZstdCompressor().compress(b'junk')
        raw = raw[:c.offset + c.stored_size] + extra + raw[c.offset + c.stored_size:]
        raw = bytearray(raw)
        struct.pack_into('<I', raw, c.offset - 5, c.stored_size + len(extra))
        other = self.replay(raw)
        with self.assertRaises(ReplayError):
            list(other.game_blocks())

    def test_zstd_declared_size_mismatch(self):
        raw = bytearray(container([block(b'hello')], compressed=True))
        start = 15 + len(b'0.0.0.0')
        struct.pack_into('<I', raw, start + 9, 2)
        r = self.replay(raw)
        with self.assertRaises(ReplayError):
            list(r.game_blocks())

    def test_generated_absolute_blocks(self):
        rng = random.Random(26)
        data, expected = bytearray(), []
        for index in range(250):
            payload = rng.randbytes(rng.randrange(260))
            entity, packet, channel = rng.randrange(2**32), rng.randrange(65536), rng.randrange(16)
            data.extend(block(payload, entity, packet, float(index), extra=index + 0.5, channel=channel))
            expected.append((entity, packet, channel, float(index), index + 0.5, payload))
        actual = [(b.entity_id, b.packet_id, b.channel, b.timestamp, b.extra_clock, bytes(b.payload))
                  for b in iter_blocks(bytes(data), extra_clock=True)]
        self.assertEqual(actual, expected)

    def test_every_compact_flag_combination_and_channel(self):
        for high in range(16):
            for channel in range(16):
                marker = high * 16 + channel
                encoded = bytearray(block(entity=100, packet=12, extra=10))
                encoded.append(marker)
                encoded.extend(bytes([125]) if marker & 0x80 else struct.pack('<f', 2.5))
                encoded.extend(struct.pack('<f', 11.25))
                encoded.extend(bytes([3]) if marker & 0x10 else struct.pack('<I', 3))
                if not marker & 0x40:
                    encoded.extend(struct.pack('<H', 15))
                encoded.extend(bytes([255]) if marker & 0x20 else struct.pack('<I', 99))
                encoded.extend(b'abc')
                with self.subTest(marker=marker):
                    _, b = iter_blocks(bytes(encoded), extra_clock=True)
                    self.assertEqual((b.timestamp, b.extra_clock, b.channel, b.packet_id,
                                      b.entity_id, bytes(b.payload)),
                                     (1.625 if marker & 0x80 else 2.5, 11.25, channel,
                                      12 if marker & 0x40 else 15, 99, b'abc'))


def evidence_block(packet, entity, length=3, stamp=1.0, clock=2.0, offset=0, channel=1, tail=99):
    return Block(offset, stamp, clock, channel, packet, entity, memoryview(bytes([0] * (length - 1) + [tail])))


class FakeReplay:
    def __init__(self, blocks):
        self.items = blocks
        self.metadata = {'statsJson': json.dumps([{'WARD_PLACED': 1}] * 10)}

    def game_blocks(self):
        yield from self.items


class WardResearchTests(unittest.TestCase):
    slots = {0x40000000 + i: i for i in range(10)}
    chunk = SimpleNamespace(sequence=1, id=1)

    def events(self, blocks, **kwargs):
        return list(extract(FakeReplay(blocks), self.slots, 10, 20, 99, **kwargs))

    def test_most_recent_owner_wins(self):
        blocks = [(self.chunk, evidence_block(10, ident)) for ident in list(self.slots)[:2]]
        blocks.append((self.chunk, evidence_block(20, 0x40001000)))
        rows = self.events(blocks)
        self.assertEqual([r['candidateSlot'] for r in rows], [1])
        self.assertIsNone(rows[0]['position'])
        self.assertIsNone(rows[0]['removedAt'])
        self.assertEqual(rows[0]['status'], 'candidate')

    def test_owner_consumed_once(self):
        rows = self.events([(self.chunk, evidence_block(10, next(iter(self.slots)))),
                            (self.chunk, evidence_block(20, 0x40001000)),
                            (self.chunk, evidence_block(20, 0x40001001))])
        self.assertEqual(len(rows), 1)

    def test_no_link_across_chunk_clock_channel_or_window(self):
        owner = (self.chunk, evidence_block(10, next(iter(self.slots))))
        variants = [(SimpleNamespace(sequence=2, id=2), evidence_block(20, 0x40001000)),
                    (self.chunk, evidence_block(20, 0x40001000, stamp=3)),
                    (self.chunk, evidence_block(20, 0x40001000, clock=3)),
                    (self.chunk, evidence_block(20, 0x40001000, channel=2))]
        for row in variants:
            with self.subTest(row=row):
                self.assertEqual(self.events([owner, row]), [])
        gap = [(self.chunk, evidence_block(30, 0))] * 4
        marker = (self.chunk, evidence_block(20, 0x40001000))
        self.assertEqual(self.events([owner, *gap, marker], window=2), [])

    def test_wrong_marker_byte_and_roster_entity_rejected(self):
        owner = (self.chunk, evidence_block(10, next(iter(self.slots))))
        for marker in [evidence_block(20, 0x40001000, tail=1),
                       evidence_block(20, next(iter(self.slots)))]:
            self.assertEqual(self.events([owner, (self.chunk, marker)]), [])

    def test_duplicate_entity_is_error(self):
        pair = [(self.chunk, evidence_block(10, next(iter(self.slots)))),
                (self.chunk, evidence_block(20, 0x40001000))]
        with self.assertRaises(ReplayError):
            self.events(pair * 2)

    def test_counter_agreement_never_promotes_semantics(self):
        blocks = []
        for i, ident in enumerate(self.slots):
            blocks += [(self.chunk, evidence_block(10, ident, stamp=float(i))),
                       (self.chunk, evidence_block(20, 0x40001000 + i, stamp=float(i)))]
        profile = {'candidateRoster': {'topRunScores': [[100, min(self.slots)]],
                                      'entityIds': list(self.slots)}}
        report = discover(FakeReplay(blocks), profile)
        self.assertEqual(report['candidates'][0]['absoluteCounterError'], 0)
        self.assertTrue(report['researchOnly'])
        self.assertFalse(report['positionAvailable'])
        self.assertFalse(report['independentReplayValidation'])

    def test_ambiguous_roster_is_rejected(self):
        with self.assertRaises(ReplayError):
            reference(FakeReplay([]), {'candidateRoster': {'topRunScores': [[100, 1], [100, 2]],
                                                         'entityIds': list(self.slots)}})

    def removal_report(self, blocks, placed_at=0.0):
        replay = FakeReplay(blocks)
        replay.metadata['statsJson'] = json.dumps([
            {'WARD_PLACED': 1, 'WARD_KILLED': int(i == 1)} for i in range(10)])
        profile = {'candidateRoster': {'topRunScores': [[100, min(self.slots)]],
                                      'entityIds': list(self.slots)}}
        placements = [{'entityId': 0x40001000, 'recordedTime': placed_at}]
        return removal_candidates(replay, profile, placements)

    def test_removal_count_agreement_does_not_imply_expiration(self):
        rows = [(self.chunk, evidence_block(30, list(self.slots)[1], length=6)),
                (self.chunk, evidence_block(40, 0x40001000, length=29))]
        report = self.removal_report(rows)
        self.assertEqual(report['candidates'][0]['absoluteCounterError'], 0)
        self.assertFalse(report['expirationDecoded'])
        self.assertFalse(report['activeAtTimeAvailable'])

    def test_removal_duplicate_is_exposed(self):
        rows = [(self.chunk, evidence_block(30, list(self.slots)[1], length=6)),
                (self.chunk, evidence_block(40, 0x40001000, length=29))]
        report = self.removal_report(rows * 2)
        self.assertEqual(report['candidates'][0]['duplicateEntitySignals'], 1)
        self.assertEqual(sum(report['candidates'][0]['countsByCandidateSlot']), 1)

    def test_removal_before_placement_is_ignored(self):
        rows = [(self.chunk, evidence_block(30, list(self.slots)[1], length=6)),
                (self.chunk, evidence_block(40, 0x40001000, length=29))]
        self.assertEqual(self.removal_report(rows, placed_at=10)['candidates'], [])

    def test_removal_does_not_link_another_timestamp(self):
        rows = [(self.chunk, evidence_block(30, list(self.slots)[1], length=6)),
                (self.chunk, evidence_block(40, 0x40001000, length=29, clock=5))]
        self.assertEqual(self.removal_report(rows)['candidates'], [])


if __name__ == '__main__':
    unittest.main()
