import unittest

from byte_codec import ByteCodec
from selector_record import Choice, Field, SelectorRecord


class SelectorRecordTests(unittest.TestCase):
    def setUp(self):
        self.identity = ByteCodec((i, i) for i in range(256))

    def test_constants_omit_body_and_reserved_bits_are_opaque(self):
        record = SelectorRecord(1, [Field('count', 1, 2, {
            0: Choice('constant', 0), 1: Choice('constant', 7)})])
        self.assertEqual(record.decode(bytes([0b11111011])), {'count': 7})

    def test_body_order_differs_from_header_order_and_crosses_byte(self):
        record = SelectorRecord(2, [
            Field('right', 7, 3, {5: Choice('u8', codec=self.identity)}),
            Field('left', 0, 3, {2: Choice('u8', codec=self.identity)})])
        payload = ((5 << 7) | 2).to_bytes(2, 'little') + bytes([17, 29])
        self.assertEqual(record.decode(payload), {'right': 17, 'left': 29})

    def test_substituted_variable_integer_and_inline_field(self):
        codec = ByteCodec([(0x50, 0xAC), (0x51, 2)])
        record = SelectorRecord(1, [
            Field('a', 0, 1, {1: Choice('varuint32', codec=codec)}),
            Field('b', 1, 1, {0: Choice('constant', -1)})])
        self.assertEqual(record.decode(b'\x01\x50\x51'), {'a': 300, 'b': -1})

    def test_unknown_selector_or_codec_symbol_returns_no_guess(self):
        record = SelectorRecord(1, [Field('a', 0, 2, {
            0: Choice('u8', codec=ByteCodec([]))})])
        self.assertIsNone(record.decode(b'\x01'))
        self.assertIsNone(record.decode(b'\x00\x17'))

    def test_truncation_and_extra_body_rejected(self):
        record = SelectorRecord(1, [Field('a', 0, 1, {
            0: Choice('u8', codec=self.identity)})])
        for payload in [b'', b'\x00', b'\x00\x01\x02']:
            with self.subTest(payload=payload), self.assertRaises(ValueError):
                record.decode(payload)

    def test_invalid_variable_integer_rejected(self):
        record = SelectorRecord(1, [Field('a', 0, 1, {
            0: Choice('varuint32', codec=self.identity)})])
        for body in [b'\x80', b'\x80\x00', b'\xff\xff\xff\xff\x10']:
            with self.subTest(body=body), self.assertRaises(ValueError):
                record.decode(b'\x00' + body)

    def test_invalid_or_overlapping_schema_rejected(self):
        field = Field('a', 0, 2, {0: Choice('constant', 0)})
        for size, fields in [(0, [field]), (1, []), (1, [field, field]),
                             (1, [Field('b', 7, 2, {0: Choice('constant', 0)})])]:
            with self.subTest(size=size, fields=fields), self.assertRaises(ValueError):
                SelectorRecord(size, fields)
        with self.assertRaises(ValueError):
            Choice('u8')
        with self.assertRaises(ValueError):
            Field('a', 0, 1, {2: Choice('constant', 0)})

    def test_choice_mapping_is_copied(self):
        choices = {0: Choice('constant', 4)}
        field = Field('a', 0, 1, choices)
        choices[0] = Choice('constant', 8)
        self.assertEqual(SelectorRecord(1, [field]).decode(b'\x00'), {'a': 4})


if __name__ == '__main__':
    unittest.main()
