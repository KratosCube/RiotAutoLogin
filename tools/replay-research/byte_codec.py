"""Known-plaintext byte substitutions for offline research, never guesses.

Each wire field needs its own independently supported table. Numeric decoding
does not establish that a value is a coordinate or that a profile fits a build.
No replay-derived table is included here.
"""
from __future__ import annotations

from types import MappingProxyType
import math
import struct


class ByteCodec:
    def __init__(self, pairs):
        table, inverse = {}, {}
        for encoded, plain in pairs:
            if (type(encoded) is not int or type(plain) is not int
                    or not 0 <= encoded <= 255 or not 0 <= plain <= 255):
                raise ValueError('Byte labels must be integers in 0..255')
            if encoded in table and table[encoded] != plain:
                raise ValueError('Contradictory plaintext label')
            if plain in inverse and inverse[plain] != encoded:
                raise ValueError('Substitution is not one-to-one')
            table[encoded], inverse[plain] = plain, encoded
        self.table = MappingProxyType(table)

    @property
    def complete(self):
        return len(self.table) == 256

    def decode(self, raw):
        if any(value not in self.table for value in raw):
            return None
        return bytes(self.table[value] for value in raw)

    def float32(self, raw: bytes, byte_order: str):
        if len(raw) != 4 or byte_order not in ('little', 'big'):
            raise ValueError('A float needs four bytes and an explicit byte order')
        decoded = self.decode(raw)
        if decoded is None:
            return None
        value = struct.unpack('<f' if byte_order == 'little' else '>f', decoded)[0]
        if not math.isfinite(value):
            raise ValueError('Non-finite float')
        return value

    def varuint32(self, raw: bytes):
        value = 0
        for index, encoded in enumerate(raw[:5]):
            if encoded not in self.table:
                return None
            plain = self.table[encoded]
            if index == 4 and plain > 15:
                raise ValueError('Variable integer exceeds 32 bits')
            value |= (plain & 127) << (7 * index)
            if not plain & 128:
                if index and plain == 0:
                    raise ValueError('Non-canonical variable integer')
                return value, index + 1
        raise ValueError('Truncated or unterminated variable integer')
