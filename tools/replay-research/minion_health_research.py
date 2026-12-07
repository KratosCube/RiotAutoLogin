"""Sparse, partial minion health-prefix observations for the exact 16.23 profile.

No missing byte label is inferred and no candidate full codec is applied.
Equal encoded words are recorded; a numeric relation beyond direct labels
requires an explicit, optional shared-codec hypothesis.
"""
from __future__ import annotations

import argparse
from collections import Counter
import json
from pathlib import Path

from champion_health_research import CORPUS_BYTE_LABELS, OPENING_BYTE_LABELS, decode_prefix, partial_float
from minion_lifecycle_research import clock_before
from minion_wave_research import BUILD, FINGERPRINT, Clock, position_codec, scan
from rofl_transport import Replay, ReplayError, iter_blocks


def positive_finite_word(raw, labels):
    value = partial_float(raw, labels)
    if value is not None:
        return value > 0
    # In LE Float32, a known high byte in 01..7e fixes a positive sign and
    # an exponent strictly between zero and 255 regardless of unknown bits.
    high = labels.get(raw[3]) if len(raw) == 4 else None
    return high is not None and 1 <= high <= 0x7e


def health_fields(prefix, labels=CORPUS_BYTE_LABELS, shared_codec_hypothesis=False):
    fields = decode_prefix(prefix, labels)
    if fields is None:
        return None
    maximum, current = fields.maximum_candidate, fields.current_candidate
    equal_words = prefix[2:6] == prefix[10:14]
    fraction = deficit = basis = None
    contradictory = maximum is not None and current is not None and current > maximum
    if maximum is not None and current is not None and maximum > 0 and not contradictory:
        fraction, deficit, basis = current / maximum, maximum - current, "coveredFields"
    elif shared_codec_hypothesis and equal_words and positive_finite_word(prefix[2:6], labels):
        fraction, basis = 1.0, "equalPositiveEncodedFields"
    return {
        "maximumHpCandidate": maximum, "currentHpCandidate": current,
        "maximumHpEvidence": "candidate" if maximum is not None else "unknown",
        "currentHpEvidence": "candidate" if current is not None else "unknown",
        "relativeHpCandidate": fraction, "relativeHpBasis": basis,
        "relativeHpEvidence": ("candidate" if basis == "equalPositiveEncodedFields" else
                               "reconstructed" if fraction is not None else "unknown"),
        "sharedUnknownByteMappingsAssumed": basis == "equalPositiveEncodedFields",
        "deficitCandidate": deficit,
        "equalEncodedFields": equal_words,
        "encodedRelationEvidence": "recorded",
        "coveredFieldOrderConflict": contradictory,
        "fieldSemanticsEvidence": "candidate",
    }


def lifecycle_context(minion, at):
    if clock_before(at, minion.start):
        return "beforeRecordedCreation"
    if len(minion.ends) != 1:
        return "noUniqueEndBound"
    if minion.ends[0] == at:
        return "sameFrameAsActivityEnd"
    return "afterActivityEnd" if clock_before(minion.ends[0], at) else "beforeActivityEnd"


def audit_records(records, minions, labels=CORPUS_BYTE_LABELS, details=False, limit=200000,
                  shared_codec_hypothesis=False):
    groups, counts = {}, Counter()
    for kind, at, entity, payload in records:
        if entity not in minions:
            continue
        counts["stateRecords"] += 1
        if len(payload) < 14 or bytes(payload[:2]) != b"\xbf\x74":
            counts["unsupportedPrefixes"] += 1
            continue
        key = entity, kind, at
        prefix = bytes(payload[:14])
        if key not in groups:
            if len(groups) >= limit:
                raise ReplayError("Minion health observation budget exceeded")
            groups[key] = [prefix, 1, False]
        else:
            groups[key][1] += 1
            groups[key][2] |= groups[key][0] != prefix

    live_keys = {(entity, at) for entity, minion in minions.items() for at, _ in minion.snapshots}
    aliases = {entity: index + 1 for index, entity in enumerate(minions)}
    contexts = {}
    events = []
    for (entity, kind, at), (prefix, repeat, conflict) in groups.items():
        minion = minions[entity]
        initial = minion.initial[0] if minion.initial else None
        context = ("initialState" if kind == 1 and at == initial else
                   "otherGameplayState" if kind == 1 else
                   "liveKeyframe" if (entity, at) in live_keys else "keyframeWithoutLivePresence")
        totals = contexts.setdefault(context, Counter())
        totals["samples"] += 1
        counts["duplicateSupportedRecords"] += repeat - 1
        life = lifecycle_context(minion, at)
        if life in ("beforeRecordedCreation", "afterActivityEnd"):
            counts["samplesOutsideCandidateActivityBounds"] += 1
        fields = None if conflict else health_fields(prefix, labels, shared_codec_hypothesis)
        opening = groups.get((entity, 1, initial)) if initial is not None else None
        maximum_matches_opening = None
        if fields is None:
            totals["conflictingPrefixes"] += 1
        else:
            maximum, current = fields["maximumHpCandidate"], fields["currentHpCandidate"]
            totals["maximumCovered"] += maximum is not None
            totals["currentCovered"] += current is not None
            totals["bothCovered"] += maximum is not None and current is not None
            totals["relativeHpAvailable"] += fields["relativeHpCandidate"] is not None
            totals["relativeHpFromEncodedEqualityOnly"] += fields["relativeHpBasis"] == "equalPositiveEncodedFields"
            totals["equalEncodedFields"] += fields["equalEncodedFields"]
            totals["coveredFieldOrderConflicts"] += fields["coveredFieldOrderConflict"]
            totals["coveredDeficitSamples"] += fields["deficitCandidate"] is not None and fields["deficitCandidate"] > 0
            totals["reservedWordMatchesEncodedZero"] += prefix[6:10] == bytes([0xf5]) * 4
            if opening is not None and not opening[2]:
                maximum_matches_opening = prefix[2:6] == opening[0][2:6]
                totals["maximumMatchesOpeningEncoding"] += maximum_matches_opening
        if details:
            events.append({
                "minion": aliases[entity], "time": at.time, "extraClock": at.extra,
                "chunk": at.chunk, "context": context, "lifecycleContext": life,
                "kindCandidate": (minion.identity.kind_candidate if minion.identity and
                                  not minion.identity_conflict else None),
                "recordCount": repeat,
                "status": "conflictingPrefixes" if conflict else "partialPrefix",
                "maximumMatchesOpeningEncoding": maximum_matches_opening,
                "fields": fields,
            })
    result = {
        "schema": "riotautologin-minion-health-research/v1", "researchOnly": True,
        "build": BUILD, "fingerprint": FINGERPRINT.hex(), "directByteLabels": len(labels),
        "knownLaneMinions": len(minions), "counts": dict(sorted(counts.items())),
        "byContext": {context: dict(sorted(values.items())) for context, values in sorted(contexts.items())},
        "continuousHealthAvailable": False, "damageAmountsDecoded": False,
        "newByteLabelsInferred": 0,
        "sharedCodecHypothesisEnabled": shared_codec_hypothesis,
    }
    if details:
        result["events"] = events
    return result


def research(path, labels=CORPUS_BYTE_LABELS, details=False, shared_codec_hypothesis=False):
    with path.open("rb") as stream:
        header = stream.read(14)
    with Replay(path, 18, extra_clock=True) as replay:
        if replay.build != BUILD or header[6:14] != FINGERPRINT:
            raise ReplayError("Minion health research requires the exact pinned build and fingerprint")
        minions, _, _ = scan(replay, position_codec(), include_movement=False)

        def records():
            blocks = 0
            for chunk in replay.chunks:
                if chunk.kind not in (1, 2):
                    continue
                for block in iter_blocks(replay.read_chunk(chunk), replay.limits.blocks - blocks, True):
                    blocks += 1
                    if block.channel == 1 and block.packet_id == 1012 and block.timestamp >= 0:
                        yield (chunk.kind, Clock(chunk.sequence, block.timestamp, block.extra_clock),
                               block.entity_id, block.payload)

        return audit_records(records(), minions, labels, details, replay.limits.profile_keys,
                             shared_codec_hypothesis)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--original-labels", action="store_true", help="Use the original 17 champion opening labels")
    parser.add_argument("--details", action="store_true", help="Include anonymous, timestamped partial observations")
    parser.add_argument("--shared-codec-hypothesis", action="store_true",
                        help="Research only: infer equal-field fractions assuming shared unknown byte mappings")
    args = parser.parse_args()
    labels = OPENING_BYTE_LABELS if args.original_labels else CORPUS_BYTE_LABELS
    try:
        print(json.dumps([research(path, labels, args.details, args.shared_codec_hypothesis)
                          for path in args.replays], indent=2))
    except (OSError, ReplayError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
