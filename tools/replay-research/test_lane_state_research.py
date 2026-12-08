import math
import unittest

from lane_state_research import Trace, estimate_at, front, observation_at, states_at, validate


class LaneStateTests(unittest.TestCase):
    def test_projection_follows_prior_route_and_stops_at_its_end(self):
        route = [(2200, 2200), (2300, 2200), (2300, 2300)]
        trace = Trace(100, "mid", 1, 1, math.inf, [1, 5],
                      [route[0], (7000, 7000)], [], {0: (100, route)})
        self.assertEqual(estimate_at(trace, 1, 3, True), (1, route[0], False))
        self.assertEqual(estimate_at(trace, 2.5, 3, True), (1, (2300, 2250), True))
        self.assertEqual(estimate_at(trace, 3.5, 3, True), (1, route[-1], True))
        self.assertIsNone(estimate_at(trace, 4.5, 3, True))
        self.assertEqual(estimate_at(trace, 5, 3, True), (5, (7000, 7000), False))

    def test_query_never_uses_future_position_or_holds_stale_position(self):
        trace = Trace(100, "mid", 1, 2, math.inf, [2, 10],
                      [(2200, 2200), (6000, 6000)], [])
        self.assertIsNone(observation_at(trace, 1, 3))
        self.assertEqual(observation_at(trace, 4, 3), (2, (2200, 2200)))
        self.assertIsNone(observation_at(trace, 6, 3))
        leading = states_at([trace], 4, 3)["groups"]["100-mid"]["frontCandidate"]
        self.assertEqual(leading["observationAgeSeconds"], 2)
        self.assertEqual(states_at([trace], 1, 3)["createdButNotYetClassified"], 1)
        group = states_at([trace], 6, 3)["groups"]["100-mid"]
        self.assertEqual(group["candidateCount"], 1)
        self.assertEqual(group["withoutFreshPosition"], 1)
        self.assertIsNone(group["frontCandidate"])

    def test_removal_boundary_and_keyframe_holdout(self):
        trace = Trace(100, "mid", 1, 1, 5, [1], [(2200, 2200)],
                      [{"time": 4, "position": (3000, 3000)}])
        self.assertEqual(states_at([trace], 5, 10)["groups"]["100-mid"]["candidateCount"], 0)
        validation = validate([trace], [5])["byMaxObservationAgeSeconds"]["5"]
        self.assertEqual(validation["positionsCompared"], 1)
        self.assertGreater(validation["positionErrorWorldUnits"]["p50"], 1100)

    def test_front_is_relative_to_team_and_requires_lane_proximity(self):
        points = [(3000, 3000), (5000, 5000), (13000, 1000)]
        self.assertEqual(front(points, "mid", 100)[0]["position"], (5000, 5000))
        red_front, in_corridor = front(points, "mid", 200)
        self.assertEqual(red_front["position"], (3000, 3000))
        self.assertEqual(in_corridor, 2)


if __name__ == "__main__":
    unittest.main()
