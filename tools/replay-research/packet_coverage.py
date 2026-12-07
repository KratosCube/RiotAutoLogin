"""Count documented gameplay packet families in profile-compatible ROFL files."""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path

from rofl_transport import Replay, ReplayError


BUILD = "16.23.841.8428"
FINGERPRINT = bytes.fromhex("8bbfcd5af2bc92db")
# At least one field or corroborating cue is documented in the protocol
# handoff. This list says nothing about other fields or payload variants.
CHANNEL_ONE = {
    45, 47, 66, 67, 111, 172, 187, 189, 226, 270, 338, 356, 410, 415, 530, 557,
    607, 631, 696, 700, 714, 729, 758, 797, 840, 875, 882, 933, 944, 947, 978,
    1011, 1012, 1025, 1098, 1143, 1182, 1183, 1197, 1214,
}
DOCUMENTED_FAMILIES = {(1, packet) for packet in CHANNEL_ONE} | {(2, 96), (2, 309)}


def coverage(paths, include_catalog=False):
    observed = set()
    blocks = 0
    counts, sizes = Counter(), Counter()
    minimum, maximum = {}, {}
    owners = defaultdict(Counter)
    for path in paths:
        with path.open("rb") as source:
            header = source.read(14)
        with Replay(path, 18, extra_clock=True) as replay:
            if replay.build != BUILD or header[6:14] != FINGERPRINT:
                raise ReplayError("This coverage list applies to the pinned 16.23 replay profile")
            for _, block in replay.game_blocks():
                key = (block.channel, block.packet_id)
                observed.add(key)
                blocks += 1
                if not include_catalog:
                    continue
                count = len(block.payload)
                counts[key] += 1
                sizes[key] += count
                minimum[key] = min(minimum.get(key, count), count)
                maximum[key] = max(maximum.get(key, count), count)
                owner = ('zero' if block.entity_id == 0 else
                         'championRange' if 0x40000151 <= block.entity_id < 0x4000015b else 'other')
                owners[key][owner] += 1
    documented = len(observed & DOCUMENTED_FAMILIES)
    result = {
        "replays": len(paths),
        "gameplayBlocks": blocks,
        "distinctGameplayFamilies": len(observed),
        "documentedGameplayFamilies": documented,
        "percentOfGameplayFamilies": round(100 * documented / len(observed), 2) if observed else None,
    }
    if include_catalog:
        result['catalog'] = [dict(channel=key[0], packet=key[1], records=counts[key],
                                  payloadBytes=sizes[key], minimumLength=minimum[key],
                                  maximumLength=maximum[key], ownerClasses=dict(owners[key]))
                             for key in sorted(counts)]
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    parser.add_argument("--catalog", action="store_true", help="Include aggregate family/size/owner-class counts")
    args = parser.parse_args()
    try:
        print(json.dumps(coverage(args.replays, args.catalog), indent=2))
    except (OSError, ReplayError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
