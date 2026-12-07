"""Estimate lane fronts from earlier ROFL observations and compare with held-out keyframes."""
from __future__ import annotations

import argparse
from bisect import bisect_right
from collections import Counter, defaultdict
from dataclasses import dataclass, field
import json
import math
from pathlib import Path

from minion_wave_research import Clock, audit
from minion_lifecycle_research import clock_before
from rofl_transport import ReplayError


# Approximate polylines, blue to red. Progress is distance along this curve,
# not in-game pathing distance. Keep units too far from the curve unprojected.
LANES = {
    "top": [(1150, 2100), (1050, 11500), (1600, 13200), (2900, 13800), (12750, 13700)],
    "mid": [(2200, 2200), (7358, 7412), (12750, 12750)],
    "bot": [(2000, 1150), (11700, 1050), (13100, 1600), (13800, 2900), (13750, 12750)],
}
TEAMS = (100, 200)


@dataclass
class Trace:
    team: int
    lane: str
    start: float
    classified_at: float
    end: float
    times: list
    points: list
    keyframes: list
    routes: dict = field(default_factory=dict)
    start_clock: Clock | None = None
    end_clock: Clock | None = None


def project(point, lane):
    best = None
    distance_along = 0.0
    nodes = LANES[lane]
    for (ax, az), (bx, bz) in zip(nodes, nodes[1:]):
        dx, dz = bx - ax, bz - az
        length = math.hypot(dx, dz)
        u = max(0, min(1, ((point[0] - ax) * dx + (point[1] - az) * dz) / length**2))
        closest = ax + u * dx, az + u * dz
        error = math.dist(point, closest)
        candidate = error, distance_along + u * length
        if best is None or candidate < best:
            best = candidate
        distance_along += length
    return (best[1], distance_along) if best[0] <= 850 else None


def traces(report):
    for record in report["minions"]:
        first = record["initialPosition"]
        if first is None or record["laneOfOrigin"] is None:
            continue
        observations = sorted([first, *record["movement"]], key=lambda value: value["time"])
        end = record["removalCandidate"]
        yield Trace(record["team"], record["laneOfOrigin"], record["creation"]["time"],
                    first["time"], end["time"] if end else math.inf,
                    [row["time"] for row in observations], [row["position"] for row in observations],
                    record["keyframes"],
                    {i: (row["speed"], row["waypoints"]) for i, row in enumerate(observations)
                     if "speed" in row and len(row["waypoints"]) > 1 and row["speed"] > 0},
                    frame_clock(record["creation"]), frame_clock(end) if end else None)


def frame_clock(row):
    if "chunk" not in row or "extraClock" not in row:
        return None
    return Clock(row["chunk"], row["time"], row["extraClock"])


def active_at(trace, time, clock=None):
    started = (not clock_before(clock, trace.start_clock)
               if clock is not None and trace.start_clock is not None else trace.start <= time)
    ended = (clock_before(trace.end_clock, clock) or trace.end_clock == clock
             if clock is not None and trace.end_clock is not None else trace.end <= time)
    return started and not ended


def position_on_route(route, remaining):
    for start, end in zip(route, route[1:]):
        length = math.dist(start, end)
        if 0 < length and remaining < length:
            fraction = remaining / length
            return tuple(a + (b - a) * fraction for a, b in zip(start, end))
        remaining -= length
    return route[-1]


def estimate_at(trace, time, max_age, project_routes):
    index = bisect_right(trace.times, time) - 1
    if index < 0 or time - trace.times[index] > max_age:
        return None
    age = time - trace.times[index]
    if project_routes and age > 0 and index in trace.routes:
        speed, route = trace.routes[index]
        point = position_on_route(route, speed * age)
        return trace.times[index], point, True
    return trace.times[index], trace.points[index], False


def observation_at(trace, time, max_age):
    estimate = estimate_at(trace, time, max_age, False)
    return estimate[:2] if estimate is not None else None


def front(positions, lane, team):
    projections = []
    for point in positions:
        result = project(point, lane)
        if result is not None:
            along, total = result
            projections.append((along if team == 100 else total - along, point))
    if not projections:
        return None, 0
    advance, point = max(projections, key=lambda projection: projection[0])
    return {"position": point, "advance": round(advance, 1)}, len(projections)


def states_at(traces, time, max_age, project_routes=False, clock=None):
    counts = defaultdict(Counter)
    fresh = defaultdict(list)
    for trace in traces:
        if not active_at(trace, time, clock):
            continue
        if trace.classified_at > time:
            counts["unclassified"]["candidateCount"] += 1
            continue
        group = f"{trace.team}-{trace.lane}"
        counts[group]["candidateCount"] += 1
        observation = estimate_at(trace, time, max_age, project_routes)
        if observation is not None:
            fresh[group].append(observation)
    result = {}
    for team in TEAMS:
        for lane in LANES:
            group = f"{team}-{lane}"
            previous = fresh[group]
            leading, projected = front((point for _, point, _ in previous), lane, team)
            if leading is not None:
                as_of, projected_route = max((at, estimated) for at, point, estimated in previous
                                             if point == leading["position"])
                leading["projectedAlongRoute"] = projected_route
                leading["observedAt"] = as_of
                leading["observationAgeSeconds"] = round(time - as_of, 3)
            result[group] = {
                "candidateCount": counts[group]["candidateCount"],
                "freshPositions": len(previous),
                "withoutFreshPosition": counts[group]["candidateCount"] - len(previous),
                "positionsInLaneCorridor": projected,
                "frontCandidate": leading,
            }
    return {"time": time, "groups": result,
            "createdButNotYetClassified": counts["unclassified"]["candidateCount"]}


def quantiles(values):
    if not values:
        return None
    ordered = sorted(values)
    return {f"p{p}": round(ordered[math.ceil(p * len(ordered) / 100) - 1], 3)
            for p in (50, 90, 95, 99)}


def validate(traces, ages, project_routes=False):
    references = defaultdict(lambda: defaultdict(list))
    for trace in traces:
        for key in trace.keyframes:
            references[(key["time"], frame_clock(key))][(trace.team, trace.lane)].append((trace, key["position"]))
    result = {}
    for age in ages:
        totals = Counter()
        point_errors, front_errors, count_errors = [], [], []
        for (time, clock), groups in sorted(references.items(), key=lambda row: row[0][0]):
            estimate = states_at(traces, time, age, project_routes, clock)["groups"]
            for team in TEAMS:
                for lane in LANES:
                    known = groups[(team, lane)]
                    candidate = estimate[f"{team}-{lane}"]
                    count_errors.append(abs(candidate["candidateCount"] - len(known)))
                    key_points = [point for _, point in known if point is not None]
                    for trace, point in known:
                        if point is None:
                            continue
                        totals["keyframePositions"] += 1
                        previous = estimate_at(trace, time, age, project_routes) if active_at(trace, time, clock) else None
                        if previous is not None:
                            point_errors.append(math.dist(previous[1], point))
                            totals["positionsProjected"] += int(previous[2])
                    expected, _ = front(key_points, lane, team)
                    found = candidate["frontCandidate"]
                    if expected is not None:
                        totals["keyframeFronts"] += 1
                        if found is not None:
                            front_errors.append(abs(found["advance"] - expected["advance"]))
                    elif found is not None:
                        totals["candidateFrontWithoutKeyframeFront"] += 1
        result[str(age)] = {
            "keyframePositions": totals["keyframePositions"],
            "positionsCompared": len(point_errors),
            "positionsProjected": totals["positionsProjected"],
            "positionErrorWorldUnits": quantiles(point_errors),
            "keyframeFronts": totals["keyframeFronts"],
            "frontsCompared": len(front_errors),
            "frontProgressErrorWorldUnits": quantiles(front_errors),
            "candidateFrontWithoutKeyframeFront": totals["candidateFrontWithoutKeyframeFront"],
            "groupCountComparisons": len(count_errors),
            "exactGroupCountMatches": count_errors.count(0),
            "groupCountAbsoluteError": quantiles(count_errors),
        }
    return {"keyframeTimes": len(references), "byMaxObservationAgeSeconds": result}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--at", type=float, action="append", default=[])
    parser.add_argument("--max-age", type=float, default=3)
    parser.add_argument("--project-routes", action="store_true",
                        help="Project earlier commanded routes in optional time samples")
    args = parser.parse_args()
    if any(not math.isfinite(value) or value < 0 for value in [*args.at, args.max_age]):
        parser.error("Use finite non-negative playback times and a finite non-negative observation age")
    results = []
    try:
        for path in args.replays:
            report = audit(path, include_movement=True, details=True)
            data = list(traces(report))
            if not data:
                raise ReplayError("No classified lane minions found")
            gaps = [b - a for trace in data for a, b in zip(trace.times, trace.times[1:]) if b > a]
            results.append({
                "clientBuild": report["clientBuild"],
                "positiveInterObservationGapSeconds": quantiles(gaps),
                "classifiedTraces": len(data),
                "keyframeValidation": validate(data, (1, 3, 5, 10)),
                "projectedKeyframeValidation": validate(data, (1, 3, 5, 10), project_routes=True),
                "samples": [states_at(data, time, args.max_age, args.project_routes) for time in args.at],
            })
    except (OSError, ReplayError) as error:
        parser.error(str(error))
    print(json.dumps(results, indent=2))


if __name__ == "__main__":
    main()
