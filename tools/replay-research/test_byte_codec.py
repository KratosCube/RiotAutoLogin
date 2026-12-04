import unittest

from byte_codec import ByteCodec


class ByteCodecTests(unittest.TestCase):
    def test_partial_decode_never_fills_missing_bytes(self):
        codec = ByteCodec([(10, 0), (11, 1)])
        self.assertEqual(codec.decode(bytes([10, 11])), b'\x00\x01')
        self.assertIsNone(codec.decode(bytes([10, 12])))
        self.assertFalse(codec.complete)

    def test_conflicts_and_nonbijective_labels_are_rejected(self):
        for pairs in [[(1, 2), (1, 3)], [(1, 2), (3, 2)]]:
            with self.assertRaises(ValueError):
                ByteCodec(pairs)

    def test_bad_labels_and_immutable_table(self):
        for pair in [(256, 1), (0, -1), (True, 1), (1, '2')]:
            with self.assertRaises(ValueError):
                ByteCodec([pair])
        with self.assertRaises(TypeError):
            ByteCodec([(1, 2)]).table[1] = 3

    def test_known_float_and_explicit_byte_order(self):
        codec = ByteCodec([(0xE6, 0x41), (0xFF, 0x58), (0xA7, 0)])
        self.assertEqual(codec.float32(bytes.fromhex('e6ffa7a7'), 'big'), 13.5)
        self.assertEqual(codec.float32(bytes.fromhex('a7a7ffe6'), 'little'), 13.5)
        self.assertIsNone(codec.float32(bytes.fromhex('e6ffa7a8'), 'big'))
        with self.assertRaises(ValueError):
            codec.float32(b'\x00', 'big')
        with self.assertRaises(ValueError):
            codec.float32(bytes(4), 'native')

    def test_nonfinite_float_is_rejected(self):
        codec = ByteCodec((value, value) for value in range(256))
        for word in ['7fc00000', '7f800000', 'ff800000']:
            with self.assertRaises(ValueError):
                codec.float32(bytes.fromhex(word), 'big')

    def test_varuint_known_value_and_consumed_length(self):
        codec = ByteCodec([(0x27, 0x80), (0xA1, 6)])
        self.assertEqual(codec.varuint32(bytes.fromhex('27a1ff')), (768, 2))
        self.assertIsNone(codec.varuint32(bytes.fromhex('27ff')))

    def test_varuint_rejects_truncation_overflow_and_noncanonical(self):
        codec = ByteCodec((value, value) for value in range(256))
        for raw in [b'', b'\x80', b'\x80\x00', bytes.fromhex('ffffffff10'), bytes.fromhex('8080808080')]:
            with self.subTest(raw=raw), self.assertRaises(ValueError):
                codec.varuint32(raw)
        self.assertEqual(codec.varuint32(bytes.fromhex('ffffffff0f')), (0xFFFFFFFF, 5))

    def test_complete_table_is_copied(self):
        labels = [(value, value) for value in range(256)]
        codec = ByteCodec(labels)
        labels.clear()
        self.assertTrue(codec.complete)
        self.assertEqual(codec.decode(bytes(range(256))), bytes(range(256)))


if __name__ == '__main__':
    unittest.main()
