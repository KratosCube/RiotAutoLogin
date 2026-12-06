"""Count documented gameplay packet families in profile-compatible ROFL files."""
import argparse
import json
from pathlib import Path

from rofl_transport import Replay, ReplayError


BUILD = "16.23.841.8428"
FINGERPRINT = bytes.fromhex("8bbfcd5af2bc92db")
# At least one field or corroborating cue is documented in the protocol
# handoff. This list says nothing about other fields or payload variants.
CHANNEL_ONE = {
    45, 47, 66, 67, 111, 172, 187, 226, 270, 338, 356, 410, 415, 530, 557,
    607, 631, 696, 700, 714, 729, 758, 797, 840, 875, 882, 944, 947, 978,
    1011, 1012, 1025, 1098, 1143, 1182, 1183, 1197, 1214,
}
DOCUMENTED_FAMILIES = {(1, packet) for packet in CHANNEL_ONE} | {(2, 96)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("replays", type=Path, nargs="+")
    args = parser.parse_args()
    observed = set()
    blocks = 0
    for path in args.replays:
        try:
            with path.open("rb") as source:
                header = source.read(14)
            with Replay(path, 18, extra_clock=True) as replay:
                if replay.build != BUILD or header[6:14] != FINGERPRINT:
                    raise ReplayError("This coverage list applies to the pinned 16.23 replay profile")
                for _, block in replay.game_blocks():
                    observed.add((block.channel, block.packet_id))
                    blocks += 1
        except (OSError, ReplayError) as error:
            parser.error(str(error))

    documented = len(observed & DOCUMENTED_FAMILIES)
    print(json.dumps({
        "replays": len(args.replays),
        "gameplayBlocks": blocks,
        "distinctGameplayFamilies": len(observed),
        "documentedGameplayFamilies": documented,
        "percentOfGameplayFamilies": round(100 * documented / len(observed), 2) if observed else None,
    }, indent=2))


if __name__ == "__main__":
    main()
