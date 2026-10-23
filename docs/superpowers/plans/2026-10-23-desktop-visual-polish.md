# Desktop visual polish implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Apply the visual proposals approved by the user, including modern scrollbars, to the existing native desktop app without regressing garment-detail responsiveness.

**Architecture:** Retain the current WPF shell, native ScrollViewer/IScrollInfo virtualization, asynchronous photo preparation, store and recommendation controllers. Change presentation templates and layout, with small handlers that reuse existing density/occasion and outfit actions. This is not a replacement application or a web redesign.

**Tech Stack:** .NET 10, WPF, existing native smoke executable; no added packages.

**Spec:** User-approved marked screenshots at https://mi-ropero-capturas-escritorio-octubre-2026.shadycrane258.chatgpt.site/propuestas, plus the 2026-10-23 request for less primitive scrollbars. The source snapshot is `ropero digital/sites/mi-ropero-capturas-escritorio/dist/propuestas.html`, gallery source commit `a60d6f098e10ad988e2de577770fbf9d4b7d27b1`.

## Global constraints

- Preserve all existing dirty changes, particularly garment-detail async preparation and unrelated ImageSharp licensing/security work.
- No catalog migration, new synchronization semantics, recommendation-rule changes, automatic laundry changes or photo-original replacement.
- No full-resolution gallery decoding, disabled virtualization, continuous animation, heavy glass blur or new UI framework.
- Preserve keyboard, pointer, wheel, horizontal scrolling, focus and native scroll commands.
- No merge, push, production web deploy or replacement of a running installed app without corresponding authority and verification.
- Do not claim screenshot/layout timings prove installed-process startup speed.

## Review focus

- Scrollbar templates must retain native track/page commands in both orientations and keep a usable thumb hit area.
- Small desktop windows must retain access to photos, detail tabs and actions without horizontal page overflow.
- Density/occasion changes from settings must continue to update the visible selectors, not just their hidden backing state.
- Changing picker strategy, search or manual catalog must preserve the draft and show the correct candidate subset.
- Reading, navigating or cancelling must not write inventory, outfits or outbox operations; detail-photo race checks remain applicable.

## Tasks

### Task 1: Shared scrollbars and gallery controls

**Files:** `App.xaml`, `MainWindow.xaml`, `MainWindow.xaml.cs` / `MainWindow.CatalogControls.cs`, native smoke checks.

- [x] Add failing native assertions `SlimScrollbarsRetainNativeTrackAndPageScrolling` and `GalleryDensityUsesSegmentedChoices`.
- [x] Add a shared 14-DIP scrollbar track, minimum 28-DIP thumb, slim visual handle and native repeat/page commands for both orientations. Do not replace ScrollViewer.
- [x] Replace the visible gallery density dropdown with three named choices, retaining the existing density backing control/settings contract.
- [x] Reveal non-favorite stars on card hover, focus or selection; retain favorite stars and keyboard/pointer access.
- [x] Re-run targeted checks and the existing adaptive virtualized gallery check.

### Task 2: Garment detail

**Files:** `MainWindow.xaml`, `MainWindow.Navigation.cs`, `MainWindow.Editing.cs`; preserve async photo paths in other dirty files.

- [x] Add failing `GarmentDetailsUseLargeHeroHorizontalThumbnailsAndAccessibleActions` assertions.
- [x] Enlarge the photo column and hero, put thumbnails in one horizontal strip, keep the original image viewer handlers and tab behavior.
- [x] Add primary outfit and wear actions; retain secondary favorite, laundry and undo actions in a clearly labeled disclosure.
- [x] Show four quick facts and keep the complete original facts in an expandable section, with contextual editing accessible.
- [x] Verify layout at wide and smaller desktop widths; re-run detail-photo race checks.

### Task 3: Outfit selection

**Files:** `GarmentPicker.xaml(.cs)`, `WardrobeDashboard.PickerLayout.cs`, native composer checks.

- [x] Add failing `PickerShowsOnlyTheChosenStrategyWithoutDuplicateHeaders` and `ComposerContextKeepsChosenPhotosCompact` assertions.
- [x] Keep the selected outfit compact, consolidate secondary filters/help, and use smaller candidate cards.
- [x] Show only the chosen strategy in focused mode, without a repeated accordion heading; preserve all-strategy comparison, ordering, manual mode, search, cancellation and draft identity.
- [x] Re-run the focused strategy and responsive composer checks.

### Task 4: Compact Today

**Files:** `TodayView.xaml(.cs)` and only the existing Today navigation wiring if needed.

- [x] Add failing `TodayUsesCompactWeatherActionsAndOccasionChoices` assertions.
- [x] Compact the daily forecast and no-location state; keep consent, daily forecast semantics and visible errors.
- [x] Use single-line quick actions and consistent occasion choices backed by existing preferences.
- [x] Reduce recommendation-photo excess and keep an obvious existing flow for reviewing/wearing or adjusting an outfit; do not bypass use confirmation.
- [x] Re-run Today local-first/ownership and visual checks.

### Task 5: Integration and handoff

- [x] Run the existing offline-safe desktop release gate, plus new native visual checks.
- [x] Independently review the task diff, including the pre-existing performance changes at their interfaces; preserve unrelated work.
- [x] Render real native screenshots against an isolated catalog and update the private review gallery as appropriate.
- [x] Record exact commands, passing assertions and limitations; distinguish source/package changes from installation and Git publication.
