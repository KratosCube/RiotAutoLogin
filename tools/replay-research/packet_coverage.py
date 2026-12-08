"""Count documented gameplay packet families in profile-compatible ROFL files."""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path

from packet_catalog import DOCUMENTED_FAMILIES, documentation
from rofl_transport import Limits, Replay, ReplayError, iter_blocks


BUILD = "16.23.841.8428"
FINGERPRINT = bytes.fromhex("8bbfcd5af2bc92db")
# Compatibility alias for callers; family membership is documentation coverage,
# never a claim that every observed record has a supported semantic layout.
CHANNEL_ONE = {packet for channel, packet in DOCUMENTED_FAMILIES if channel == 1}


def coverage(paths, include_catalog=False, include_keyframes=False, limits=Limits()):
    paths = list(paths)
    observed = set()
    blocks = 0
    counts, sizes = Counter(), Counter()
    minimum, maximum = {}, {}
    owners = defaultdict(Counter)
    lengths = defaultdict(Counter)
    profile_keys = 0

    def record(kind, block):
        nonlocal profile_keys
        key = (kind, block.channel, block.packet_id)
        count = len(block.payload)
        owner = ('zero' if block.entity_id == 0 else
                 'championRange' if 0x40000151 <= block.entity_id < 0x4000015b else 'other')
        # Bound independent family, length and envelope-class keys across all
        # input files. No entity dictionary, raw bytes or per-record list.
        added = (int(key not in counts) + int(count not in lengths[key])
                 + int(owner not in owners[key]))
        if profile_keys + added > limits.profile_keys:
            raise ReplayError("Packet catalog cardinality limit exceeded")
        profile_keys += added
        counts[key] += 1
        sizes[key] += count
        minimum[key] = min(minimum.get(key, count), count)
        maximum[key] = max(maximum.get(key, count), count)
        owners[key][owner] += 1
        lengths[key][count] += 1

    for path in paths:
        with path.open("rb") as source:
            header = source.read(14)
        with Replay(path, 18, limits=limits, extra_clock=True) as replay:
            if replay.build != BUILD or header[6:14] != FINGERPRINT:
                raise ReplayError("This coverage list applies to the pinned 16.23 replay profile")
            framed = 0
            for chunk in replay.chunks:
                # Decompress and size-check even chunks whose body stays opaque.
                body = replay.read_chunk(chunk)
                if chunk.kind != 1 and not (include_keyframes and chunk.kind == 2):
                    continue
                for block in iter_blocks(body, limits.blocks - framed, extra_clock=True):
                    framed += 1
                    if chunk.kind == 1:
                        observed.add((block.channel, block.packet_id))
                        blocks += 1
                    if include_catalog or (include_keyframes and chunk.kind == 2):
                        record(chunk.kind, block)
    documented = len(observed & DOCUMENTED_FAMILIES)
    result = {
        "replays": len(paths),
        "gameplayBlocks": blocks,
        "distinctGameplayFamilies": len(observed),
        "documentedGameplayFamilies": documented,
        "percentOfGameplayFamilies": round(100 * documented / len(observed), 2) if observed else None,
    }

    def rows(kind):
        return [dict(channel=key[1], packet=key[2], records=counts[key],
                     payloadBytes=sizes[key], minimumLength=minimum[key],
                     maximumLength=maximum[key], ownerClasses=dict(sorted(owners[key].items())),
                     lengthHistogram=[dict(length=size, records=count)
                                      for size, count in sorted(lengths[key].items())],
                     documentation=documentation(key[1:]))
                for key in sorted(counts) if key[0] == kind]

    if include_catalog or include_keyframes:
        result.update(schema="riotautologin-packet-catalog/v1", researchOnly=True,
                      build=BUILD, fingerprint=FINGERPRINT.hex(),
                      catalogSemantics="Counts describe framing only; documentation does not validate these records",
                      ownerClassSemantics="Envelope address buckets only; other does not mean minion",
                      lengthSemantics="Exact payload lengths, not decoded conditional variants")
    if include_catalog:
        result['catalog'] = rows(1)
    if include_keyframes:
        result['keyframeCatalog'] = rows(2)
        result['keyframeBlocks'] = sum(counts[key] for key in counts if key[0] == 2)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--catalog", action="store_true", help="Include aggregate family/size/owner-class counts")
    parser.add_argument("--keyframes", action="store_true", help="Add a separate keyframe catalog without changing gameplay coverage")
    args = parser.parse_args()
    try:
        print(json.dumps(coverage(args.replays, args.catalog, args.keyframes), indent=2))
    except (OSError, ReplayError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
