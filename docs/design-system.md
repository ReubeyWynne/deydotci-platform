# deydotci design system & UX specification

This document defines the visual language, typography, theme tokens, interaction patterns, and hard UX constraints for `Deydotci.Web` and `Deydotci.Identity`. Both hosts share these tokens, fonts, and base styles through the pure `Deydotci.Theme` library.

## 1. Aesthetic identity: Warm editorial ledger

deydotci manages organisations, delegated authority, employment history, confidential worker details, and worked time. It should feel like a calm, authoritative European ledger — not a SaaS marketing site and not a stack of default CRUD forms.

- **Palette ("Parchment & Oxblood")**: Warm stone paper grounds, espresso-charcoal ink, a single restrained oxblood focal accent for active navigation, links and focus rings, plus muted sage/ochre/brick status hues.
- **Typography**: Editorial optical-size serif (`Newsreader`) for page headlines and hero figures, crisp humanist sans (`Instrument Sans`) for UI, navigation, section titles, and tables, and `IBM Plex Mono` strictly for opaque IDs, invitation links, UTC audit timestamps, and disclosed secrets.
- **Geometry & rhythm**: Open paper canvas with hairline horizontal rules (`UseRuledCards()`) instead of nested bordered boxes. Rounded corners (`6px` for small parts, `10px` for controls, `16px` for dialogs and sheets) and a warm tinted sidebar rail give structure without visual noise.
- **Motion**: `MotionStyles.Precise` — crisp, restrained transitions naming explicit CSS properties only (never `transition: all`). Always honour `prefers-reduced-motion: reduce`.
- **Colour scheme**: Follows the operating system automatically via CSS `light-dark()`. One button cycles between the system's mode, light and dark, and shows the icon of the current mode. It sits in the top bar of the pages and below the card on the identity host. Hyper keeps the choice in the `hw-theme` cookie, so the server sends each page in the right mode.

## 2. Colour tokens

All tokens live in `Deydotci.Theme/DeydotciTheme.cs` and are derived from Hyper's `Drafting.Theme`.

| Token | Light (Parchment) | Dark (Obsidian Ledger) | Role |
|---|---|---|---|
| `Canvas` (`--hw-canvas`) | `#f6f3ec` | `#141210` | Page background behind chrome and content |
| `Surface` (`--ui-surface`) | `#fcfaf5` | `#1b1815` | Primary paper workspace and auth card |
| `SurfaceSubtle` (`--ui-surface-subtle`) | `#efeae0` | `#24201c` | Sidebar rail, subtle table headers, hover wells |
| `SurfaceRaised` (`--ui-surface-raised`) | `#fffdf9` | `#28231e` | Drawers, dialogs, popovers, command palette, toasts |
| `Ink` (`--hw-ink`) | `#1b1917` | `#f3eee4` | Primary headings and body text (WCAG AAA on Canvas/Surface) |
| `InkMuted` (`--ui-ink-muted`) | `#5a554e` | `#afa79b` | Secondary copy, timestamps, labels (WCAG AA+ >= 6.4:1) |
| `InkSubtle` (`--ui-ink-subtle`) | `#736d65` | `#8c8478` | Hairline separators, slash dividers, placeholders (WCAG AA >= 4.7:1) |
| `Border` (`--ui-border`) | `#ded8cb` | `#312b25` | Quiet hairline rules between rows and sections |
| `BorderStrong` (`--ui-border-strong`) | `#332e29` | `#665c52` | Section header rules and input borders |
| `Primary` (`--ui-primary`) | `#1b1917` | `#f3eee4` | Primary button fill (keeps oxblood rare) |
| `OnPrimary` (`--ui-on-primary`) | `#fcfaf5` | `#141210` | Primary button label |
| `Accent` (`--ui-accent`) | `#8c2424` | `#e07668` | Links, active navigation, focus rings, vault buttons |
| `OnAccent` (`--ui-on-accent`) | `#fcfaf5` | `#141210` | Text on solid accent fills |
| `AccentSoft` (`--ui-accent-soft`) | 9% accent on surface | 9% accent on surface | Active nav hover wash and subtle highlight |
| `Success` (`--ui-success`) | `#22643b` | `#65c989` | Active grants, approved time, current employments |
| `Warning` (`--ui-warning`) | `#965b10` | `#e8b255` | Expired/scheduled alerts, waiting indicators |
| `Danger` (`--ui-danger`) | `#b42318` | `#f0746b` | Destructive actions, revoked grants, inline error alerts |

### Scoped `Vault` theme (`Theme("vault")`)

Confidential worker details and one-time invitation links sit inside a distinct recessed vault surface:

| Token | Light | Dark |
|---|---|---|
| `Surface` | `#ede8de` | `#211d19` |
| `SurfaceSubtle` | `#e5dfd2` | `#2a2520` |
| `Border` | `#cfc6b5` | `#3d352d` |
| `BorderStrong` | `#8c2424` | `#e07668` |

## 3. Typography scale & rules

All fonts are self-hosted OFL WOFF2 subsets embedded in `Deydotci.Theme` and served from `/_theme/fonts/{file}` with immutable cache headers. Zero external font CDN calls.

| Role | Font | Size | Weight | Usage |
|---|---|---|---|---|
| `Display` | `Newsreader` | `clamp(1.875rem, 1.4rem + 2vi, 2.625rem)` | `500` | Hero figures (worked hours/times on detail view) and auth display |
| `Headline` | `Newsreader` | `clamp(1.5rem, 1.2rem + 1.2vi, 2rem)` | `500` | Page headings (`h1`) and week headings |
| `Title` | `Instrument Sans` | `1.0625rem` (17px) | `600` | Section titles, drawer/dialog titles, member names |
| `Body` | `Instrument Sans` | `0.9375rem` (15px) | `400` | Prose, table cells, form labels, controls |
| `Small` | `Instrument Sans` | `0.8125rem` (13px) | `400` | Hints, metadata, badges, table headers, footer controls |
| `Mono` | `IBM Plex Mono` | `0.8125rem–0.9375rem` | `400` | Opaque IDs, invitation links, UTC audit timestamps, disclosed values |

Rules:
- Minimum UI text size is `0.8125rem` (13px).
- Sentence case for all labels, navigation items, headings, and table headers.
- Use `Tabular` (`font-variant-numeric: tabular-nums`) for aligned numbers, KPIs, hours, dates, and times.
- Reserve monospace strictly for codes, IDs, links, UTC audit timestamps, and disclosed values — never for general UI chrome.
- At most three body sizes below the page heading.

## 4. Ergonomic UX patterns & hard constraints

### 4.1 Pure read views
Never stack permanent creation or editing forms beneath lists or detail views. Every screen opens directly onto live content:
- Read surfaces stay calm, scannable, and ledger-clean.
- Creation and edit workflows open in right-hand **slide-over drawers** on desktop (`>= 640px`), inheriting Hyper's native swipe-down **bottom sheet** on phones (`< 640px`).
- Confirmations and focused single-purpose prompts open in **compact dialogs**.
- Safe single-field edits (such as Employee number) open a small form in a **popover** beside the value.

### 4.2 Progressive enhancement with Datastar-first UX
- Form fields bind no signals, because a request can carry every signal of its page. Confidential text must never go into one. `Forms.Confidential` also keeps it out of the browser's memory and spelling service.
- The identity host's pages load no script, and their policy refuses any. They have no colour mode button and follow the stored choice or the device.
- Every form emits a valid semantic HTML `<form method="post" action="..." aria-label="...">` with exact field `name`s and standard `<input type="hidden" name="..." value="...">` elements.
- Enhanced browsers intercept submit via Datastar (`@post(action, {contentType: 'form'})`) to patch only the changed region, close the active drawer/dialog, refresh idempotency keys, and append a `Kit.Toast` confirmation.
- Non-Datastar requests (disabled JS, direct HTTP clients, integration tests) keep full-page POST-redirect-GET semantics and exact HTTP status codes.

### 4.3 Zero form-wiping error pages
- `Forms.Accepted` closes the overlay of a saved form and empties it with Hyper's `Patch.ResetForm`.
- When a Datastar form submission fails (400/403/409/422), `RefusalPages` returns a `Patch` targeting the form's keyed inline alert slot (`role="alert"`) **without closing the drawer or discarding what the user typed**.
- One-click inline actions that fail surface a `Status.Danger` toast.
- Step-up (`RefusalKind.StepUp`) and sign-in policy refusals (`RefusalKind.SignInPolicy`) keep explicit recovery links to the right provider.
- Non-Datastar HTML requests continue returning `MessagePage` with the matching HTTP status code.

### 4.4 Friction proportional to risk
| Risk tier | Examples | Interaction pattern |
|---|---|---|
| Routine & reversible | Approve time | One-click in-place patch + live KPI update + toast |
| Safe micro-edit | Set employee number | Popover beside the value + save/cancel + toast |
| Standard mutation | Add unit, add employer, register worker, grant access, agree contract, move worker, edit policy, record time, correct time | Slide-over drawer with inline validation and fresh idempotency ID on success |
| Irreversible / destructive | Revoke grant, end membership, void time, end employment | `alertdialog` confirmation with Cancel autofocused and `ButtonVariant.Danger` confirm |
| Confidential / audited | Record or reveal worker secret | Scoped `Theme("vault")`, explicit purpose prompt, recent sign-in check, `Cache-Control: no-store`, revealed value inside vault with Copy + "Hide it" action |

### 4.5 Workspace chrome & keyboard-first power
- **One layout draws the chrome.** `Program.cs` gives `Shell.Layout` to the pages' route group, and a page returns only `Shell.Content`. A page of an organisation implements `IOrganisationPage`, so the layout knows the organisation and the current area. The identity host has its own layout.
- **The top bar says who and where.** The signed-in person's display name opens a menu with Profile, Organisations and Sign out. A mouse opens it by pointing, and a tap or click also works. Beside it, the organisation's name opens the organisation picker. The search and the colour mode are square icon buttons on the right.
- **The organisation picker searches on the server.** It shows at most ten organisations and says when there are more, because one person can belong to very many. Enter opens the best match. No page loads the whole list, except the list of organisations on the home page.
- **Areas move with the screen.** Hyper's `AppShellFrame` draws them as a rail beside the page, and as a bar at the bottom of a screen narrower than `900px`. There is no menu button. `Shell.hyper.css` only keeps the top bar and the rail in view while the page scrolls.
- **Phones keep frequent actions near the thumb** (`< 900px`). All of the page's actions float together above the areas in one rounded cluster. The account menu and the pickers open at the bottom edge, and the pickers are Hyper's own bottom sheets.
- **`⌘K` / `Ctrl+K` search**: Jump to any area of the open organisation, or to another organisation, without touching the mouse.
- **Hierarchical `Kit.Tree`**: Render the organisation chart as an accessible WAI-ARIA tree with arrow-key navigation and contextual `+ Sub-unit` buttons that pre-select the parent unit in the drawer.
- **Lists search on the server.** `Forms.Search` sends `?q=` while the person types, and searches every page of the list. A filter in the browser would see only the page that is open.

### 4.6 Geometry, spacing & responsive checks
- The content is at most `1088px` wide beside the areas, and `896px` on pages without them. The gutters are `20px` on a phone and `32px` on a desktop.
- Verify all key screens at `1440×900`, `1366×768`, and `390×844` with zero horizontal overflow (`scrollWidth <= innerWidth`), loaded embedded fonts, and clean Light/Dark contrast.

### 4.7 Where a style belongs
Use the first of these that can express it:
1. **A Hyper widget or its arguments** set layout: `Row`, `Column`, `Wrap`, `AutoGrid`, `Split`, `Container`, `spacing`. `Shell.Section`, `LedgerRow`, `Ruled` and `Kpis` hold the shapes that pages repeat.
2. **A token** in `DeydotciTheme.Theme` sets a colour, size or font that the kit reads.
3. **A class in a `*.hyper.css` file** beside the widget sets hover, state and narrow-screen styles. The build collects these files. Put the rules in `@layer hw.app`, and start each class with `dc-`. `DeydotciTheme.hyper.css` holds what both hosts share, and `Ui/Shell.hyper.css` holds what Hyper's frame leaves to this app. Select a part of the kit by its `data-hw` or `data-hw-part` name, and never by a `ui-` class.

In the `Build` of a compiled (`partial`) component, don't chain `.Class(...)` onto a helper that already adds a class, such as `Shell.Section` or the kit's `Tabular`. Template verification fails in development. Move that widget into a method of the component.

## 5. Anti-patterns (do not ship)
- A coloured or thicker border on one side of an element, for active items, callouts, notices or toasts. Use a tint and an even border, or colour and weight.
- Text at the top left of its control. Hyper centres native buttons, but any other element is a column from the top left, so a link that looks like a button must centre its content on both axes. A browser test measures this on every main page.
- A list of organisations, people or units without a limit inside a menu.
- Stacking permanent creation/edit forms underneath data lists or detail panels.
- Using `<details>` folds as a substitute for contextual drawers or dialogs.
- Unconfirmed destructive ghost buttons (`Revoke`, `End membership`).
- Throwing users onto a full-page error screen that discards form input during interactive use.
- Decorative eyebrow pills, marketing hero banners, or gratuitous numbering on app screens.
- Nested bordered cards inside bordered cards — group with whitespace and hairline rules.
- `transition: all` or animations that ignore `prefers-reduced-motion: reduce`.
- External font CDNs or unverified inline `<script>` tags outside Hyper's CSP nonce pipeline.
