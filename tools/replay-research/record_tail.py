"""Bounded partial record parsing using explicitly supplied field codecs.

This is a research primitive, not a patch profile. A caller must establish the
build, field layout and meaning independently. Unknown prefix bytes are retained.
No attachment-derived tables, mode bits or team labels are bundled.
"""
from dataclasses import dataclass

from byte_codec import ByteCodec


@dataclass(frozen=True)
class RecordTail:
    opaque_prefix: bytes
    raw_team: int
    team: str | None
    wire_id: int
    id_offset: int
    serialized_time: bool
    time: float | None


def parse_record_tail(payload: bytes, *, expected_wire_id: int,
                      integer_codec: ByteCodec, time_codec: ByteCodec,
                      time_present: bool, time_byte_order: str,
                      team_labels=None):
    """Return no result for unknown codec symbols; reject contradictory fields.

    Expected identity comes from an independently established envelope mapping.
    Its canonical VarUInt32 width determines the ID boundary. Time presence is
    explicit: an omitted timestamp is not represented as a recorded zero.
    """
    if type(expected_wire_id) is not int or not 0 <= expected_wire_id <= 0xFFFFFFFF:
        raise ValueError('Expected wire identity must be UInt32')
    if type(time_present) is not bool:
        raise ValueError('Time presence must be explicitly boolean')
    if time_byte_order not in ('little', 'big'):
        raise ValueError('Time byte order must be explicit')
    width, value = 1, expected_wire_id
    while value >= 128:
        width += 1
        value >>= 7
    time_width = 4 if time_present else 0
    id_offset = len(payload) - time_width - width
    if id_offset < 1:
        raise ValueError('Truncated record tail')
    identity = integer_codec.varuint32(payload[id_offset:id_offset + width])
    if identity is None:
        return None
    if identity != (expected_wire_id, width):
        raise ValueError('Record identity disagrees with envelope')
    timestamp = time_codec.float32(payload[-4:], time_byte_order) if time_present else None
    if time_present and timestamp is None:
        return None
    raw_team = payload[id_offset - 1]
    return RecordTail(payload[:id_offset - 1], raw_team,
                      None if team_labels is None else team_labels.get(raw_team),
                      expected_wire_id, id_offset, time_present, timestamp)
