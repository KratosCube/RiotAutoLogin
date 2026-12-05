# Analytics wheel scrolling

Analytics forwards an unmodified mouse wheel from a nested DataGrid or ListBox
to the nearest ancestor ScrollViewer that can move in that direction, when the
inner control has reached its vertical boundary. This also covers short tables
such as Game phases, where the inner viewer has no vertical scrolling at all.

Long tables and event lists retain native scrolling and virtualization until
their boundary. The original wheel delta and Windows scrolling settings are
preserved. The handoff starts outside the consuming child and handles the
original preview event, avoiding recursion or a second scroll. Modified wheel
input and map/chart gestures are left with their existing controls.

Native regression checks raise WPF preview/bubble wheel input through the real
Game phases header and table in the match review, in both directions. Separate
bounded DataGrid/ListBox fixtures verify internal scrolling, handoff at either
edge and unchanged row selection.
