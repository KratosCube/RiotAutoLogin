# Quick Login account cards

## Trying few-account layouts in DEV

In **Quick Login → Choose an account → DEV · Preview**, select **1 account**,
**2 accounts** or **3 accounts**. The chooser temporarily displays the first N
saved accounts, using their real artwork and login actions. Select **All accounts**
to restore the full chooser. A count beside the selector identifies the preview.

This developer-only control does not delete accounts, change credentials, limit
the hotkey popup, alter statistics or write a preference. It starts at All accounts
in every new main window. Account refreshes retain the active preview and use the
current saved list; selecting three when only one remains displays one. Stable
builds hide and ignore this control. Native tests exercise the real developer
build and confirm that the saved account file stays byte-for-byte unchanged.

## Layout and artwork

The chooser uses one, two or three wide artwork cards for up to three saved
accounts. Additional accounts use a compact four-column grid where space permits.
The artwork header adapts to the actual scroll viewport height; account statistics
remain inside the card and the reserved bottom summary stays outside the scroller.
Narrow layouts reduce the column count and scroll rather than overlap cards.

The whole card is a normal WPF Button: mouse, keyboard and accessibility activation
use the existing login/switching flow. The name, Riot ID, region, selected queue's
rank emblem, opponent-rank estimate, LP, wins/losses and win-rate graphic remain
available. Keyboard focus has an accent outline. Decorative artwork never handles
input. Horizontal shading protects the identity text and a vertical fade blends
the image into the statistics area without adding explanatory text.

Artwork priority:

1. The account's existing custom image, decoded to at most 768px wide.
2. Classic splash artwork for the most played champion in that account's saved
   Analytics history, across the imported queues. Only the recorded owning player
   counts. The tooltip states the saved sample; this is not a lifetime claim.
3. The normal card background when neither source is available.

Saved history contains champion usage but no skin usage. No favourite skin is
inferred from rank, ownership, a hover or the latest selection. Users can already
choose a skin illustration as their custom account image. Splash assets follow
[Riot's Data Dragon format](https://developer.riotgames.com/docs/lol#data-dragon_data-assets_champions).
They share the portrait catalog and the application's persistent image cache.

Only visible showcase controls request images. Work starts after the initial
render priority, outside the UI thread, with serialized local file reads, bounded
eight-entry task/image reuse and file stamps. Successful art is reused until its
source changes; failures may retry after five minutes. JSON projection skips
timeline objects and unrelated statistics, uses the account's normalized Riot ID
and region, and declines files larger than 128 MiB. Reads permit atomic history
replacement. Returning from Analytics notices a changed saved history. No match
downloads, Riot API key, background polling or League client are required.

Generation and identity guards discard late image completions after account edits,
reuse or unloading. Loading failures leave the card usable without status labels.
No artwork is serialized into the startup account file. Dense grids request no
splash images.

Native Windows checks cover 1/2/3-account cards down to 960×640, dense two-row
visibility, overflow scrolling, named keyboard buttons, rank/queue changes,
shared frozen custom-image decoding, replacement invalidation, stale request
isolation and rounded artwork rendering at 100–200% raster DPI. CI retains
`account-chooser-*-preview.png` screenshots with real Riot art and synthetic accounts.
Pure checks cover history projection, account ownership, missing/malformed games
and an empty-history fallback.
