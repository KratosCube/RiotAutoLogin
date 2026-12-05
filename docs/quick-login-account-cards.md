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
accounts. Additional accounts use compact illustrated cards in up to six columns,
depending on available width (220 DIPs per column). The grid progresses through
three, four, five and six columns as space allows, regardless of the account count.
It keeps an incomplete last row instead of reducing four columns to three for
collections such as five, six or nine accounts. Smaller windows
retain readable widths and scroll above the reserved summary.
The showcase artwork header adapts to the actual scroll viewport height. Compact
headers use 68% of their card width, bounded to 144–184 DIPs, instead of the former
72-DIP strip. Account statistics
remain inside the card and the reserved bottom summary stays outside the scroller.
Narrow layouts reduce the column count and scroll rather than overlap cards.

The whole card is a normal WPF Button: mouse, keyboard and accessibility activation
use the existing login/switching flow. The name, Riot ID, region, selected queue's
rank emblem, opponent-rank estimate, LP, wins/losses and win-rate graphic remain
available. Keyboard focus has an accent outline. Decorative artwork never handles
input. Showcase cards use horizontal shading behind their top-aligned identity.
Compact cards place the identity at the bottom of the artwork, over a vertical
scrim, leaving the upper image unobscured. The fade blends into the statistics
area without adding explanatory text. More accounts can require additional
vertical scrolling: artwork is not shrunk to force two or three complete rows
into a short window.

Artwork priority:

1. The account's existing custom image, decoded to at most 768px on either axis
   for showcase cards or 512px for compact cards, preserving aspect ratio.
2. Classic splash artwork for the most played champion in that account's saved
   Analytics history, across the imported queues. Only the recorded owning player
   counts. The tooltip states the saved sample; this is not a lifetime claim.
3. The normal card background when neither source is available.

Saved history contains champion usage but no skin usage. No favourite skin is
inferred from rank, ownership, a hover or the latest selection. Users can already
choose a skin illustration as their custom account image. Splash assets follow
[Riot's Data Dragon format](https://developer.riotgames.com/docs/lol#data-dragon_data-assets_champions).
They share the portrait catalog and the application's persistent encoded image cache.
Compact splashes are downsampled directly from that cache, with at most two
thumbnail loads and 24 shared frozen thumbnail entries. A separate full-resolution
splash is not retained for each compact card.

Both card sizes use a shaded artwork header. Compact cards omit the duplicate
small avatar and keep champion captions/action hints for the larger showcase mode.
Identity text has local bottom shading; rank and stats stay on a solid background.
The normal themed gradient remains when art is unavailable, without loading labels.

Only artwork intersecting the actual scroll viewport requests images. Scroll and
resize callbacks discover newly visible cards; leaving the viewport releases the
control's displayed bitmap. Unload detaches scroll/account subscriptions. Work
starts after initial render priority, outside the UI thread, with serialized local
file reads, bounded 24-entry task/image reuse and file stamps. Successful art is reused until its
source changes; failures may retry after five minutes. JSON projection skips
timeline objects and unrelated statistics, uses the account's normalized Riot ID
and region, and declines files larger than 128 MiB. Reads permit atomic history
replacement. Returning from Analytics notices a changed saved history. No match
downloads, Riot API key, background polling or League client are required.

Generation and identity guards discard late image completions after account edits,
reuse or unloading. Loading failures leave the card usable without status labels.
No artwork is serialized into the startup account file.

Native Windows checks cover 1/2/3-account cards down to 960×640, taller compact
artwork and first/last-row visibility when scrolled, fifteen accounts at 960×640
and 1500×1000, viewport-only loading,
bitmap release/re-entry, width-based column breakpoints (including four columns
for five, six and nine accounts), overflow scrolling, named keyboard buttons, rank/queue changes,
shared frozen custom-image decoding, replacement invalidation, stale request
isolation, bounded tall-photo decoding, shared cached splash thumbnails and rounded
artwork rendering at 100–200% raster DPI. CI retains
`account-chooser-*-preview.png` screenshots with real Riot art and synthetic accounts.
The `account-chooser-gallery-*-preview.png` series captures 2, 3, 8, 9 and 15 accounts
at 1120×760, 1500×1000 and 1920×1080, including the bottom of overflowing grids.
Pure checks cover history projection, account ownership, missing/malformed games
and an empty-history fallback.
