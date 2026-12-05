# Native replay map (developer preview)

> **Maintainer / AI handoff:** [Full ROFL2 protocol atlas and validation history](replay-decoding-handoff.md). This guide describes integration; the atlas describes byte-level decoding, limitations and research next steps.

Open Analytics → Matches → selected match → Open replay map. The viewer tries Documents/League of Legends/Replays, or select a local ROFL manually. No Python or client execution is required. Only the ROFL2 build 16.23.841.8428 / fingerprint 8bbfcd5af2bc92db is supported. Never apply this packet profile to another build. File size, chunk sizes, decoded size and packet counts are bounded; signatures are not cryptographically verified. Roster and duration must match the selected match. No replay or match-specific report is distributed.

The native decoder ports the experimental V10/V11 waypoint groups (96), keyframes and positions (1012), ward placement / end candidates, camp respawn markers and Yuumi attachment correlations. Two offline research matches supported the profile, and the C# port now has synthetic decoder and native Windows UI coverage; comparison with the same local files is still required. Interpolation is not a continuous simulation. Death/recall, exact missing camp lifecycles, vision geometry and new patch profiles are not implemented. Unknown positions/states are marked. Camp names are matched to older static map anchors, not assumed active outside observed intervals. Champion portrait loading uses the existing Data Dragon cache; map and objective images use public CommunityDragon CDN with visible fallback if unavailable. The map uses documented historical bounds; exact landmark alignment still requires comparison with the original local replays. CI checks the pinned CDN assets and native screenshots. Static building positions are based on the 16.18 map asset extraction from https://github.com/Sir-Teo/web-lol/blob/e17bb830c3d6bb565cbec2260103a77c42801636/docs/reference/rift-layout-source.json . Building kills and plates are mapped from saved Riot API positions, or import the original Match V5 timeline JSON if older cached timelines lack these fields. No API key is needed for local parsing. Nexus destruction and inhibitor respawn remain uncertain. No match-derived building identity heuristic is applied to other games.

Research format reference: https://github.com/Toastaspiring/ROFL-X/blob/88954be66da506f188fbd134944fdfd8334ad846/src/rofl/block.rs and https://github.com/Toastaspiring/ROFL-X/blob/main/src/packet/handlers/waypoints.rs (movement layout). Implementation is independent. The build-specific numerical profile is included; private replay samples, names of accounts and report exports are not included.

## Native integration hardening (December 2026)

- The viewer uses the native Analytics theme, square aspect-preserving rendering,
  a compact layout with details below the map after selection, playback from 0.5× to 20×, ±30s,
  independent champion/ward/camp/objective/building layers and player/team filters.
  Selection details follow the time cursor. Ward history includes recorded lifetime.
- Opening keyframes are shown at their recorded time. The viewer never backfills
  future observations into the first second. Stationary players retain their last
  known position, with a dashed border; uncertain positions are visible by default
  and can be hidden explicitly. Only plausible observation gaps up to four seconds
  interpolate. Large corrections snap. Opening waypoint projections stay uncertain.
- Both sides' six camp anchors remain visible, dimmed when their state is unknown.
  Only an observed, bounded respawn interval gets a countdown. Dragon has a separate
  objective layer. No unsupported epic objective lifecycle is synthesized.
- Correct CommunityDragon buff portrait names are `bluesentinel_circle.png` and
  `brambleback_circle.png`. Terrain and monster assets are pinned to 16.23 and reuse
  the existing image cache, with at most four concurrent replay-asset downloads.
  The map is the verified `game/assets/maps/info/map11/2dlevelminimap_base_baron1.png`
  from the supported 16.23 client assets. The older `game/levels/map11/info/2dlevelminimap.png`
  location is absent in this patch (404), so it is not used. There is no old Data Dragon fallback. A
  missing texture is identified visibly. Historical projection bounds remain a
  profile calibration, not proof of pixel-perfect alignment for every landmark.
  Markers scale with the map in compact windows. The header shares one row with
  file controls; compact windows reserve the detail card for a selected object.
  Clicking the timeline pauses playback for inspection. Custom map images are
  decoded off the UI thread, bounded to 2048 pixels and must be square.
- Replay discovery accepts hyphens/underscores and case variants in the standard
  Documents/League of Legends/Replays directory, on EUNE and other platforms too.
  Custom replay folders use the native file chooser. It does not recursively scan
  Documents or depend on a running client.
- Decoded JSON is compressed locally in the build channel's `ReplayMaps` cache.
  The SHA-256 of the entire replay, decoder schema, selected match identity, roster,
  map and duration form the key. Cache failures fall back to decoding; sources are
  never changed. The cache keeps eight matches, caps stored/read sizes, validates
  data on read, and serializes concurrent decodes to bound peak memory.
- `ReplayEvidence`, source tags and nullable objective/champion-status/building
  observation models reserve space for future work. Farsight classification,
  champion death/respawn/recall/teleport, complete objectives and new patch profiles
  are deliberately not implemented. Existing uncertain inhibitor/Nexus behavior
  remains explicitly uncertain. Plates show recorded losses, not an invented
  remaining count when complete evidence is absent.

### Regression coverage and remaining validation

`ReplayMapFixture` generates a synthetic ROFL2 with ten opening keyframes, a
packet-96 route, a joined ward placement/end and a camp respawn interval. C# checks
exercise both raw and Zstd chunks, interpolation, jumps, initial positions, missing
observations, platform identity, cancellation, corrupt-cache recovery and disk-cache
reuse. These are native tests, not a Python runtime requirement.

Windows UI checks render the actual native map at compact/wide window sizes, verify
all ten players, attachment display, filters and reversible seeking through ward
and building events. CI validates the eight pinned game-asset URLs and retains
`replay-map-*-preview.png` screenshots. The attachment in this fixture is synthetic;
its portrait stand-in is test-only. Existing portrait fixtures are reused.

No private ROFL inputs from the two historical research matches are committed.
Synthetic regression coverage does **not** establish native parity with those
matches. Before merging into stable, compare the C# output and positions against
those same local files and the historical HTML/decoder output, especially first
40 seconds, Yuumi intervals and ward counts/lifetimes. No new patch is supported
until its full profile has independent validation.


### Replay selection and visible failures

Open the Analytics detail for the same game as the ROFL. A replay named
`EUN1-123.rofl` belongs to Analytics match `EUN1_123`; it cannot be attached to a
different match. The chooser suggests the expected filename. Wrong-game errors
show that filename and explain selecting the corresponding Analytics match.
Identity, roster and duration checks remain enforced to avoid mixing another
replay with the selected game's Riot timeline.

Loading now has a central progress card and cancellation. Failure is shown in a
prominent card with an actionable explanation, not only the muted header text.
Version failures show the actual and supported League builds, without exposing
packet IDs or fingerprints. A new selection supersedes previous background reads
and automatic discovery. Native UI checks exercise the real asynchronous loading
path, visible wrong-match/build errors, overlapping requests and recovery.

## Standalone ROFL opening

Analytics now has **Open replay** next to its import controls. It works without
selecting a match, account history or a running League client. The replay viewer's
own Open replay button also opens any supported local SR replay, replacing the
old game context. Header/footer inspection derives roster and duration locally;
version/fingerprint checks still run before decoding. It does not merely disable
the mismatch guard or combine another replay with the previous game's timeline.

A canonical platform/game filename supplies the optional match ID. Renamed files
also open locally, with no guessed ID. Saved API data attaches only on matching ID,
team/champion roster, compatible duration and SR map context. Otherwise building
states stay unknown. Importing a raw timeline requires an identifiable source ID and matched saved
player data, so its participant IDs and own-player summary are not guessed.
Old imported/saved events are cleared whenever a new replay is selected.

ROFL2 footer metadata here does not contain a reliable map ID, queue, date or own
player. These remain unknown in the local context; the renderer explicitly uses a
**Summoner's Rift view**, not automatic support for other maps. Known saved games
from another map are rejected. The decoder profile remains 16.23.841.8428 only.

`RiotAutoLogin.Tests --replay-check <file>` is an offline C# verifier. Its output
contains aggregate counts/times, not account names or PUUIDs. The portable Linux
verifier is built in CI so private local files can be checked without uploading
replays to GitHub. `--replay-smoke` exercises it with a synthetic compressed replay.
The app itself still needs neither this verifier nor Python to open a replay.

This change supersedes the earlier guidance requiring the selected Analytics game
for a manual file open. Explicit match-bound decoder calls still enforce their
identity guard; standalone opening first creates a context from the selected file.

## Automatic discovery, association and Riot events

Analytics → **Replays** watches Documents/League of Legends/Replays by default.
Choose folder supports a custom replay location; folder/watch/download preferences
persist in the separate stable/dev profile. This library is active while its tab
is loaded. A short debounce groups filesystem changes. Missing/partial files retry
on changes or a bounded fallback timer; unchanged valid headers are reused. The
library reads header/footer metadata only, does not copy files, decode full matches
or perform a network scan. Deleted/renamed files update their identity association.
A matching saved game is shown only after the existing ID/roster/duration checks.
The match-detail viewer searches the configured folder automatically.

Opening a supported replay requests **one game detail and one Match-v5 timeline**
when no complete parsed event cache is available. The game's platform prefix picks
its regional API route, independent of the currently logged-in client/account.
The API key is read from existing Settings and never stored in the replay cache.
`RiotApiClient.Shared` provides existing persistent raw cache, cooldowns and budgets.
Parsed event caches are bounded to 64 games and reused without a key/network.
Background folder discovery does not fetch timelines for every replay.

The API detail must match source ID, teams/champions, duration and map 11 before any
API timeline is attached. The parser supports a neutral `OwnId=0` replay context;
no account owner is invented. `MapDetailVersion=1` distinguishes freshly mapped
building/plate fields from old timeline summaries. Per-window cancellation and
source generations prevent late results from attaching to another replay.

The normal **Update events** button retries automatic retrieval. Its context menu
retains manual JSON import as an advanced fallback for known participant contexts;
users do not need to obtain or manage timeline JSON for normal playback. Missing
keys, rejected credentials, network failures and unavailable API games leave local
ROFL playback functional and show a concise events status.

### Optional client downloads

**Auto-download the client's latest game** is off by default. While the Replays
library is open, it checks at a bounded interval and requests at most the newest
completed game of the currently signed-in client. It requires the client's replay
folder to match the watched folder and uses the existing local LCU connection.
It checks phase (avoids in-game/selection), region/platform, current PUUID, the
client's replay metadata state, existing files and prior requests. Account/region
and phase are checked again before POST. It never starts/switches accounts, starts
the client, watches a replay or downloads a historical batch. Accepted requests
remain pending until the client writes a complete file, then discovery picks it up.

LCU operation shape comes from the client-generated API schema:
POST `/lol-replays/v1/rofls/{gameId}/download` with ReplayContextData.componentType.
The configured folder uses GET `/lol-replays/v1/rofls/path`; availability uses GET
`/lol-replays/v1/metadata/{gameId}`. These local interfaces require validation with
an actual signed-in client; synthetic protocol guards are not an end-to-end live
download test. Source references: https://lcu.kebs.dev/ and the existing LCUService.
Riot events: https://developer.riotgames.com/apis (Match-v5).
