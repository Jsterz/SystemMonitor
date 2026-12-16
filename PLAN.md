# PLAN — System Monitor UI Changes

Based on the provided mockups (System Monitor settings, Local AI Server menu/about, Customize card), this plan outlines 6 changes to the System Monitor application.

---

## Goal Summary
Make the settings experience match the pattern used in the user's other apps (Local AI Server): a side menu (Settings / Customize / About), a General card that fits the window on first open, font/size editing in Customize, extensible system status items with auto-resizing, and a mockup preview that reflects the enabled items + styling.

---

## Change 1 — Initial settings window sizing (General card first, scroll allowed)

**Requirement:** When the settings window opens the first time, it should prioritize showing the "General" card section. The window width can change to accommodate the added side menu. A vertical scrollbar is acceptable if content exceeds the initial height.

**Scope:**
- Settings window (`System Monitor` window from Image 1)
- Initial layout sizing on first open
- Window width with the new side menu (Change 5)

**Details:**
- Measure the height of the "General" card (title + checkboxes + fade-out/in fields + update interval dropdown)
- Size the window so the "General" card is prominently visible on first open
- Allow a vertical scrollbar if the content is taller than the window (do not force-zero scrollbar)
- Window width accounts for the side menu being present (menu + content area)
- Keep the window user-resizable (height and width)

**Acceptance criteria:**
- First open: "General" card is the primary visible content
- Window width fits side menu + content without horizontal clipping
- Vertical scrollbar permitted if needed
- Window remains user-resizable

---

## Change 2 — Customize card: font style & size editing

**Requirement:** In the Customize card editing section (Image 4), also allow changing fonts — including bold, italic, etc. — and font size.

**Scope:**
- Customize card overlay editor
- Per-item text style controls

**Details:**
- Add a font picker (family dropdown) to the editing section
- Add style toggles/buttons for Bold, Italic, Underline (and any others supported by the text renderer)
- Add a font size input (numeric spinner or dropdown, e.g. 8–72 pt)
- Wire these to the same per-item style storage that already handles colour/opacity (so each overlay item can have its own font + size)
- Preview updates live in the mockup (see Change 4)

**Acceptance criteria:**
- User can select a font family, toggle bold/italic, and set a size for an overlay item
- Changes are reflected immediately in the preview mockup

---

## Change 3 — Add gamer-desired system stats; add/remove items; auto-resize window

**Requirement:** Add as many system stats gamers commonly want as possible (e.g. fan speed, VRAM, multiple GPU setups, GPU temperature, GPU clock speed, CPU clock speed, CPU temperature, etc.). Allow users to add/remove which items are shown. Window size automatically accommodates necessary height and width. All newly added items are off by default.

**Scope:**
- System status data providers
- Customize card item list (enabled/disabled toggles)
- Overlay window layout engine

**Details:**
- Add data sources for gamer-focused stats including but not limited to:
  - Fan speed (RPM)
  - VRAM (used / total, %, temperature if available)
  - Multiple GPU setups (per-GPU usage, temp, clock, VRAM)
  - GPU temperature
  - GPU clock speed (core / boost)
  - CPU temperature
  - CPU clock speed (per-core / overall)
  - Existing items retained (CPU, GPU, RAM, FPS, target, etc.)
- Register all as optional overlay items
- All newly added items are **disabled by default** (only the current/original items are enabled by default — see Change 4)
- Add/remove UI in Customize: checkbox or toggle list so users pick which items appear
- Overlay window:
  - Width grows to fit the longest enabled item label/value
  - Height grows/shrinks based on number of enabled items and the row layout (see Change 6)
  - No clipping or overflow when items are added/removed

**Acceptance criteria:**
- Fan speed, VRAM, multi-GPU, GPU temp, GPU clock, CPU temp, CPU clock, etc. appear as addable items in Customize
- All newly added items are unchecked/disabled by default
- Enabling/disabling items resizes the overlay window automatically (no manual resize needed)

---

## Change 4 — Mockup reflects real overlay state

**Requirement:** Update the mockup to reflect the real overlay based on which items are enabled/disabled and their font/size/colour. By default only current items are enabled; newly added items (fan speed, VRAM…) are not enabled by default.

**Scope:**
- Customize card preview / mockup area
- Overlay rendering engine

**Details:**
- The preview mockup must render exactly what the live overlay will show:
  - Only enabled items are drawn
  - Each item uses its configured font family, style (bold/italic), size, and colour
  - Item order matches the enabled-item order
- Default state:
  - Current items (the ones already in the overlay today) are enabled by default
  - Fan speed, VRAM, and any other newly added items are **not** enabled by default
- When the user toggles an item or changes its style in Customize, the mockup updates live

**Acceptance criteria:**
- Preview shows enabled items only, with correct fonts/sizes/colours
- Default preview matches current overlay (no fan speed / VRAM unless user enables them)

---

## Change 5 — Add menu (Settings / Customize / About); separate Customize into Settings category; slide tab transition

**Requirement:** Add a menu like Image 2 (Settings, Customization, About). Separate the Customize card into the Settings menu category. About page like Image 3. By default open on the Settings page showing the "General" card. The menu content area slides in/out when entering/exiting a tab.

**Scope:**
- Main application shell / navigation
- Settings page (General card + hotkeys, etc.)
- Customize card (moved under Settings category)
- New About page
- Tab transition animation

**Details:**
- Add a side MENU panel (right or left side) with items:
  - `Settings` (default selected)
  - `Customization` (or "Customize")
  - `About`
- `Settings` shows the existing settings cards, defaulting to the "General" card on first open
- `Customization` opens the Customize card (previously a standalone card; now accessed via the menu)
- `About` shows an About page modeled on Image 3:
  - App name + version (e.g. "System Monitor vx.x")
  - Developer section (name, role/location)
  - Short description paragraph
- Default landing: Settings page, "General" card visible
- **Slide transition:** When the user selects a different menu tab, the content area slides in (entering) / slides out (exiting) with a smooth animation rather than an instant swap

**Acceptance criteria:**
- Menu with Settings / Customization / About exists
- Opening app shows Settings → General by default
- About page shows app name/version, developer info, description
- Switching tabs animates the content area sliding out and the new content sliding in

---

## Change 6 — Customize card: 1–2 rows instead of 4 when too small

**Requirement:** When the customize card is too small (Image 4), users cannot see what each item is (e.g. background). In this case use 1 or 2 rows instead of keeping it to 4.

**Scope:**
- Customize card editing section layout (the color/style swatch grid in Image 4)

**Details:**
- The editing swatches/labels (Background opacity, colour reset, B/L/V/F1/F/C/R/G/H/W etc.) currently cram into 4 rows
- When card height/width is constrained, reflow the swatches into 1 or 2 rows so every item's label remains readable
- Likely implemented as a responsive wrap panel / grid that reduces column count when space is limited
- Labels (e.g. "Background", colour swatches with their letter tags) must not be truncated or hidden

**Acceptance criteria:**
- On a small Customize card, swatches arrange into 1–2 rows with all labels visible
- On larger cards, more columns/rows may be used

---

## Implementation Order (suggested)

1. Change 5 — Menu shell + Settings/Customize/About pages (navigation foundation)
2. Change 1 — Initial window height to fit General card
3. Change 3 — Fan speed + VRAM data + add/remove + auto-resize
4. Change 2 — Font family/style/size editing in Customize
5. Change 4 — Mockup reflects enabled items + styling (depends on 2 & 3)
6. Change 6 — Responsive 1–2 row layout for small Customize card

---

## Out of Scope
- Changing existing hotkey defaults
- Changing the "Reset to defaults" / "Close" button behavior
- Non-Windows platforms (this is a Windows desktop app)
