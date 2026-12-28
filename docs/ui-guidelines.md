# UI guidelines

These rules keep the pages consistent. The component examples are in
[shared-components.md](shared-components.md).

## Design tokens

All tokens are CSS variables at the top of `Parking.Web/wwwroot/css/parking-theme.css`.
Use a token instead of a fixed value.

| Group | Tokens | Use |
|---|---|---|
| Surfaces | `--pk-cream`, `--pk-ivory`, `--pk-sand` | Page, cards, sidebar and table headers |
| Text | `--pk-ink`, `--pk-muted` | Main text, secondary text |
| Primary | `--pk-brown`, `--pk-brown-dark`, `--pk-on-brand` | Main action, its hover state, its text |
| Status | `--pk-success-*`, `--pk-warning-*`, `--pk-danger-*`, `--pk-info-*` | `-bg`, `-edge` and `-ink` belong together |
| Spacing | `--pk-space-1` to `--pk-space-10` | Steps of 4px: the number times 4 is the size |
| Corners | `--pk-radius-small`, `-control`, `--pk-radius`, `-large`, `-pill` | Small buttons, controls, cards, dialogs, badges |
| Text size | `--pk-text-xs`, `--pk-text-sm` | Hints and badges, labels. Body text is 1rem |
| Elevation | `--pk-shadow`, `--pk-shadow-dialog` | Cards, dialogs |
| Movement | `--pk-fast` (140ms), `--pk-normal` (220ms) | Small changes, things that appear |
| Touch | `--pk-touch` (44px) | Smallest height of a control on a touch screen |

A status is never shown by color alone. The badge always has a word.

## Page layout

1. Breadcrumbs, only on a page that is not in the menu.
2. `pk-page-header`: one `h1`, one sentence that says what the page is for, and
   at most one primary button.
3. `pk-card pk-section` blocks, each with an `h2`.

## States

| State | What the user sees |
|---|---|
| Loading | `LoadState` or an empty `StatCard`: grey lines after 200ms |
| Empty | `pk-empty`: what is missing and the link or button that fixes it |
| Failed to load | `LoadState` with **Try again** |
| Failed to refresh | The old content stays, with an alert above it |
| Action running | The page sets `disabled="@busy"`. `menu.js` then shows a spinner on the pressed button |
| Action done | A success alert that names the item, for example "Space A3 restored." |
| Invalid field | A message under the field. The first invalid field gets the focus |
| Not allowed | The "Access denied" page |

The pages show a result only after the server has saved it. A space or a payment
can be refused, so the interface does not announce success in advance.

## Wording

- A button says what it does: "Add vehicle", not "Submit".
- An error says what happened and what to do next.
- Use "car park", "space", "level", "licence plate" and "reservation" everywhere.

## Actions that remove or block

Ask with `ConfirmDialog`. Say what happens to existing data and whether the action
can be reversed. Car parks and levels can be activated again. Removed spaces can be
restored from the "Removed" filter on the Spaces page.

## Keyboard and screen readers

- The first Tab stop is "Skip to the content".
- Every control has a visible focus ring and a name. In a table, the name includes
  the row: "Edit Bonanjo".
- Text needs a contrast of at least 4.5, control edges at least 3.
- Movement stops or slows down when the system asks for reduced motion.

## Breakpoints

| Width | Change |
|---|---|
| Under 992px | The sidebar becomes a menu behind a button; page margins are smaller; controls are 44px high |
| Under 768px | The welcome and sign-in pages use one column |
| Under 576px | Statistic cards in two columns |
| Table box under 740px | Each table row becomes a labelled block |

## Checks before a merge

1. Open the page at 1280px and 360px. Nothing scrolls sideways.
2. Use it with the keyboard only.
3. Run an axe scan (WCAG 2.2 AA). It must report no violations.
4. Try it with no data, with very long names, and with the database stopped.
   Start the database again and select **Try again**.
5. Open it with an account that has no access.
