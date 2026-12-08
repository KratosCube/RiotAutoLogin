"""Documentation index, not payload validators or new semantic decoders.

Every entry describes a supported subset. Observing its packet ID or one of its
lengths does not establish that an individual record belongs to that subset.
"""
from copy import deepcopy


HANDOFF = "docs/replay-decoding-handoff.md"
WAVES = "docs/replay-minion-wave-research.md"
IDENTITY = "docs/replay-unit-reference-research.md"
HEALTH = "docs/replay-minion-health-research.md"
CLOCK = "docs/replay-packet309-research.md"


def note(known, unresolved, dependencies, references, scope="gameplay"):
    return dict(validationStatus="documentedSubset", scope=scope,
                knownFields=known, unresolvedFields=unresolved,
                dependencies=dependencies, references=references,
                completePayloadDecoded=False, observedRecordsValidated=False)


# Keep field evidence attached to its own statement, rather than assigning a
# single confidence level to an entire family containing conditional layouts.
NOTES = {
    (1, 117): note(
        ["Identity-bound object reference; gameplay cleanup and keyframe serialization are distinct contexts"],
        ["Other fields; cleanup is not the time of combat death"],
        ["Envelope identity; activity-end/cleanup joins on both clocks and chunk ordering"], [WAVES], "gameplayAndKeyframe"),
    (1, 187): note(
        ["Supported object identity/team and creation timestamp; partial names and ward classes"],
        ["Conditional prefix, general string grammar and remaining object classes"],
        ["Canonical ID matching envelope; object-specific variants; inventory for alternate Farsight names"],
        [HANDOFF, WAVES], "gameplayAndKeyframe"),
    (1, 189): note(
        ["Standard lane-minion creation/presence candidates; identity-bound type candidates"],
        ["Unclassified alternate objects; exact combat state"],
        ["1012 first position; spawn regions; separate creation versus keyframe layouts"], [WAVES], "gameplayAndKeyframe"),
    (1, 530): note(
        ["ID-matched target and partial source association in supported branches"],
        ["Damage amount/type; most non-player sources; general body grammar; exact last-hit credit"],
        ["Field-specific target/source codecs; envelope identity; team and lifecycle context; unread same-frame sources block credit"],
        [HANDOFF, WAVES]),
    (1, 933): note(
        ["Canonical low-ID reference at byte 1 with 255 direct byte labels; envelope cross-check"],
        ["Twenty-byte tail; discriminator bit meanings; final unobserved codec symbol"],
        ["Supported 23/24-byte shape; lifecycle requires separate 189/1197/117 evidence"],
        [IDENTITY], "gameplayAndKeyframe"),
    (1, 1012): note(
        ["Supported spatial tails or complete identity-bound paths", "Sparse candidate maximum/current HP prefix with independently nullable fields"],
        ["Full health codec and semantics; resources/shields; other state variants"],
        ["Field-specific codecs; entity class; 189 live minion presence; independent numerical HP anchors still needed"],
        [HANDOFF, HEALTH], "gameplayAndKeyframe"),
    (1, 1197): note(
        ["Ward/camp end candidates; identity-bound minion activity ends with corroborating cleanup"],
        ["Complete end layout; general source attribution; exact player CS credit"],
        ["Known creation; unique identity/time; 117 cleanup; strict 530 source audit for source candidates"],
        [HANDOFF, WAVES]),
    (2, 96): note(
        ["Uniquely parsed grouped movement: identity, speed, observed first point and commanded route"],
        ["Remaining ambiguous groups; actual travel between observations"],
        ["Complete unique group grammar; ID binding; observations separated from route projection"], [HANDOFF, WAVES]),
    (2, 309): note(
        ["Bytes 2:6: corroborated transport extra-clock copy, byte subtraction 0x7e and LE Float32"],
        ["Discriminator meanings; body boundaries, unit references, stat masks and HP"],
        ["Supported raw discriminator; finite value; bit-exact transport extra-clock comparison"], [CLOCK]),
}


def add(packets, known, unresolved, dependencies, scope="gameplay"):
    for packet in packets:
        NOTES[(1, packet)] = note([known], [unresolved], [dependencies], [HANDOFF], scope)


add([45, 714, 729], "Corroborating recall signatures in supported variants",
    "Other variants; interruption cause; periodic payload semantics",
    "Player/chunk/both clocks; 1143/1025; completion requires fountain observation")
add([111, 356, 607, 978], "Corroborating Teleport phases and opaque repeated target token",
    "Destination, interruption and spell origin", "875/1025; same player/chunk/both clocks; full phase sequence")
add([66, 696], "Supported viewing-team visibility enter/exit selectors",
    "Reveal source; vision geometry; unknown initial states",
    "Exact two-byte payload; unit identity; ordered transitions; lifetime", "gameplayAndKeyframe")
add([67, 1183], "Paired champion death state and partial canonical credited-killer reference",
    "Complete timer codec; executions and general non-champion killers",
    "Victim/chunk/both clocks; positive 700 death ordinal; enemy team")
add([172, 557, 47, 947], "Corroborating structure destruction signatures in supported cohorts",
    "Other variants; inhibitor respawns",
    "Structure class and defending team; exact entity/chunk/both clocks; 1012/66")
add([226, 797, 840], "Inventory swap, slot clear or supported item-ID/slot update",
    "Operation reason, gold balance, quantities; item value is not gold spent",
    "Conditional slot/item codecs; observed operation order; full inventory snapshots")
add([415, 1214], "Supported full inventory snapshot; 415 also participates in respawn triplets",
    "Other fields and variants", "Inventory grammar; respawn separately needs 1098/631 and position")
add([270, 338, 1143], "Context-specific ward owner/reward/placement or cast corroborating signatures",
    "General reward/XP/CS semantics; other casts",
    "Context-specific 187/1012/1197 or recall joins; exact chunk/both clocks; no proximity-only CS assignment")
add([631, 1098], "Corroborating champion respawn markers in supported triplets",
    "Opaque marker fields; alternative resurrection mechanics",
    "415; confirmed death; unique marker and subsequent fountain position")
add([700], "Partial K/A/D counters, body order K,A,D; native death ordinal",
    "Unknown selectors or symbols; other variants",
    "Field-specific tables; monotonicity and metadata checks; death association")
add([758, 882], "Candidate Yuumi attachment/detachment and host signatures",
    "Other attachment mechanics; ambiguous host releases",
    "Unique allied host; 1025; non-overlapping intervals; no nearest-position host assignment")
add([875], "Context-specific Teleport cast and turret-plate effect signatures",
    "Other effects; plate effect may repeat or be absent",
    "Teleport phase sequence or separate primary 1182/410 plate evidence")
add([944], "Supported opening-keyframe structure geometry coordinates",
    "Other variants; inhibitor positions", "Separate spatial codec; exact geometry-entity binding", "openingKeyframe")
add([1011], "Research champion level events with supported inline/dynamic selectors",
    "Other entity classes; unknown selectors", "Champion identity; partial level table; metadata cross-checks")
add([1025], "Context-specific recall, Teleport and attachment corroborating variants",
    "General payload grammar and other status effects", "Respective complete multi-packet phase joins")
add([410, 1182], "Supported paired cumulative turret plate counts; 1182 snapshot corroboration",
    "Other widths; gold beneficiaries; nexus/fountain plate states",
    "Matching 17-byte gameplay cohorts; entity/chunk/both clocks; independent keyframe check")

DOCUMENTED_FAMILIES = frozenset(NOTES)


def documentation(key):
    """Return isolated metadata; never classify/validate the observed payload."""
    return deepcopy(NOTES.get(key, dict(
        validationStatus="undocumented", scope="unknown", knownFields=[],
        unresolvedFields=["Payload grammar and gameplay semantics"],
        dependencies=[], references=[], completePayloadDecoded=False,
        observedRecordsValidated=False)))
