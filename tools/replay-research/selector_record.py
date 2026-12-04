"""Bounded selector-header decoding with caller-supplied, build-specific rules.

A selector can stand for an inline constant or a scalar in the following body.
Field order is explicit and independent of selector bit order. No game profile,
semantic labels, attachment-derived constants or substitution tables are included.
"""
from dataclasses import dataclass
from types import MappingProxyType

from byte_codec import ByteCodec


@dataclass(frozen=True)
class Choice:
    kind: str
    constant: int | None = None
    codec: ByteCodec | None = None

    def __post_init__(self):
        if self.kind == 'constant':
            if type(self.constant) is not int or self.codec is not None:
                raise ValueError('Constant choice needs an integer and no codec')
        elif self.kind in ('u8', 'varuint32'):
            if self.constant is not None or not isinstance(self.codec, ByteCodec):
                raise ValueError('Scalar choice needs an explicit byte codec')
        else:
            raise ValueError('Unsupported selector choice')


@dataclass(frozen=True)
class Field:
    name: str
    bit_offset: int
    bit_width: int
    choices: object

    def __post_init__(self):
        if (not isinstance(self.name, str) or not self.name
                or type(self.bit_offset) is not int or self.bit_offset < 0
                or type(self.bit_width) is not int or not 1 <= self.bit_width <= 8):
            raise ValueError('Invalid selector field')
        choices = dict(self.choices)
        if not choices or any(type(k) is not int or not 0 <= k < (1 << self.bit_width)
                              or not isinstance(v, Choice) for k, v in choices.items()):
            raise ValueError('Invalid selector choices')
        object.__setattr__(self, 'choices', MappingProxyType(choices))


class SelectorRecord:
    def __init__(self, header_bytes: int, fields):
        if type(header_bytes) is not int or not 1 <= header_bytes <= 32:
            raise ValueError('Header size must be in 1..32')
        fields = tuple(fields)
        if not fields or len(fields) > 64:
            raise ValueError('Expected 1..64 fields')
        used, names = 0, set()
        for field in fields:
            if not isinstance(field, Field):
                raise ValueError('Expected a selector field')
            mask = ((1 << field.bit_width) - 1) << field.bit_offset
            if (field.bit_offset + field.bit_width > header_bytes * 8
                    or mask & used or field.name in names):
                raise ValueError('Overlapping, repeated or out-of-header field')
            used |= mask
            names.add(field.name)
        self.header_bytes, self.fields = header_bytes, fields

    def decode(self, payload: bytes):
        """Return None for unknown selectors/symbols; reject malformed records.

        Header selectors use little-endian bit order. Unassigned header bits are
        opaque, not asserted to be zero. The full body must be consumed.
        """
        if len(payload) < self.header_bytes:
            raise ValueError('Truncated selector header')
        header = int.from_bytes(payload[:self.header_bytes], 'little')
        cursor, values = self.header_bytes, {}
        for field in self.fields:
            selector = (header >> field.bit_offset) & ((1 << field.bit_width) - 1)
            choice = field.choices.get(selector)
            if choice is None:
                return None
            if choice.kind == 'constant':
                value = choice.constant
            elif choice.kind == 'u8':
                if cursor >= len(payload):
                    raise ValueError('Truncated selector scalar')
                raw = choice.codec.decode(payload[cursor:cursor + 1])
                if raw is None:
                    return None
                value, cursor = raw[0], cursor + 1
            else:
                result = choice.codec.varuint32(payload[cursor:cursor + 5])
                if result is None:
                    return None
                value, width = result
                cursor += width
            values[field.name] = value
        if cursor != len(payload):
            raise ValueError('Unexpected trailing record bytes')
        return values
