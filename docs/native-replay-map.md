# Native replay map (developer preview)

> **Maintainer / AI handoff:** [Full ROFL2 protocol atlas and validation history](replay-decoding-handoff.md). This guide describes integration; the atlas describes byte-level decoding, limitations and research next steps.

Open Analytics → Matches → selected match → Open replay map. The viewer tries Documents/League of Legends/Replays, or select a local ROFL manually. No Python or client execution is required. Only the ROFL2 build 16.23.841.8428 / fingerprint 8bbfcd5af2bc92db is supported. Never apply this packet profile to another build. File size, chunk sizes, decoded size and packet counts are bounded; signatures are not cryptographically verified. Roster and duration must match the selected match. No replay or match-specific report is distributed.

The native decoder ports the experimental V10/V11 waypoint groups (96), keyframes and positions (1012), ward placement / end candidates, camp respawn markers and Yuumi attachment correlations. Two offline research matches supported the profile. The C# port has synthetic decoder tests, native Windows UI coverage and aggregate verification on those same local files. Interpolation is not a continuous simulation. Complete camp lifecycles, vision geometry and additional patch profiles remain open. Unknown positions/states are marked. Camp names are matched to older static map anchors, not assumed active outside observed intervals. Champion portrait loading uses the existing Data Dragon cache; map and objective images use public CommunityDragon CDN with visible fallback if unavailable. The map uses documented historical bounds; exact landmark alignment still requires comparison with the original local replays. CI checks the pinned CDN assets and native screenshots. Static building positions are based on the 16.18 map asset extraction from https://github.com/Sir-Teo/web-lol/blob/e17bb830c3d6bb565cbec2260103a77c42801636/docs/reference/rift-layout-source.json . Building kills and plates are mapped from saved Riot API positions, or import the original Match V5 timeline JSON if older cached timelines lack these fields. No API key is needed for local parsing. Nexus destruction and inhibitor respawn remain uncertain. No match-derived building identity heuristic is applied to other games.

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
  observation models reserve space for future work. Complete objectives,
  unseen ward layouts and new patch profiles need separate validation. Existing uncertain inhibitor/Nexus behavior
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
The native verifier reproduced 105 and 100 wards, 30 and 28 camp intervals, and
30 attachments in the Yuumi match. It also found 61 and 50 champion deaths, with
58 and 49 observed respawns. These aggregate results leave detailed position and
timing parity, including the first 40 seconds, to separate checks. Additional
patches require validation of their own profiles.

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


## Embedded viewer, activity markers and drawing

The production viewer is now `ReplayMapView`, a reusable WPF control embedded in
Analytics → Replays. Both the global Open replay action and match-detail Open
replay map action use that host; no separate production window is created.
← Replays returns to the watched folder. Switching Analytics tabs pauses playback;
replacing/closing a viewer cancels decoding and event work. Source generations
continue to prevent stale assets/events from attaching to another replay.

Replay mode hides the unrelated global account/import panels; other Analytics tabs
retain them. The footer keeps playback and the visual event timeline together. Layers opens the optional filter panel
(right side on wider layouts, a bounded scroll area below the map on compact ones).
Clicking a marker shows a short detail strip. Advanced timeline/custom-image
operations remain on Update events' context menu. Hidden filters stay active.

Activity markers are moment events visible from their timestamp for eight seconds,
not a claim that the champion is dead/alive for that interval. CHAMPION_KILL events
use the exact Riot timestamp and victim, joined to the replay by champion/team,
never participantId minus one. Recorded positions get a solid red ×; missing API
positions use a dashed last-known location. Abrupt observation discontinuities
get a dashed ? and an explicitly unconfirmed cause. The base heuristic labels an
arrival only, never a recall/respawn. Stationarity and long gaps create no events.
Seeking backward reconstructs the marker set from immutable observations.

When no Riot kill events are attached, the build-specific C# reader supplies
experimental champion deaths from the ROFL. Victim, killer and time come from the
joined replay packets. Map locations come from the position stream and are marked
uncertain when approximate. The visual timeline can show these events offline,
with an own-player track only where the match perspective is known. A Riot
timeline with kill events takes precedence to avoid duplicate deaths on two clocks.
The portable C# verifier also reports corroborated champion respawns. A known
team-specific packet pattern and two companion messages must agree on player and
both clocks. A nearby recorded fountain position corroborates the signal. The
result records the respawn time and the end of the matched death interval. The
existing map activity presentation is unchanged. The two original files yielded
111 deaths and 107 respawns. The decoder also records corroborated recall
intervals and distinguishes completed channels from interruptions. The verifier
returned 109 completions and 47 interruptions. The verifier also returned 13
corroborated Teleport sequences, with separate times for cast, launch and the
terminal signal. Exact landing coordinates, interrupted Teleport, complete
death timer decoding and executions remain open.

The local decoder also preserves enemy-team visibility changes for champions
and wards. The verifier reproduced 2,968 champion changes and 239 ward
changes, covering 103 wards spotted at least once. These observations describe
whether the hostile team saw the entity. The source of a reveal and its vision
geometry are unknown. The traces are present in the decoded data and cache.

The native reader preserves timestamps and item IDs for observed inventory
additions and updates, including trinket changes. It used the trinket equipped
at placement to corroborate two alternate Farsight signatures and classify the
remaining ward records in the two validation matches. The decoder also applies
slot clears, swaps, and full inventory snapshots in replay order. The offline
verifier reproduced all 140 final slots across the two matches. The decoder
also exposes the recorded gold value on supported item events. This may be
the full shop value, a discounted value or a reward, and must not be used as
the amount spent. Exact gold balances, stack sizes and removal reasons remain
unresolved.

Draw pauses playback and enables drag-to-draw in gold, blue or pink. Undo and Clear
operate on session-only strokes. Points use normalized terrain coordinates, so
resizing and DPI changes preserve alignment. Drawings persist across seeking,
clear when switching ROFL files, and are not saved/exported or written into ROFLs.
Input outside the square terrain is ignored. Caps: 128 strokes, 1024 points per
stroke and 8192 total points; changing tabs releases pointer capture.

## Future patches: validated profile registry

`ReplayDecoderProfiles` dispatches on **both** the exact client build and eight-byte
fingerprint. Each registration names its protocol implementation and cache
revision. Cache identity includes registrations/revisions and replay build; old
or changed profiles cannot silently reuse previously decoded payloads. A newer
build sharing a fingerprint is deliberately rejected until verified. No wildcard
or "try the latest decoder" fallback is enabled.

To add a patch:

1. Collect authorized local ROFLs and record build/fingerprint. Do not commit private
   replays, player identities or match-specific report exports.
2. Compare packet framing, translation codec, entity numbering, waypoint and ward
   layouts, timings, attachment behavior, coordinate calibration and artwork.
3. Run the portable verifier on independent matches; compare opening seconds,
   stationary players, discontinuities, wards/lifetimes and known ground truth.
4. If semantics match, register the new build/fingerprint against the existing
   protocol after validation. Otherwise implement a separately dispatched decoder;
   never route an unrecognized profile to the 16.23 algorithm. Update assets and
   projection alongside the new protocol if required.
5. Add synthetic regression vectors, revise the cache identity as appropriate and
   test native rendering on dev before publishing. Retain the old profile.

Only 16.23.841.8428 remains supported in this change. Future support requires
sample-based validation; the registry is infrastructure, not an automatic decoder
for undiscovered packet formats.

Client download failures now distinguish expired/incompatible replay metadata,
unavailable/error states and metadata that has not confirmed availability. The
app does not force a download when the client has not offered it. Availability
can depend on Riot's replay retention/patch cycle; check the same match's download
button in the League client's history. Live-client validation is still required.

## Match Analytics placement and visual replay timeline

The match viewer now lives at the top of **Analytics → Matches → match detail**,
with the statistics and analysis below it on the same page. Replays is only the
watched-file library. Selecting a known file opens its saved match detail, preferring
the current account perspective when several selected accounts played that match.
A known game outside the current history filters is temporarily revealed for this
explicit open; returning to history restores the filtered list. Unassociated local
files use a neutral viewer under Matches, without borrowing another game's stats
or inventing an account owner. No separate application window is created.

Match-bound file selection validates ID, roster, duration and map before attaching
movement. A wrong file shows an error rather than changing the identity of the
statistics page. The global file chooser/library can still open another supported
replay. Leaving a match disposes its source work; late events/cursors are guarded
by viewer reference, match identity and the existing load generation checks.

`ReplayTimelineEvents` maps recorded CHAMPION_KILL events by **victim**, retaining
original timestamp milliseconds. The account's OwnId defines Your deaths; inspecting
another player does not change it. Other deaths use the victim's blue/red team.
Unknown victims have a separate neutral track. Epic monster takedowns and building/
plate events have separate objective tracks with the existing vector illustrations.
Your deaths have a gold outline/red cross; other victims use team colors. Objectives
use the recorded taking team. No absent events or player perspective are guessed.

`ReplayEventTimeline` is always next to playback and does not require a decoded
ROFL when a saved Riot timeline is available. If events are missing it explains how
to complete match analysis. Update events can also fetch a known match’s events
without first downloading a ROFL. Click a marker to seek; numbered dense groups retain
all source events and cycle them on repeated clicks. Hover gives event details;
Left/Right/Home/End navigates recorded times. Resource plots, the visual timeline,
playback slider and minimap share one time cursor in both directions. Manual seeks
pause playback. The full static event scene is cached; playback redraws only the
cursor/selection, with a bounded number of scene clusters.

Automatic replay API events update this same analysis view only after matching
validation, and reuse the replay-event disk cache. Neutral API parsing does not
erase a known account perspective. This remains a recorded-event timeline, not a
recall detector or an alive/dead simulation. The supported patch profiles and all
existing uncertainty rules are unchanged. Compact layer filters overlay the map
while open, preserving its height alongside the new timeline.

## Replay camera and review order

Normal match review starts with the match summary/player controls and gameplay
statistics; the replay card follows those sections. Explicitly opening a ROFL from
the file library can still scroll to the replay card, as an intentional file-open
action. The map remains on the same Matches detail page.

The floating viewport toolbar provides − / percentage / +, **Fill** and **Fit**.
Fit (100%) shows the entire square terrain. Fill covers the available rectangular
viewport by cropping the square, with panning to explore its edges; it never
stretches the map. Scale is limited to 1–6× relative to Fit. Ctrl + wheel zooms at
the pointer; ordinary wheel input is left to the review page. Drag to pan when
zoomed, or right-drag to pan while Draw is active. +/− and 0 work with map focus;
arrow keys pan when enlarged. Click selection is deferred until mouse-up and a
pan gesture does not select a champion accidentally. Zoom is reset for a new file,
preserved through seeking/resizing, and does not change the playback cursor.

`ReplayMapViewport` is the shared square transform used by terrain, world markers,
ward positions, trails, hit targets and normalized annotation coordinates. Each
axis clamps panning to terrain boundaries, or stays centered when the map is smaller
than that viewport axis. Pointer anchoring is preserved where those bounds allow.
Ink input applies the inverse camera transform and rejects points outside the
visible viewport/terrain. Changing the camera ends a current drawing stroke;
annotations stay attached to their world positions. Capture is released on unload.

Synthetic core checks cover fit/fill, pointer anchoring, pan limits, zoom limits,
resize and invertible ink coordinates. Native WPF checks use the actual toolbar,
verify champion hit tests after zoom/pan, drawing alignment, full-map reset and
review section ordering. CI retains replay-map-zoom-preview.png and
replay-map-review-layout-preview.png alongside the existing replay screenshots.

## Space-efficient square replay workspace

At desktop widths, the replay workspace now reserves a **square viewport on the
left** and places playback, seeking, event timeline, drawing tools, optional layers
and selected-object details in a right-hand panel. The square takes the largest
size allowed by the workspace height and a legible right panel (320 logical pixels
minimum). Remaining width belongs to the event panel, rather than empty map margins.
This increases actual full-map size without cropping terrain or requiring zoom.

Below 680 logical pixels of workspace width, the same controls stack underneath.
The smallest 740px desktop test window still has a substantial square beside the
controls; a separate 600px check exercises the stacked fallback.
The compact control panel has a bounded height and local scrolling so expanded
filters cannot replace the map. At desktop widths, filters/drawing/detail changes
only affect the right panel and do not shrink the map. Wheel input at the panel's
scroll boundaries continues to the surrounding match review. Ctrl+wheel zoom and
camera/annotation transforms are unchanged. Reflow retains the replay, time and
camera; it does not fetch/decode the game again. Match summary and gameplay cards
still precede the entire replay workspace.

Native regression checks assert square fit without side letterboxing, right-hand
versus stacked timeline bounds, map height allocation, filter expansion without map
shrinkage, reachable transport controls and camera/data retention through reflow.
CI screenshots retain both compact and desktop layouts in the real WPF control.
