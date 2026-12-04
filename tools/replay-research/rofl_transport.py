"""Bounded, offline ROFL2 research reader. No gameplay semantics are asserted.

Container and block grammar reference: Toastaspiring/ROFL-X,
docs/ROFL_FORMAT.md and src/rofl/block.rs (MIT). Implementation is independent.
Only game-data chunks use the block grammar below. Keyframes remain opaque.
"""
from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass
import json
import math
from pathlib import Path
import struct
from typing import Iterator


class ReplayError(ValueError):
    pass


@dataclass(frozen=True)
class Limits:
    file_bytes: int = 256 * 1024 * 1024
    metadata_bytes: int = 4 * 1024 * 1024
    chunk_bytes: int = 8 * 1024 * 1024
    decoded_bytes: int = 256 * 1024 * 1024
    chunks: int = 10000
    blocks: int = 4000000
    profile_keys: int = 200000


@dataclass(frozen=True)
class Chunk:
    sequence: int
    id: int
    next_id: int
    kind: int
    offset: int
    raw_size: int
    stored_size: int
    compressed: bool
    extra_byte: int | None


@dataclass(frozen=True)
class Block:
    offset: int
    timestamp: float
    extra_clock: float | None
    channel: int
    packet_id: int
    entity_id: int
    payload: memoryview


def iter_blocks(body: bytes, max_blocks: int = 4000000, extra_clock: bool = False) -> Iterator[Block]:
    """Strict transport framing; a packet ID is deliberately not an event name."""
    view = memoryview(body)
    offset = count = 0
    timestamp = 0.0
    packet_id = entity_id = 0

    def read(fmt: str):
        nonlocal offset
        size = struct.calcsize(fmt)
        if offset + size > len(view):
            raise ReplayError(f"Truncated block field at {offset}")
        result = struct.unpack_from(fmt, view, offset)[0]
        offset += size
        return result

    while offset < len(view):
        start = offset
        count += 1
        if count > max_blocks:
            raise ReplayError("Block limit exceeded")
        marker = read('<B')
        timestamp = (timestamp + read('<B') / 1000.0
                     if marker & 0x80 else read('<f'))
        clock = read('<f') if extra_clock else None
        if not math.isfinite(timestamp) or (clock is not None and not math.isfinite(clock)):
            raise ReplayError(f"Non-finite timestamp at {start}")
        length = read('<B' if marker & 0x10 else '<I')
        if not marker & 0x40:
            packet_id = read('<H')
        entity_id = ((entity_id + read('<b')) & 0xFFFFFFFF
                     if marker & 0x20 else read('<I'))
        if length > len(view) - offset:
            raise ReplayError(f"Truncated block payload at {start}")
        payload = view[offset:offset + length]
        offset += length
        yield Block(start, timestamp, clock, marker & 0x0F, packet_id, entity_id, payload)


class Replay:
    def __init__(self, path: Path, header_bytes: int, limits: Limits = Limits(), extra_clock: bool = False):
        if header_bytes not in (17, 18):
            raise ReplayError("Select a 17- or 18-byte chunk header explicitly")
        self.path, self.header_bytes, self.limits = Path(path), header_bytes, limits
        self.extra_clock = extra_clock
        self._file = self.path.open('rb')
        try:
            self._read_container()
        except BaseException:
            self._file.close()
            raise

    def close(self):
        self._file.close()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()

    def _read(self, size: int) -> bytes:
        value = self._file.read(size)
        if len(value) != size:
            raise ReplayError("Truncated replay")
        return value

    def _read_container(self):
        self._file.seek(0, 2)
        self.size = self._file.tell()
        if not 275 <= self.size <= self.limits.file_bytes:
            raise ReplayError("Replay size outside configured limits")
        self._file.seek(0)
        header = self._read(15)
        if header[:4] != b'RIOT' or struct.unpack_from('<H', header, 4)[0] != 2:
            raise ReplayError("Expected ROFL format 2")
        if not header[14]:
            raise ReplayError("Missing client version")
        try:
            self.build = self._read(header[14]).decode('ascii')
        except UnicodeDecodeError as error:
            raise ReplayError("Invalid client version") from error
        self.payload_start = 15 + header[14]
        self._file.seek(-4, 2)
        metadata_size = struct.unpack('<I', self._read(4))[0]
        self.payload_end = self.size - 4 - metadata_size - 256
        if (not 0 < metadata_size <= self.limits.metadata_bytes
                or self.payload_end < self.payload_start):
            raise ReplayError("Invalid metadata boundary")
        self._file.seek(self.size - 4 - metadata_size)
        try:
            self.metadata = json.loads(self._read(metadata_size))
        except (UnicodeDecodeError, ValueError, RecursionError) as error:
            raise ReplayError("Invalid replay metadata") from error
        if not isinstance(self.metadata, dict):
            raise ReplayError("Expected a metadata object")
        self.chunks = []
        position = self.payload_start
        decoded = 0
        while position < self.payload_end:
            if len(self.chunks) >= self.limits.chunks:
                raise ReplayError("Chunk limit exceeded")
            if self.payload_end - position < self.header_bytes:
                raise ReplayError("Truncated chunk header")
            self._file.seek(position)
            record = self._read(self.header_bytes)
            ident, next_id, kind, raw, compressed = struct.unpack_from('<IIBII', record)
            stored = compressed or raw
            if (max(raw, stored) > self.limits.chunk_bytes
                    or (compressed and not raw)
                    or position + self.header_bytes + stored > self.payload_end):
                raise ReplayError("Chunk size or boundary outside limits")
            decoded += raw
            if decoded > self.limits.decoded_bytes:
                raise ReplayError("Decoded replay size limit exceeded")
            self.chunks.append(Chunk(len(self.chunks), ident, next_id, kind,
                                     position + self.header_bytes, raw, stored,
                                     bool(compressed), record[17] if self.header_bytes == 18 else None))
            position += self.header_bytes + stored

    def read_chunk(self, chunk: Chunk) -> bytes:
        self._file.seek(chunk.offset)
        data = self._read(chunk.stored_size)
        if chunk.compressed:
            try:
                import zstandard
            except ImportError as error:
                raise ReplayError("Install zstandard to inspect compressed chunks") from error
            try:
                parameters = zstandard.get_frame_parameters(data)
                if parameters.content_size not in (chunk.raw_size, zstandard.CONTENTSIZE_UNKNOWN):
                    raise ReplayError("Zstandard frame size disagrees with chunk header")
                if parameters.window_size > self.limits.chunk_bytes:
                    raise ReplayError("Zstandard window exceeds chunk limit")
                data = zstandard.ZstdDecompressor(
                    max_window_size=self.limits.chunk_bytes // 1024).decompress(
                        data, max_output_size=chunk.raw_size, allow_extra_data=False)
            except zstandard.ZstdError as error:
                raise ReplayError("Invalid compressed chunk") from error
        if len(data) != chunk.raw_size:
            raise ReplayError("Decoded chunk size mismatch")
        return data

    def game_blocks(self):
        count = 0
        for chunk in self.chunks:
            if chunk.kind != 1:
                continue
            for block in iter_blocks(self.read_chunk(chunk), self.limits.blocks - count, self.extra_clock):
                count += 1
                yield chunk, block


def inspect(replay: Replay) -> dict:
    """Aggregate research output omits account names and raw payload bytes."""
    families = {}
    entities = defaultdict(set)
    span = {}
    total = 0
    profile_keys = 0
    for chunk in replay.chunks:
        if chunk.kind != 1:
            replay.read_chunk(chunk)  # Validate even opaque keyframes/control.
    for chunk, block in replay.game_blocks():
        total += 1
        key = (block.channel, block.packet_id)
        if key not in families:
            profile_keys += 1
        row = families.setdefault(key, {
            'blocks': 0, 'lengths': Counter(), 'entities': Counter(),
            'first': block.timestamp, 'last': block.timestamp})
        row['blocks'] += 1
        if len(block.payload) not in row['lengths']:
            profile_keys += 1
        if block.entity_id not in row['entities']:
            profile_keys += 1
        if profile_keys > replay.limits.profile_keys:
            raise ReplayError("Profiling cardinality limit exceeded")
        row['lengths'][len(block.payload)] += 1
        row['entities'][block.entity_id] += 1
        row['first'] = min(row['first'], block.timestamp)
        row['last'] = max(row['last'], block.timestamp)
        entities[block.entity_id].add(block.packet_id)
        bounds = span.setdefault(block.entity_id, [block.timestamp, block.timestamp])
        bounds[0] = min(bounds[0], block.timestamp)
        bounds[1] = max(bounds[1], block.timestamp)
    duration = max((r['last'] for r in families.values()), default=0)
    runs = []
    for start in sorted(entities):
        ids = list(range(start, start + 10))
        if start >= 0x40000000 and all(
                ident in span and span[ident][0] <= 60
                and span[ident][1] >= duration - 60 for ident in ids):
            runs.append((sum(len(entities[i]) for i in ids), start))
    runs.sort(reverse=True)
    candidate_ids = list(range(runs[0][1], runs[0][1] + 10)) if runs else []
    rows = []
    for (channel, packet), row in sorted(families.items()):
        lengths, addressed = row['lengths'], row['entities']
        rows.append({'channel': channel, 'packetId': packet, 'blocks': row['blocks'],
                     'distinctEntities': len(addressed), 'minLength': min(lengths),
                     'maxLength': max(lengths), 'commonLengths': lengths.most_common(12),
                     'first': row['first'], 'last': row['last'],
                     'candidateRosterCounts': [addressed[i] for i in candidate_ids]})
    return {'schema': 'riotautologin-rofl-transport-research/v1',
            'semanticStatus': 'unverified', 'clientBuild': replay.build,
            'chunkHeaderBytes': replay.header_bytes, 'signatureVerified': False,
            'extraBlockClock': replay.extra_clock,
            'chunks': len(replay.chunks), 'chunksByType': dict(Counter(c.kind for c in replay.chunks)),
            'decodedBytes': sum(c.raw_size for c in replay.chunks), 'gameBlocks': total,
            'candidateRoster': {'status': 'heuristic-unverified', 'entityIds': candidate_ids,
                                'topRunScores': runs[:3]},
            'notDecoded': ['ward positions', 'ward lifetimes', 'participant identity', 'gameplay events'],
            'packetFamilies': rows}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('replay', type=Path)
    parser.add_argument('--chunk-header-bytes', required=True, choices=(17, 18), type=int,
                        help='Explicit layout choice; no silent fallback to another layout')
    parser.add_argument('--extra-block-clock', action='store_true',
                        help='Read an additional f32 after each block timestamp; meaning unverified')
    args = parser.parse_args()
    try:
        with Replay(args.replay, args.chunk_header_bytes, extra_clock=args.extra_block_clock) as replay:
            print(json.dumps(inspect(replay), indent=2, allow_nan=False))
    except (OSError, ReplayError) as error:
        parser.exit(1, f'Replay inspection failed: {error}\n')


if __name__ == '__main__':
    main()
