import unittest

from byte_codec import ByteCodec
from record_tail import parse_record_tail


class RecordTailTests(unittest.TestCase):
    def setUp(self):
        self.codec = ByteCodec((n, n) for n in range(256))

    def parse(self, payload, expected=768, present=True, **kwargs):
        return parse_record_tail(payload, expected_wire_id=expected,
                                 integer_codec=kwargs.pop('integer_codec', self.codec),
                                 time_codec=kwargs.pop('time_codec', self.codec),
                                 time_present=present, time_byte_order='big', **kwargs)

    def test_creation_preserves_prefix_and_decodes_tail(self):
        result = self.parse(bytes.fromhex('aabbcc07800641580000'), team_labels={7: 'example-team'})
        self.assertEqual(result.opaque_prefix, bytes.fromhex('aabbcc'))
        self.assertEqual((result.wire_id, result.id_offset, result.raw_team, result.team),
                         (768, 4, 7, 'example-team'))
        self.assertEqual(result.time, 13.5)
        self.assertTrue(result.serialized_time)

    def test_omitted_time_is_not_zero(self):
        result = self.parse(bytes.fromhex('aabbcc078006'), present=False)
        self.assertIsNone(result.time)
        self.assertIsNone(result.team)
        self.assertFalse(result.serialized_time)
        self.assertEqual(result.opaque_prefix, bytes.fromhex('aabbcc'))

    def test_all_varint_widths(self):
        examples = [(127, '7f'), (128, '8001'), (16384, '808001'),
                    (2097152, '80808001'), (0xFFFFFFFF, 'ffffffff0f')]
        for expected, encoded in examples:
            with self.subTest(expected=expected):
                result = self.parse(b'prefix' + bytes([7]) + bytes.fromhex(encoded),
                                    expected=expected, present=False)
                self.assertEqual(result.wire_id, expected)
                self.assertEqual(result.opaque_prefix, b'prefix')

    def test_wrong_mode_identity_and_truncation_are_rejected(self):
        for payload, expected, present in [(b'\x07\x80', 768, False),
                                            (bytes.fromhex('078006'), 769, False),
                                            (bytes.fromhex('aabbcc078006'), 768, True)]:
            with self.assertRaises(ValueError):
                self.parse(payload, expected, present)

    def test_unknown_symbols_are_not_guessed(self):
        partial = ByteCodec([(0x80, 0x80)])
        self.assertIsNone(self.parse(bytes.fromhex('07800641580000'), integer_codec=partial))
        self.assertIsNone(self.parse(bytes.fromhex('07800641580000'), time_codec=partial))

    def test_validation_of_caller_configuration(self):
        for value in [-1, 0x100000000, True]:
            with self.assertRaises(ValueError):
                self.parse(b'0123456789', expected=value)
        with self.assertRaises(ValueError):
            self.parse(b'0123456789', present=1)

    def test_nonfinite_time_is_rejected(self):
        with self.assertRaises(ValueError):
            self.parse(bytes.fromhex('0780067fc00000'))


if __name__ == '__main__':
    unittest.main()
