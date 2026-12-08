import math
import unittest

from lane_state_research import Trace
from turret_wave_research import Turret, episodes, wave_audit


class TurretWaveTests(unittest.TestCase):
    def test_requires_three_consecutive_samples_and_reports_confirmation_time(self):
        rows = episodes([(1, 3), (2, 4), (4, 3), (5, 6), (6, 3), (7, 2), (8, 4)])
        self.assertEqual(len(rows), 1)
        self.assertEqual((rows[0]["firstSample"], rows[0]["eligibleAt"], rows[0]["lastSample"]),
                         (4, 6, 6))
        self.assertEqual(rows[0]["peakMinionsNearTurret"], 6)

    def test_destruction_cuts_off_candidate_and_reference(self):
        point = (8000, 8000)
        trace = Trace(100, "mid", 1, 1, math.inf, [1], [point],
                      [{"time": 3, "position": point}])
        data = [trace] * 3
        standing = wave_audit(data, {(200, "mid"): Turret(200, "mid", point, 4)}, 10)
        self.assertEqual(standing["candidateWindows"], 1)
        self.assertEqual(standing["snapshotComparisons"]["referencePositiveEstimatePositive"], 1)
        destroyed = wave_audit(data, {(200, "mid"): Turret(200, "mid", point, 3)}, 10)
        self.assertEqual(destroyed["candidateWindows"], 0)
        self.assertEqual(destroyed["snapshotComparisons"], {})


if __name__ == "__main__":
    unittest.main()
