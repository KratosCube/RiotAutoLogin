import json
from pathlib import Path
import tempfile
import unittest

from opening_float_layout_research import position_candidates, probe
from rofl_transport import ReplayError
from test_champion_health_research import block, fixture, prefix, static


class OpeningLayoutTests(unittest.TestCase):
    def test_scattered_positions_can_survive_without_being_accepted_as_decoder(self):
        records = [(bytes([1, 0, 8, 2, 0, 3, 0, 4]), bytes([1, 2, 3, 4])),
                   (bytes([5, 0, 8, 6, 0, 7, 0, 9]), bytes([5, 6, 7, 9]))]
        positions = position_candidates(records)
        self.assertEqual(positions, [[0, 3, 5, 7]] * 4)

    def test_conflicting_forward_or_inverse_mapping_rejects_position(self):
        for records in ([(b'a', b'1234'), (b'a', b'5678')],
                        [(b'a', b'1234'), (b'b', b'1234')]):
            self.assertEqual(position_candidates(records), [[], [], [], []])
        with self.assertRaises(ReplayError):
            position_candidates([(b'ab', b'1234'), (b'a', b'1234')])

    def test_real_entry_point_excludes_nonopening_and_other_owner_records(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'private.rofl'
            path.write_bytes(fixture([(2, block(1012, prefix(), 0)),
                (1, block(817, b'abcd', 0) + block(817, b'xx', 1) +
                    block(817, b'zz', 0, player=10))]))
            result = probe([path], static(), [817])
            self.assertEqual([(g['length'], g['observations']) for g in result['groups']], [(4, 1)])
            self.assertNotIn('private.rofl', json.dumps(result))
            with self.assertRaises(ReplayError):
                probe([path], static(), [])


if __name__ == '__main__':
    unittest.main()
