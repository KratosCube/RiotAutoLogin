import struct
import unittest

from minion_wave_research import movement_routes, position, spawn_waves


class MinionWaveResearchTests(unittest.TestCase):
    def test_position_requires_matching_entity_and_complete_path(self):
        entity = 0x40000301
        # Two points: the next X/Z are signed byte deltas in this fixture.
        record = bytearray(9)
        record[2] = 2
        record[7] = 4
        record += struct.pack("<IfBhhbb", entity, 350, 3, -3000, -2500, 7, -9)
        identity = bytes(range(256))
        self.assertEqual(position(bytes(record), entity, identity), (1358, 2412))
        self.assertIsNone(position(bytes(record), entity + 1, identity))
        self.assertIsNone(position(bytes(record[:-1]), entity, identity))
        self.assertIsNone(position(bytes(record) + b"\x00", entity, identity))

    def test_group_keeps_observed_point_and_route_in_order(self):
        entity = 0x40000301
        entry = struct.pack("<HIfBhhbb", 4, entity, 350, 3, -3000, -2500, 7, -9)
        raw = bytearray(4 + len(entry))
        shifted = bytes((value + 0x97) % 256 for value in entry)
        split = (len(entry) + 1) // 2
        raw[4::2], raw[5::2] = shifted[:split], shifted[split:][::-1]
        self.assertEqual(movement_routes(raw), [(entity, 350, [(1358, 2412), (1372, 2394)])])

    def test_spawn_waves_count_only_observed_creations(self):
        groups = spawn_waves([(62, None), (30, (100, "mid")), (30.8, (200, "mid"))])
        self.assertEqual([(group["firstCreation"], group["lastCreation"]) for group in groups],
                         [(30, 30.8), (62, 62)])
        self.assertEqual(groups[0]["byTeamLane"], {"100-mid": 1, "200-mid": 1})
        self.assertEqual(groups[1]["byTeamLane"], {"unknown": 1})


if __name__ == "__main__":
    unittest.main()
