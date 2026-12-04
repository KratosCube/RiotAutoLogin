# 🎮 RiotAutoLogin v1.4.0

[![Version](https://img.shields.io/badge/version-1.4.0-blue.svg)](https://github.com/KratosCube/RiotAutoLogin/releases)
[![.NET](https://img.shields.io/badge/.NET-8.0-purple.svg)](https://dotnet.microsoft.com/)
[![Windows](https://img.shields.io/badge/platform-Windows-lightgrey.svg)](https://www.microsoft.com/windows)
[![License](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

A modern, feature-rich application for automating Riot Client logins with secure multi-account management, live stats integration, and automatic updates.

## ✨ Key Features

### 🚀 **Auto-Login System**
- **Quick Login Popup:** Lightning-fast account switching with ESC to close
- **Optimized Performance:** Login times reduced to ~2.5 seconds
- **Smart UI Detection:** Reliable credential filling using UI automation
- **Tray Recovery:** Restores a hidden Riot Client window before signing in

### 📱 **Enhanced User Interface**
- **Modern Dark Theme:** Sleek, eye-friendly design
- **System Tray Integration:** Minimize to tray with custom icon
- **Responsive Design:** Dynamic scaling for different screen sizes
- **Smooth Animations:** Polished hover effects and transitions

### 🔄 **Auto-Update System** *(New in v1.1.0)*
- **GitHub Integration:** Automatic update detection from releases
- **One-Click Updates:** Download and install with progress tracking
- **Version Management:** Smart version comparison and notifications
- **Startup Checks:** Detects releases in the background when the app starts
- **Notification Choice:** Release prompts can be disabled from the prompt or Settings
- **Quiet Releases:** Minor updates remain available through manual checks without startup prompts
- **Smaller Downloads:** Installed versions use compressed packages and binary deltas when possible

### ⚡ **Global Hotkeys** *(New in v1.1.0)*
- **Quick Access:** Customizable keyboard shortcuts
- **System-Wide:** Works even when app is minimized
- **Easy Configuration:** Set your preferred hotkey combinations

### 🔐 **Advanced Security**
- **DPAPI Encryption:** Windows Data Protection API with entropy
- **Local Storage:** All data stays on your machine
- **Secure Memory:** Protected credential handling

### 🎯 **Champion Select Automation**
- **Auto-Pick:** Automatically select your preferred champions
- **Pick-Turn Alert:** Notifies you when your champion pick becomes active
- **Remote Pick:** Enable the phone page in Settings and open its LAN link on the same Wi-Fi. From an eligible lobby, start matchmaking (or a custom game) and accept a found match. Queue time comes from the client. In draft, tap a champion to set your hover, then use the named Lock in or Ban action to confirm. A confirmed ban preview in a timed turn is locked near the end if you have not banned manually. Use the bottom Champions, Picks and Loadout tabs in either phone orientation. Visible teammates link to League of Graphs in Picks. The position selector filters Top / Jungle / Mid / Bot / Support using the client's recommended champion positions. Multi-position champions appear in every matching filter. Unlisted shows champions missing position data; All roles always keeps the full roster available. If position recommendations are unavailable, the filter is disabled without restricting the grid.
  - Before draft, see your party and change to a client-available Solo/Duo, Flex, Normal Draft, ARAM variant or Arena queue. Only the eligible party leader can change it; disabled queues and unsupported party sizes remain unavailable. Starting matchmaking is a separate action.
  - Planning declares through your pending pick action (`completed: false`), even before that action becomes active, and confirms the same action from a fresh client read. It does not send unsupported champion fields to the skin/spell selection resource. Planning uses the actual timer phase: future ban actions cannot turn the hover window into a ban turn. After a confirmed normal pick, the first mobile tab becomes **Chat**; ARAM keeps its champion/bench tab. Team chat is tied to the current draft's actual room, loads only while visible, and preserves unsent text on failure. It never selects a private or stale conversation, and ranked teammate names remain masked.
  - Supported lobbies expose primary/secondary role preferences, including Fill, for every eligible party member. The client must confirm changes. Ready checks show direct **Accept match** and **Decline** controls; responses are tied to the current match and a remote decline cancels delayed auto-accept.
  - Loadout includes a skin gallery with splash previews and a lightweight crossfade. Browse without changing the client; **Use this skin** validates availability for the current champion/draft and reports success only after the client confirms the selected skin. Available skin IDs come from the client; previews use CommunityDragon assets and load on demand. Reduced-motion settings disable the transition.
  - In **Picks**, request role or pick-order swaps using the client's current contracts. Incoming offers stay visible across tabs with Accept/Decline; outgoing offers have Cancel. Roles update from the actual team state. Unsupported swaps are not invented for modes that do not expose them.
  - Dodge uses the server-backed quit operation and verifies that both champion-select sessions have ended, rather than treating a local return to the lobby as a successful dodge. A changed draft, game start or unavailable confirmation produces an error instead of a false success.
  - ARAM Mayhem is recognized by queue 2400 and the client's `KIWI` mode as well as ordinary ARAM; its queue remains subject to client availability and party requirements.
  - ARAM uses the client's actual Champion Cards and shared bench. Tap a card to choose it, or a bench champion to take it. No ordinary hover/lock-in controls are shown. Legacy reroll is offered only when the client explicitly allows it. Arena keeps its own normal selection behavior.
  - The port stays **5055**. On supported Windows networks the displayed address uses the computer name, for example `http://herni-pc.local:5055/`, advertised through native mDNS. Keep the computer name unchanged for a stable link. If your phone/router blocks mDNS, use the IP link; a DHCP reservation on your router keeps that IP stable. The app does not assign a custom `remote-pick` DNS alias or alter router/firewall configuration.
  - Live reads are briefly shared between monitors, champion ownership and rune recommendations are cached, idle polling slows down, and hidden browser tabs stop polling. Rune recommendations load separately from live draft actions. Disabled alerts and auto-accept no longer keep querying the client.
- **Per-Alert Sounds:** Assign a different MP4 or audio file to each alert
- **Flash Warning:** Warns when Flash is on the opposite preferred spell slot

### 📊 **Queue Statistics & Waiting Time**
- The queue switch shows the selected ladder's rank emblem, LP, wins and losses on each Quick Login card. Cards and the shortcut popup include a win-rate bar and percentage. An unknown record or zero games shows a neutral bar. The popup also shows the rank emblem and selected queue. Two full rows fit at 1120 × 760; smaller windows keep additional accounts accessible by scrolling. Additional accounts scroll above the statistics panel. [Preview with eight sample accounts](images/login_tab.png) · [Shortcut popup preview](images/quick_login.png)
- **Opponent average:** Cards and the shortcut popup show the average visible rank of opponents from up to ten completed games in the selected queue. An open League client in the account's region is preferred. When it is closed, in another region or unavailable, the app uses the Riot API key saved in Settings for match history and current enemy ranks. EUW and EUNE accounts can therefore refresh in the same batch. The client searches its latest 100 history entries; the API searches its latest 100 entries in the selected queue. Remakes and unranked opponents are excluded. Tooltips show ranked-opponent coverage, source, refresh time and any recovery action needed. Saved summaries survive restart and service failures. Completed API matches are cached for the session; enemy ranks are cached for 15 minutes within a calculation. Automatic refresh first checks the latest match and reuses the saved opponent sample when no new match was played, including after app restart. Manual refresh recalculates the sample. After a game, only its captured Riot ID and queue are refreshed; delayed history is retried, and an old background result cannot overwrite the post-game sample. API requests share a budget with own-rank refresh and respect server cooldowns, so large batches may take a few minutes. Saving a new API key starts a fresh background refresh. Development keys expire after 24 hours. Master+ uses its shared LP ladder; Riot's hidden MMR remains private. [Riot API keys and limits](https://developer.riotgames.com/docs/portal) · [Riot's explanation of MMR and visible rank](https://support.riotgames.com/en-us/league-of-legends/gameplay/mmr-rank-and-lp)
- **Statistics panel:** Direct Results / Farming / Time controls replace the small arrow navigation. Results show current ranked-period totals. Time shows locally recorded waiting and gameplay. Farming covers all accounts and queues since January 1 of the current calendar year.
- **Annual CS:** In Farming, choose Sync history with a valid Riot API key. Lane minions and jungle monsters count together from January 1 in the PC's local time zone. The counter switches to the new calendar year automatically, including when Farming stays open across midnight. Match history is stored separately and loaded only when Farming opens to keep startup lightweight. Available matches are imported in the background with saved checkpoints; Stop sync pauses the import and the next sync resumes. Duplicate games and duplicate saved Riot IDs do not inflate totals. The + suffix marks an incomplete, stale or partially unavailable import. Riot may not retain every game from the year, so even a finished scan covers available history. CS/min uses imported CS divided by total imported game duration.
- **Today or all time:** On the time page, click Today / All time. Totals cover the selected ranked queue across accounts on this PC.
- **Local history:** Time is recorded while this app runs, including in the tray. It starts with this version's observations, cannot be backfilled from match history, and excludes sleep, client outages and time with the app closed.
- **Loading detection:** LCU game phases are combined with the Live Client game clock, so a mid-game attach or reconnect is not counted as an initial loading screen. Loading is saved once the game clock confirms the start; delayed clock reads subtract gameplay already elapsed. Unconfirmed loading spans are discarded on outages or shutdown. Queue time includes ready checks and time from dodged drafts is retained.
- **Greyscreen:** The selected queue's recent client history is shown separately from ranked-period W/L. A `~` marks estimates where Riot omits death duration; the tooltip explains the sample and estimate.

Ranked 5s uses `RANKED_PREMADE_5x5` (710), Solo/Duo uses `RANKED_SOLO_5x5` (420), and Flex uses `RANKED_FLEX_SR` (440). Refresh reads League-V4 with your configured key. If the weekend entry is missing or the public API is unavailable, an open League client on the saved account's region can look up its full Riot ID and supply its ranked statistics. Missing weekend data keeps the last known result. An account with no result shows dashes until a source reports it. [League client ranked schema](https://github.com/KebsCS/lcu-and-riotclient-api/blob/e8c7cf2ad885f6af82dfcad87be9afa5792dae66/lcu/swagger.json#L63666) · [Riot's Ranked 5s announcement](https://www.leagueoflegends.com/en-us/news/dev/dev-the-return-of-ranked-5s/)

The ten small rank emblems are bundled locally from Riot Games' ranked artwork. [Riot Developer Portal assets](https://developer.riotgames.com/docs/lol#ranked-info_icons-and-emblems)

Performance changes reuse local HTTP connections and per-process authentication, coalesce short gameflow reads, cache Data Dragon versions, bound concurrent rank updates, and avoid recreating account cards for value-only updates. Greyscreen refresh uses one match-history response rather than fetching each match separately.

**Settings:** General, Gameplay, Phone, Alerts, API & data and Updates have separate pages. The Accounts editor uses compact, selectable rows with the account’s region and rank.

**Switching accounts:** Selecting another account first checks the local Riot session. Quoted client command-line arguments are supported. The app requests sign-out and waits for confirmation. It reuses the client on the same server, and closes/restarts Riot after confirmed sign-out when the server changes or cannot be identified. A running game, matchmaking or champion select blocks switching. If logout is unavailable or cannot be confirmed, the app closes League and Riot client processes and starts a fresh sign-in. A bounded forced shutdown handles remaining client processes and briefly respawned renderers. A running game still blocks shutdown; inability to close protected client processes stops credential entry with a message. Only a detected username/password form can receive focus; an empty Riot host window is never restored for credential entry. Live client behavior still needs a Windows smoke test with your Riot Client version.

Windows previews with sample data: [Results](images/login_tab.png) · [Annual farming](images/farming.png) · [Accounts editor](images/accounts_editor.png) · [Update dialog](images/update_dialog.png).

Run the dependency-free behavioral checks with `dotnet run --project RiotAutoLogin.Tests/RiotAutoLogin.Tests.csproj`. The Windows CI workflow also compiles the WPF app. Live Riot-client timing and animation still need a Windows smoke test.


## Smaller updates and release notifications

In **Settings → Gameplay → Persistent Settings**, the app finds the League of Legends `Config` folder from a running client or a standard installation. You can choose the folder yourself for a custom installation. The toggle marks existing `PersistedSettings.json`, `game.cfg` and `input.ini` files read-only, without changing their contents or creating missing files. Turn it off before editing game settings; the folder and preference are remembered across app restarts. Riot documents these files in its [configuration guidance](https://support.riotgames.com/en-us/league-of-legends/performance/minimum-and-recommended-system-requirements) and [input settings guidance](https://support.riotgames.com/en-us/league-of-legends/performance/mouse-and-keyboard-issues).

For a new installation, download **RiotAutoLogin-Setup.zip**, extract it and run **RiotAutoLogin-Setup.exe**. Setup installs for the current Windows user, including the required .NET runtime. There is no separate runtime installation. Accounts, settings and statistics remain in the existing `%AppData%\\RiotClientAutoLogin` directory.

For an existing standalone EXE, **Update & Restart** downloads to a temporary folder under `%LocalAppData%\RiotClientAutoLogin\Updates`, checks its size and SHA-256 digest when provided, then closes the app and replaces the EXE at the exact path it was launched from. The helper restarts the updated app and deletes the staged download. It does not leave an additional copy in Downloads. If the original directory is not writable, the app reports that before closing; if replacement fails afterwards, it preserves the old EXE, restarts it and reports the error at next launch. Downloading an EXE manually in a browser still uses the browser's Downloads folder.

To use smaller future updates, choose **Settings → Updates → Enable smaller updates** separately. This performs a one-time setup, including when the version already matches the release. Use the new Riot Auto Login shortcut afterwards; the old standalone file is left in place because the user explicitly opted into a different install location. An existing Windows startup opt-in is moved to the new application location.

The installed version keeps the previous package and applies binary deltas. Unchanged runtime files do not need to be downloaded again. A missing base, an unavailable/corrupt delta, or a large gap between versions can require a full download. Actual sizes are reported in the release workflow summary. Packages are compressed for transport and extracted during installation, so the installed app does not decompress a giant EXE on every startup.

**RiotAutoLogin-Portable.zip** also supports the updater. Its first update may need a full package to seed the local cache. Keep the entire extracted directory. The versioned standalone `.exe` for older updaters stores its assemblies uncompressed to reduce launch time. This makes that download larger. Delta updates are available after migration.

### Automatic startup

Settings → General → Application Startup has three mutually exclusive choices:

- **Off:** start Riot Auto Login yourself. No watcher runs.
- **Windows sign-in:** open the app when you sign in to Windows, preserving the existing startup behavior.
- **Riot Client:** a small native watcher starts at Windows sign-in and checks for Riot Client root processes every two seconds. It opens the app when Riot Client starts, including when the Riot Client UI opens again while its background service remains running. An existing background service alone at sign-in does not open the app. An already-running Riot Client UI does. Closing Riot Auto Login leaves it closed until another Riot Client start; an existing app instance is reused without a second window.

The watcher starts immediately when you select Riot Client, works only in your Windows session and needs no administrator rights, process auditing or Riot modifications. Switching to Off or Windows sign-in stops it immediately. Only the selected startup mode is registered under your current Windows user. Managed updates rebind the selected mode to the new application path, and uninstall removes the startup registration and stops the watcher. Developer builds use a separate watcher, registration and instance lock.

The native helper is built from `native/StartupWatcher.c` and embedded in both the packaged and standalone app. Building on Windows now also requires the **Desktop development with C++** workload / x64 MSVC Build Tools; the GitHub Windows runner includes it. `scripts/Build-StartupWatcher.ps1` builds it incrementally during normal .NET builds. No native binary is checked into source control.

### Developer previews from a feature branch

After this workflow setup is merged once, open **Actions → Build developer preview → Run workflow**. Enter the feature branch or commit in **source** and write the features to test. The workflow runs checks, builds a self-contained portable app and publishes a `dev-…` GitHub prerelease with `RiotAutoLogin-Developer.zip`. Future feature branches do not need to be merged to produce a test build. Before the initial setup is merged, PR Build checks also retain a developer-preview artifact with the same portable ZIP for testing. The ZIP includes the exact source commit in BUILD.txt.

From stable v1.3.26, use **Settings → Updates → Download and switch to dev** for the analytics preview. The app verifies the download and closes the current build before opening the other one. Optionally copy accounts and the API key on first use; existing developer data is preserved, and automation/startup settings are not copied. The developer app offers **Update developer preview** and **Return to stable** on the same settings page. The current channel's Riot Client watcher pauses during the switch; its saved startup preference resumes when that channel is opened again.

Manual installation remains available: extract the whole developer archive and run RiotAutoLogin.exe after closing the stable app. The title is marked DEV. Test builds use `%AppData%\RiotClientAutoLogin-Dev` and a separate startup registry entry. They do not migrate through the public updater. Public clients ignore prereleases and the development workflow never marks its release as Latest.

After testing and refining the feature, merge the desired code and publish a normal stable release with the existing release workflow below. A developer ZIP is not automatically promoted to a public update.

### Publishing an announced or quiet release

1. Set the stable version in `Directory.Build.props` and update this README's title and badge to match. Merge the changes to `master`.
2. Open **Actions → Build release packages → Run workflow**.
3. Select `master`, enter a new stable tag such as `v1.3.25`, and set **Show an update notification to users**:
   - checked: show a startup prompt once for this version;
   - unchecked: publish a quiet maintenance release, available through **Check for Updates**.
4. Run the workflow. It resolves the source to an exact commit and verifies the tag against `Directory.Build.props`. The complete reusable Windows CI must pass for that commit before release packaging and publication can start. This includes WPF compilation, behavioral regressions, desktop/mobile UI, developer isolation, real full/delta package checks and startup measurements. A failed check blocks publication. The workflow builds the exact existing tag, or creates the new tag from the selected branch after all packages are ready.

`Directory.Build.props` is the single source of application, assembly and file versions. CI rejects a mismatched README title/badge, and release tags must match it. The CI delta test synthesizes a following patch version for test packages only; it never publishes that version. Version literals in updater test fixtures are independent examples.

Publish stable releases through this workflow or by pushing a matching tag. Do not publish an empty stable release first in GitHub's release editor: publication is now the final workflow step, after all checks and uploads. Notification defaults come from `release-policy.json`; this maintenance release defaults to quiet.

Quiet means **no automatic prompt**, not automatic installation. Downloads and installation still require the user's actions. Disabling release notifications in Settings suppresses all startup prompts; manual checks always work.
Startup checks run at most once per day by default. Manual checks bypass that interval.

For tag pushes, `release-policy.json` supplies the default. For an existing release, this marker in its description overrides that default when rerunning the workflow:

```html
<!-- riotautologin:notify=false -->
```

Use `true` for an announced release, or omit the marker to use the configured default. The marker is hidden in the app's changelog. Quiet releases are also marked as not-latest on GitHub to help older clients that only query `/releases/latest`. The per-release prompt policy itself requires this updater version.

The workflow downloads the previous stable package to generate a delta, publishes a full fallback and the new delta, and uploads the update feed last. Do not delete old full/delta assets if you want users who skip versions to retain smaller updates. The first packaged release cannot have a delta.

Setup is deliberately wrapped in a ZIP: old versions select the first `.exe` release asset and would otherwise overwrite themselves with the installer. Do not upload a separate Setup.exe alongside the compatibility EXE.

### Validating the updater

CI builds two real Windows packages, performs three independent delta reconstructions and verifies every payload file without downloading the full package, and checks damaged-delta fallback, missing-base fallback, cached-download reuse and cancellation. It also exercises notification selection, version ordering, same-version migration, checksums and safe installer extraction.

CI also checks the in-place EXE replacement, cleanup and failure recovery on Windows. Before shipping, smoke-test the one-time migration, Windows startup and **Update & Restart** in the app. CI does not exercise an interactive installation or a running Riot Client.


### v1.3.24 maintenance fixes

- API key replacement starts with an empty input; a saved key is described separately and a displayed mask cannot overwrite it.
- Auto-pick locks the champion whose hover succeeded, including the secondary choice, and never locks after both hovers fail.
- Account changes are committed in the UI only after a successful disk write. Read failures preserve the original file, create a recovery copy for malformed JSON when possible, block overwrites and expose reload/folder actions.
- Source, README and release versions agree, and stable publication requires the full Windows CI for the selected commit.
- This release is quiet (`notify=false`); users can install it through a manual update check.


### v1.3.25 startup option

Application Startup now offers Off, Windows sign-in and Riot Client. The Riot Client option uses the small native watcher described above, with update-path migration, separate developer registrations and duplicate-instance prevention.


### Analytics development branch (1.4.0)

The `codex/performance-dashboard` branch adds a dark navigation shell and lazy-loaded Analytics page. Stable releases remain independent. Analytics imports match history in explicit batches of 20, saves each match, and fetches timelines only on demand. Filters, rolling form, comparisons and champion tables read local data. Both teams, item/perk catalogs, objectives, timeline events, and same-role gold/CS/XP differences at 10 and 15 minutes are available in match details. Early-game checkpoints use the nearest saved sample within 15 seconds of the requested time and show its actual timestamp; missing roles, samples or short matches remain unavailable.

All public Riot lookups share successful-response caching, conservative 15/1.1-second and 90/121-second limits, server application/method headers, and Retry-After handling. A key-hash budget ledger coordinates running stable/dev builds with this implementation on the same PC. It does not contain the key. Other apps using your key cannot be coordinated, so server limits and cooldowns still apply. Existing older stable versions do not participate in this ledger. Run one version at a time when testing. Cached match documents are reused by annual CS and opponent statistics; raw response cache is bounded to 128 MiB / 2,000 files during maintenance.

Analytics history, raw responses and Data Dragon catalogs are kept separately from the account file and loaded only when needed. Canceling keeps completed matches; malformed history is preserved and blocks overwriting until recovered. No API key is bundled in a preview. Use Settings to configure your key in the separate developer profile.


Settings → Updates now offers Update developer preview and Return to stable. A first switch from stable can seed accounts and the API key only into a new developer profile; existing dev data stays intact. The launcher checks the exact prerelease asset, SHA-256, source commit, archive paths and isolated build channel before switching after the old process exits.


### v1.3.26 stable preview switch

Stable v1.3.26 adds Settings → Updates → Download and switch to dev. It verifies the analytics release asset, preserves the stable installation, and optionally seeds accounts and the API key only into a new developer profile. Existing developer data is preserved. Automation/startup settings are not copied. The developer app offers an update action and Return to stable. Downloads use GitHub, not the Riot API key.

This stable maintenance release is quiet. Existing users first install v1.3.26 through Check for Updates to get the new switch.


### Analytics Studio: form and personal picks

Analytics has one navigation level: **Overview**, **Matches** and **Picks**. Overview displays CS/min, damage/min, vision/min, kill participation, KDA and win results in six small charts, arranged three across. Hover and keyboard inspection select the same game across all metrics; click any point to open its match. Numeric axes, major/minor grids and explicit legends stay visible. Missing observations break lines. Percentage axes remain at 0–100%, and period comparison is visible directly.

Picks uses only this account's imported games: an explicit queue and role, the selected period/patch, recent form (at most ten games) and actual same-role matchups. Overview's champion filter does not restrict its shortlist. Games shorter than five minutes and duplicate match IDs are excluded. Fewer than five games stay exploratory and cannot displace supported options. Observed win rates include sample counts and 95% Wilson intervals. Ranking shrinks win rate toward the personal queue/role baseline with ten prior games, weights recent form 15%, and bounds the matchup weight below 30%, with no bonus for missing matchup data. The score is a transparent ordering heuristic, not a forecast or global meta statistic. Uncertainty, evidence and reasons appear side by side. No recommendation API requests are made.

### Gameplay review preview

The Matches workspace opens a searchable table of saved games (result, champion/role, date, mode, KDA and duration). Use Review or Enter to open a game and Match history to return. The selected participant is reflected in the title, charts and analysis; Return to my champion restores your account.

Complete match analysis is one explicit action for missing match detail and timeline data. It reuses saved data and the shared raw-response cache, and needs at most one request per missing resource (two for an old match missing both, one for a current match without its timeline, zero on revisits). No background scan of other players is performed.

Role-focused summaries prioritize vision/protection for support, epic monster involvement for jungle, lane resources/XP for solo lanes, and farm/damage/survival for ADC. Gameplay phases and timestamped review moments describe recorded kills/deaths/assists, wards, objective involvement and observed resource changes. They do not infer mechanics, positioning, smite accuracy or the cause of deaths. Non-lane modes do not receive lane advice; unavailable fields remain unknown.

Paired level and total-XP curves compare the selected player with an opponent on the same recorded time axis. Levels use a step curve. Linked gold/CS/XP differences, team economy and a compact game-time control share the same cursor. Hover and keyboard values occupy reserved footers outside the plot. Checkpoints use the nearest saved sample within 15 seconds and show its actual timestamp; distant samples are not relabelled as 10:00/15:00.

The main window supports native edge/corner resizing, a maximize/restore button and title-bar double-click. Dense scoreboards and detailed metrics reflow when the window is narrower.


### Event context and turning points

Moments to review shows up to four prioritized observations. Its optional **Explore events and turning points** inspector contains every detected highlight and an interactive five-lane event atlas: highlights, fights, objectives, vision and build/skills. Team colors and key-event outlines remain visible. Dense events are clustered for rendering; individual records remain in a virtualized chronological feed, including legitimate same-second repeated purchases.

Selecting a moment highlights the actual analysis interval across the full-match charts and opens three local gold/CS/XP lead graphs. Before/after evidence separates each player's earned resources from the relative lead change. This makes cases such as earning gold while losing lane gold advantage explicit. Team gold changes are shown separately. Surrounding events are labelled before/in/after the interval, with scope, category and time-padding filters. Hover details stay outside charts; clicking an event or using the keyboard updates the shared cursor.

Local observations include the largest gold setback and gain, lead reversals within those changes, the largest team gold swing, sampled level 6/11/16 gaps, comparable farming-divergence windows, and player combat followed within 90 seconds by a team/enemy objective. Farming windows require a 2–4 minute interval with no snapshot gap above 2 minutes and are omitted for supports, non-lane modes and different-role comparisons. Nearby event timestamps establish sequence, not causation; ward events have time context, not inferred map proximity. Resources use actual bracketing samples within 90 seconds, with explicit missing-data and sparse-sample states. The inspector reads existing saved timelines only and makes no additional Riot API requests.


### Readable analysis summaries

The context chart heading separates the moment title, analysis window and surrounding-event window. A three-column gold comparison aligns each champion's earned gold and the signed change in relative lead. Its own sample-time caption distinguishes measured resource bounds from the selected event interval. Chart interpretation and calculation details are available through How to read, collapsed initially.

### Champion artwork in Analytics Studio

Compact rounded champion portraits identify history rows, recent games, champion pool and pick evidence, player selectors, the reviewed champion, both scoreboards and local gold comparisons. Text labels stay visible and graphs keep plain backgrounds. Portraits load asynchronously when visible, share in-flight requests, limit CDN downloads to four at once, and reuse the app's disk/memory image cache. A cached champion catalog supports offline revisits; failures back off for five minutes and preserve a fixed-size named fallback. Artwork comes from official Data Dragon and does not use a Riot API key or trigger match prefetch.

### Analytics interaction performance

Charts retain vector scenes (series, axes, grid, legends and interval shading) while cursor and exact-value footers draw separately. The event atlas similarly retains its event clusters and hit targets. New data, comparison settings, interval, size, DPI, culture or theme-brush replacement rebuild the scene; raw samples and missing-data gaps remain unchanged. Arrays assigned to chart/atlas data properties are immutable snapshots.

History search coalesces typing for 140 ms and applies immediately on Enter or a result-filter change. Linked time selection uses binary search; chart labels are shared across the six trends and pick recommendations refresh when the Picks workspace is opened. Aggregate calculations avoid intermediate per-window collections. Imports, parsing and checkpoint writes execute off the UI thread, including synchronous cache hits. JSON persistence streams directly to/from files and retains atomic replacement and rollback behavior; the saved format is unchanged.

Windows CI runs offline stress checks with six charts of 5,000 raw samples, an atlas of 5,000 events and a 5,000-game virtualized history. It records median/p95 drawing time, thread allocations, realized rows, history open/search timings and a memory snapshot in `performance-*-benchmark.json` artifacts. Retained and cold chart renders must be pixel-identical; cursor sweeps must reuse scenes and allocate less than half of cold reconstruction. Timings describe the CI fixtures and drawing-command preparation, not GPU frame rate or a guarantee on every device.

### Charts chosen for the data

Per-game form metrics use independent observation dots with a dashed trailing mean of up to five games. Dense views retain the observed minimum and maximum per pixel column; every raw game remains individually inspectable and clickable. Binary results use a separate W/L strip plus a 0–100% rolling win-rate line, rather than a line jumping between wins and losses. Its readout gives the actual win/sample denominator, including the first partial windows. Dense result cells disclose grouping and show win/loss composition.

Gold, CS and XP leads use diverging areas with a centered, signed zero baseline: blue for the named positive side and peach for the negative side. Areas split at zero crossings and stop at missing observations. Team lead explicitly names Blue/Red; lane/context lead names Player/Opponent. Level comparisons remain stepped, cumulative gold/XP remain paired time curves, player rankings remain horizontal bars and pick win rates retain their Wilson intervals. All types retain native vector-scene caching, linked exact cursors, keyboard/game navigation, readable axes and separate readout footers.

### Visual loadouts and item progression

Compared champion portraits now appear inside level, XP and resource-lead legends, with names/line styles retained. Final items, recorded runes and summoner spells use patch-aware icons with numeric fallbacks for unavailable assets. The two-lane item progression axis shows only the inspected player and chosen opponent on shared game time. It preserves stable same-second duplicates, purchases, sales, removals and both directions of undo; it is transaction history, not reconstructed inventory. Stacks cycle every record and arrow keys browse all changes; selecting a change seeks the common replay cursor. Exact details stay below the axis.

Item/rune/spell catalogs resolve official Data Dragon artwork for the recorded patch and persist with names. Image requests share in-flight work per asset, limit downloads to four, reuse the existing disk/memory cache and decode outside the UI thread. Failed requests back off and leave a stable fallback. New artwork and purchase views use saved match/timeline data and introduce no Riot API requests.

The visual match review also puts champion portraits beside every all-player metric and uses illustrated event cards for participants, items and objectives. Key events are the initial log filter; All events and the existing categories preserve the complete saved chronology. The purchase axis starts with purchases only, uses counts for grouped transactions and expands a shared two-minute interval into individual player/opponent item cards. All item changes restores sales, undo and removals. Objective symbols are shared frozen vectors and artwork uses the static CDN cache. Live resizing keeps chart heights in stable bands and delays rebuilding off-screen chart/timeline scenes until they re-enter the viewport; exact axes and hit targets are rebuilt at the new size.

In the developer app, **Settings → Updates → Copy accounts from stable** adds missing accounts from the stable profile to an independent dev file. Existing developer credentials win on duplicate login/Riot ID; an API key is copied only when its dev file is absent. Before replacing an existing dev account list, its exact previous contents are backed up in the dev data folder. Stable files are read-only: importing, editing or deleting the copy never syncs back. Startup/automation settings and large history caches are not imported. Copying is explicit and repeatable; malformed/locked files report a failure instead of clearing accounts. The first-use switch also handles an already-created dev settings folder.

Analytics can combine multiple accounts: open **Accounts**, check the profiles and choose **Apply selection**. The choice is remembered, including an explicit empty selection. Overview, match history, champion pool and personal pick evidence use the selected accounts together. Account names identify history rows and reviewed games. A match/player pair is counted once across duplicate histories; when two selected players share a match, both performances remain available and the distinct-match count is shown separately. Saved timelines with all participants can be reused across those perspectives, while legacy lane-only data stays with its original owner. Damaged histories are reported and excluded without being overwritten.

Changing checkboxes loads local files only. **Sync selected · 20 total** and older-game imports divide a single batch of at most 20 game entries across selected accounts and run sequentially through the existing shared Riot cache/budget. Accounts keep separate checkpoints and files, and batch order rotates fairly. Complete match analysis targets the owning account of the selected row. Combined projections are never persisted over individual account histories.


### Responsive analytics polish and vision evidence

Analytics uses consistent spacing and readable secondary labels, with chart groups, KPIs, loadouts and pick evidence adapting to each section's available width. Narrow windows put the app navigation above the content. The native window can shrink to 960 × 640 DIPs (or the current monitor work area), and initial sizing accounts for display scaling. The app declares per-monitor DPI awareness. Guidance and the complete event log are optional; critical sample sizes, account attribution, missing-data markers and actual timestamps remain visible. In compact history, Mode and CS/min move out of the table; the match review retains both values.

**Vision activity** in a saved match review compares the inspected player and chosen opponent with paired bars for wards placed and cleared in five-minute intervals. Short final intervals retain their actual end time. Each metric shares a scale across both players and all intervals. The objective list shows ward events in the preceding 90 seconds and opens that exact interval in the linked event explorer. No new Riot API requests are made for this view.

These are recorded ward events, not active wards or map coverage. Match timelines do not supply reliable ward coordinates, ward identities/lifetimes or a time series of vision score. Player snapshot positions must not be relabelled as ward positions. Events before an objective may have happened elsewhere; activity does not prove objective setup or causation. Final vision score/minute and control wards **bought** remain separate match statistics. See the [open Riot ward-position request](https://github.com/RiotGames/developer-relations/issues/160).

Windows CI checks the native 960 × 640 shell plus six WPF content layouts from 620 to 1640 DIPs at 100%, 125%, 150% and 200% DPI. DPI-aware off-screen rendering covers layout, wrapping and raster output; moving a live window between physical monitors still needs a device smoke test. Existing dense-reference, cached drawing, virtualization, resize and packaging checks continue to run.


### Consistent analytics edges and objective markers

All three analytics workspaces use the same 12 DIP content-to-scrollbar gutter. Comparison grids own the gaps between equal-width cards; cards no longer add a trailing right margin, so grouped charts and full-width panels share the same right edge. Windows geometry checks cover these edges and internal gaps across the DPI matrix.

The marks above economy plots represent epic-monster takedowns and destroyed buildings. They now occupy a labelled event strip: diamonds for monsters, squares for buildings, blue/red for the taking team, neutral for unknown or mixed-team groups. Dense markers retain every underlying event. Hover shows the event context below the chart; selecting a marker opens the exact event time in the existing explorer without API requests.

A replay ward-map importer was [investigated](docs/replay-vision-research.md). A patch-specific decoder exists, but exact client compatibility and ward removal/expiration evidence require validation on a real replay. This release does not claim an active-ward map or silently substitute player positions for wards.
