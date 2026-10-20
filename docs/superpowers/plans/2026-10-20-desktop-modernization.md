# Mi Ropero Desktop Modernization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the WPF desktop app fast to navigate and visually consistent with the web without changing wardrobe data, sync semantics, or existing photo originals.

**Architecture:** Keep `MainWindow` as the session shell, but move presentation state into small catalog and navigation controllers. Every asynchronous path carries a generation and cancellation token, so stale work cannot update a new view. Galleries use existing `ItemRow` and `PhotoBitmapLoader` bounded studio thumbnails; high-resolution assets remain viewer-only.

**Tech Stack:** .NET 10, WPF, SQLite, ImageSharp, `Wardrobe.Persistence`, `Wardrobe.DesktopSync`, native `Storyboard` animation, smoke executable.

**Spec:** `docs/superpowers/specs/2026-10-20-desktop-modernization-design.md`

## Global Constraints

- Preserve `wardrobe.db`, local sync journal, studio approvals and original/studio selection exactly as they work today.
- Never decode a full-resolution image for shell construction, an inactive tab or a gallery tile.
- Do not add web runtimes, CSS dependencies, Electron, MAUI, OCR or recommendation-rule changes.
- Keep keyboard access, visible focus and final-state behavior when Windows has reduced motion.
- Do not stage existing untracked plans/specifications or `tools/New-MiRoperoIcon.ps1`.
- Measure the packaged executable; smoke-host numbers alone are not a release criterion.

## Review Focus

- Rapid Today → Armario → Outfits navigation must never show a late photo or proposal from the old section; Task 2 owns this test.
- A 4000×3000 original must not be decoded for off-screen gallery content; Task 3 owns this test.
- A saved wide/collapsed sidebar must reopen with every destination reachable; Task 5 owns this test.
- Reduced motion must apply the final visual state synchronously; Task 4 owns this test.
- Pending sync or unavailable network must remain visible without blocking local browsing; Tasks 5 and 9 own this test.

---

## File Structure

- `src/Wardrobe.App/DesktopPerformanceProbe.cs`: in-memory timing snapshot, no telemetry or data writes.
- `src/Wardrobe.App/DesktopNavigationState.cs`: section/mode/generation state and cancellation ownership.
- `src/Wardrobe.App/CatalogPresentationController.cs`: catalog snapshot, visible rows and bounded photo scheduler.
- `src/Wardrobe.App/MainWindow.Navigation.cs`: applies navigation state; does not do long-running UI work.
- `src/Wardrobe.App/MainWindow.xaml`: shell, compact rail, contextual filters and 4:5 gallery placeholders.
- `src/Wardrobe.App/App.xaml` and `UiMotion.cs`: shared visual tokens, vector icons and reduced-motion-safe transitions.
- `src/Wardrobe.App/TodayView.xaml(.cs)`: daily dashboard using existing controllers.
- `src/Wardrobe.App/MainWindow.DetailTabs.cs`, `WardrobeDashboard.xaml(.cs)` and `StatisticsView.xaml(.cs)`: photo-led daily surfaces.
- `tests/Wardrobe.App.Smoke/*`: regression coverage for visual tree, photo loading, sync and release behavior.

### Task 1: Establish a packaged-app performance baseline

**Files:**

- Create: `src/Wardrobe.App/DesktopPerformanceProbe.cs`
- Modify: `src/Wardrobe.App/MainWindow.xaml.cs`
- Modify: `tests/Wardrobe.App.Smoke/PhotoStartupChecks.cs`
- Modify: `tests/Wardrobe.App.Smoke/Program.cs`

**Interfaces:**

- Produces: `DesktopPerformanceSnapshot(TimeSpan ShellReady, IReadOnlyDictionary<string, TimeSpan> SectionReady, int ThumbnailLoads, long ManagedAllocatedBytes)`.
- Produces: `DesktopPerformanceProbe.MarkShellReady()`, `BeginSection(string)`, `EndSection(string)` and `Snapshot()`.
- Consumes: `PhotoBitmapLoader` and deferred `ItemRow` presentation.

- [ ] **Step 1: Write the failing baseline check**

Add `RunDesktopPerformanceBaseline` to the smoke executable. Use a synthetic catalog with large WebP files, open Today/Armario/Outfits and assert that a snapshot exists while unpresented `ItemRow` instances have no preview.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- "C:\Users\David\OneDrive - Digitech\OneDrive\Documentos\ChatGPT\wardrobe"`

Expected: FAIL because the probe and snapshot do not exist.

- [ ] **Step 3: Implement `DesktopPerformanceProbe`**

Use `Stopwatch`, retain only the current in-memory session, call `MarkShellReady` after local catalog shell readiness, and wrap top-level routes with section timing. Do not log, upload or persist metrics.

- [ ] **Step 4: Run the baseline check**

Run the Step 2 command. Expected: PASS and prints aggregate timings without network or sync.

- [ ] **Step 5: Measure the published executable**

Publish a temporary versioned release, start it with the actual catalog, record working/private memory after idle and after visiting every top-level section, and save only aggregates in the release report.

- [ ] **Step 6: Commit**

Run: `git add src/Wardrobe.App/DesktopPerformanceProbe.cs src/Wardrobe.App/MainWindow.xaml.cs tests/Wardrobe.App.Smoke/PhotoStartupChecks.cs tests/Wardrobe.App.Smoke/Program.cs; git commit -m "test: establish desktop navigation baseline"`

### Task 2: Isolate navigation and invalidate stale presentation work

**Files:**

- Create: `src/Wardrobe.App/DesktopNavigationState.cs`
- Modify: `src/Wardrobe.App/MainWindow.Navigation.cs`
- Modify: `src/Wardrobe.App/MainWindow.Today.cs`
- Modify: `src/Wardrobe.App/MainWindow.xaml.cs`
- Test: `tests/Wardrobe.App.Smoke/TodayNavigationChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/NavigationChecks.cs`

**Interfaces:**

- Produces: `enum DesktopSection { Today, Wardrobe, Outfits, Favorites, Statistics }`.
- Produces: `DesktopNavigationState(DesktopSection Section, bool IsManaging, long Generation)`.
- Produces: `DesktopNavigationCoordinator.Navigate(DesktopSection section, bool? isManaging = null)` and its active `CancellationToken`.
- Consumes: `TodayView.EnterAsync()`, `ShowNavigationPage()` and the current mode selection.

- [ ] **Step 1: Write failing navigation-generation checks**

Start a delayed Today refresh, navigate to Armario then Outfits, release the refresh and assert only Outfits stays visible. Add a check that mode and selected garment survive a return to Armario.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --today-navigation-check`

Expected: FAIL because late refreshes have no owner generation.

- [ ] **Step 3: Implement `DesktopNavigationCoordinator`**

Increment generation and replace/cancel the prior token for every destination. Apply visual state before awaiting work; a completed task updates a view only if its generation still matches.

- [ ] **Step 4: Adapt the Today route**

Pass the active generation/token through the `MainWindow.Today.cs` route and leave controller/data behavior unchanged.

- [ ] **Step 5: Run the navigation checks**

Run the Step 2 command. Expected: PASS; no stale section or proposal appears.

- [ ] **Step 6: Commit**

Run: `git add src/Wardrobe.App/DesktopNavigationState.cs src/Wardrobe.App/MainWindow.Navigation.cs src/Wardrobe.App/MainWindow.Today.cs src/Wardrobe.App/MainWindow.xaml.cs tests/Wardrobe.App.Smoke/TodayNavigationChecks.cs tests/Wardrobe.App.Smoke/NavigationChecks.cs; git commit -m "refactor: isolate desktop navigation state"`

### Task 3: Virtualize the catalog and bound photo presentation

**Files:**

- Create: `src/Wardrobe.App/CatalogPresentationController.cs`
- Modify: `src/Wardrobe.App/MainWindow.xaml.cs`
- Modify: `src/Wardrobe.App/MainWindow.Navigation.cs`
- Modify: `src/Wardrobe.App/MainWindow.xaml`
- Test: `tests/Wardrobe.App.Smoke/PhotoStartupChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/DetailsBuilderChecks.cs`

**Interfaces:**

- Produces: `CatalogPresentationController.Refresh(CatalogFilter filter, string? selectedId) -> CatalogPresentationSnapshot`.
- Produces: `Task PresentVisiblePhotosAsync(IEnumerable<ItemRow> rows, long generation, CancellationToken cancellationToken)`.
- Consumes: `WardrobeStore.GetAll()`, `ItemRow.PreparePhotoPresentationAsync()` and `ItemRow.ApplyPhotoPresentation(...)`.

- [ ] **Step 1: Write failing gallery tests**

Create a 100-item synthetic catalog. Assert `ItemsList` enables `VirtualizingStackPanel.IsVirtualizing` with recycling, reserves a 4:5 item container, and does not prepare off-screen rows. Add a rapid-filter check that prevents an earlier generation from assigning a preview to a new row.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --photo-startup-check`

Expected: FAIL because the virtualized scheduler does not exist.

- [ ] **Step 3: Implement `CatalogPresentationController`**

Create one metadata snapshot per invalidation, filter against it, schedule only realized/selected rows, and apply prepared photos through the dispatcher only for the active generation.

- [ ] **Step 4: Configure virtualization and placeholders**

Use WPF recycling virtualization for `ItemsList`; pending, loaded and failed states must share the same 4:5 geometry, margins and radius. Keep the viewer unbounded.

- [ ] **Step 5: Run catalog checks**

Run the Step 2 command. Expected: PASS; large originals are not decoded during shell, inactive tabs or off-screen construction.

- [ ] **Step 6: Commit**

Run: `git add src/Wardrobe.App/CatalogPresentationController.cs src/Wardrobe.App/MainWindow.xaml.cs src/Wardrobe.App/MainWindow.Navigation.cs src/Wardrobe.App/MainWindow.xaml tests/Wardrobe.App.Smoke/PhotoStartupChecks.cs tests/Wardrobe.App.Smoke/DetailsBuilderChecks.cs; git commit -m "perf: virtualize desktop catalog presentation"`

### Task 4: Build a reduced-motion-safe visual foundation

**Files:**

- Modify: `src/Wardrobe.App/App.xaml`
- Modify: `src/Wardrobe.App/UiMotion.cs`
- Modify: `src/Wardrobe.App/AnimatedIcon.cs`
- Modify: `tests/Wardrobe.App.Smoke/Program.cs`
- Test: `tests/Wardrobe.App.Smoke/UiMotionChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/IconMotionChecks.cs`

**Interfaces:**

- Consumes: `UiMotion.Show(FrameworkElement, UiMotionKind)` and `UiMotion.Hide(FrameworkElement, UiMotionKind, Action?)`.
- Produces: `PanelReveal`, `Modal`, `Card` and `ContentSwap` transitions lasting 120–180 ms.
- Produces: `DesktopIconButton`, `DesktopMetricCard`, `DesktopStickyActionBar`, `DesktopNavButton` and `DesktopSegmentedTab` resources.

- [ ] **Step 1: Write failing style and reduced-motion checks**

Assert all action styles expose focus, all four motion kinds exist, disabled client animation applies final visibility/transform synchronously, and icon animation is triggered by confirmed activation rather than hover.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --ui-motion-check`

Expected: FAIL because the complete visual contract is absent.

- [ ] **Step 3: Implement shared WPF resources**

Keep existing cream/warm-white/green tokens. Add vector icon geometries and named styles; use bounded native storyboards without per-row blur, opacity loops or timer-based animation.

- [ ] **Step 4: Run motion checks**

Run the Step 2 command. Expected: PASS; animation is optional and focus remains visible.

- [ ] **Step 5: Commit**

Run: `git add src/Wardrobe.App/App.xaml src/Wardrobe.App/UiMotion.cs src/Wardrobe.App/AnimatedIcon.cs tests/Wardrobe.App.Smoke/Program.cs tests/Wardrobe.App.Smoke/UiMotionChecks.cs tests/Wardrobe.App.Smoke/IconMotionChecks.cs; git commit -m "feat: establish desktop visual motion system"`

### Task 5: Modernize the shell, sidebar and management context

**Files:**

- Modify: `src/Wardrobe.App/MainWindow.xaml`
- Modify: `src/Wardrobe.App/MainWindow.Sidebar.cs`
- Modify: `src/Wardrobe.App/MainWindow.CatalogControls.cs`
- Modify: `src/Wardrobe.App/MainWindow.Sync.cs`
- Test: `tests/Wardrobe.App.Smoke/ChromeChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/SidebarLayoutChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/SyncChecks.cs`

**Interfaces:**

- Consumes: `SidebarPreferences(bool IsCollapsed, double Width)`, `DesktopNavigationState` and Task 4 styles.
- Produces: compact rail/expanded sidebar with all primary destinations and `SyncIndicatorText` values `Al día`, `{N} cambios` or `Requiere atención`.

- [ ] **Step 1: Write failing shell checks**

Assert groups Principal, Contexto and Gestionar; compact rail automation names/tooltips; one header primary action; and contextual filters only in Armario. Assert a sync failure changes the indicator without disabling local catalog navigation.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --chrome-check`

Expected: FAIL because the grouped shell and compact indicator do not exist.

- [ ] **Step 3: Recompose the shell**

Map stored collapsed preferences to icon-rail state, retain expanded width, show filters only in Armario, and show management tools only in the existing Usar/Gestionar mode.

- [ ] **Step 4: Run shell regression checks**

Run the Step 2 command. Expected: PASS; width, collapsed preference, keyboard navigation and local use during sync failure remain intact.

- [ ] **Step 5: Commit**

Run: `git add src/Wardrobe.App/MainWindow.xaml src/Wardrobe.App/MainWindow.Sidebar.cs src/Wardrobe.App/MainWindow.CatalogControls.cs src/Wardrobe.App/MainWindow.Sync.cs tests/Wardrobe.App.Smoke/ChromeChecks.cs tests/Wardrobe.App.Smoke/SidebarLayoutChecks.cs tests/Wardrobe.App.Smoke/SyncChecks.cs; git commit -m "feat: modernize desktop navigation shell"`

### Task 6: Redesign Today around daily decisions

**Files:**

- Modify: `src/Wardrobe.App/TodayView.xaml`
- Modify: `src/Wardrobe.App/TodayView.xaml.cs`
- Modify: `src/Wardrobe.App/MainWindow.Today.cs`
- Test: `tests/Wardrobe.App.Smoke/TodayChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/DesktopWeatherChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/WearInsightsChecks.cs`

**Interfaces:**

- Consumes: `DesktopTodayController`, `TodayWeatherCoordinator`, `TodayOutfitProposal`, laundry and gap models.
- Produces: compact weather card, three quick actions, proposal cards and collapsed laundry surface.

- [ ] **Step 1: Write failing Today checks**

Assert the weather card shows daily min/max, location editing remains hidden until `Cambiar zona`, exactly three quick actions open Add/Create Outfit/Statistics, and collapsed laundry exposes remaining time and `Disponible ahora` only when expanded.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --today-check`

Expected: FAIL because Today still renders dense static actions and laundry.

- [ ] **Step 3: Implement compact Today**

Reuse current weather/proposal sources. Replace text-heavy panels with named templates, keep deferred photo strips, and create laundry children only when its expander opens.

- [ ] **Step 4: Run Today checks**

Run the Step 2 command. Expected: PASS; weather privacy, no-inventory behavior, diversity and laundry policy stay unchanged.

- [ ] **Step 5: Commit**

Run: `git add src/Wardrobe.App/TodayView.xaml src/Wardrobe.App/TodayView.xaml.cs src/Wardrobe.App/MainWindow.Today.cs tests/Wardrobe.App.Smoke/TodayChecks.cs tests/Wardrobe.App.Smoke/DesktopWeatherChecks.cs tests/Wardrobe.App.Smoke/WearInsightsChecks.cs; git commit -m "feat: refresh desktop today dashboard"`

### Task 7: Make catalog and garment detail photo-led

**Files:**

- Modify: `src/Wardrobe.App/MainWindow.xaml`
- Modify: `src/Wardrobe.App/MainWindow.Navigation.cs`
- Modify: `src/Wardrobe.App/MainWindow.DetailTabs.cs`
- Modify: `src/Wardrobe.App/MainWindow.Features.cs`
- Test: `tests/Wardrobe.App.Smoke/DetailsBuilderChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/PrimaryPhotoChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/PrimaryPhotoReviewChecks.cs`

**Interfaces:**

- Consumes: selected `ItemRow`, `PrimaryPhotoResolver`, palette/proposal services, usage history and laundry state.
- Produces: Information, Combine and Activity tabs with a sticky combination action.

- [ ] **Step 1: Write failing detail tests**

Assert the selected garment shows an approved studio photo; Information contains factual fields and color chips; Combine retains strategies and a sticky `Otra combinación`; Activity lists use/laundry/outfit references and hides management controls in Usar mode.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --details-builder-check`

Expected: FAIL because Activity and the photo-led layout do not exist.

- [ ] **Step 3: Recompose detail tabs**

Keep current data handlers/primary-photo validation. Move facts to Information, palette/proposals to Combine and usage/laundry/saved outfits to Activity; gate edit, original/studio, review and trash behind `IsManaging`.

- [ ] **Step 4: Run detail checks**

Run the Step 2 command. Expected: PASS; studio approval, original preservation and photo-generation guards remain green.

- [ ] **Step 5: Commit**

Run: `git add src/Wardrobe.App/MainWindow.xaml src/Wardrobe.App/MainWindow.Navigation.cs src/Wardrobe.App/MainWindow.DetailTabs.cs src/Wardrobe.App/MainWindow.Features.cs tests/Wardrobe.App.Smoke/DetailsBuilderChecks.cs tests/Wardrobe.App.Smoke/PrimaryPhotoChecks.cs tests/Wardrobe.App.Smoke/PrimaryPhotoReviewChecks.cs; git commit -m "feat: redesign desktop garment details"`

### Task 8: Refresh outfits and statistics

**Files:**

- Modify: `src/Wardrobe.App/WardrobeDashboard.xaml`
- Modify: `src/Wardrobe.App/WardrobeDashboard.xaml.cs`
- Modify: `src/Wardrobe.App/StatisticsView.xaml`
- Modify: `src/Wardrobe.App/StatisticsView.xaml.cs`
- Modify: `tests/Wardrobe.App.Smoke/Program.cs`
- Test: `tests/Wardrobe.App.Smoke/OutfitCreationChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/WearInsightsChecks.cs`
- Test: `tests/Wardrobe.App.Smoke/WearInsightsFixChecks.cs`

**Interfaces:**

- Consumes: composer, marked/fixed-slot logic, `WardrobeUsageInsights` and `StatisticsView.EditRequested`.
- Produces: fixed `OutfitActionBar`, visual saved-outfit cards and metric-first expandable statistics.

- [ ] **Step 1: Write failing workspace checks**

Assert save/use remain reachable after builder scroll, strategy changes only marked unfixed slots, saved outfits use photo compositions, and Statistics starts with garments/value/monthly wears/cost-per-wear before expandable color/category/brand detail.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --outfit-creation-check`

Expected: FAIL because the action bar and metric-first surface do not exist.

- [ ] **Step 3: Implement the presentation**

Use existing composer/persistence and do not alter recommendation scoring. Keep detailed rows behind expanders and route an unused compatible garment to the existing `Me la he puesto hoy` flow.

- [ ] **Step 4: Run workspace checks**

Run the Step 2 command. Expected: PASS; partial outfits, edit/delete, laundry and cost-per-use remain unchanged.

- [ ] **Step 5: Commit**

Run: `git add src/Wardrobe.App/WardrobeDashboard.xaml src/Wardrobe.App/WardrobeDashboard.xaml.cs src/Wardrobe.App/StatisticsView.xaml src/Wardrobe.App/StatisticsView.xaml.cs tests/Wardrobe.App.Smoke/Program.cs tests/Wardrobe.App.Smoke/OutfitCreationChecks.cs tests/Wardrobe.App.Smoke/WearInsightsChecks.cs tests/Wardrobe.App.Smoke/WearInsightsFixChecks.cs; git commit -m "feat: refresh desktop outfits and statistics"`

### Task 9: Verify, package and stage the release

**Files:**

- Modify: `tests/Wardrobe.App.Smoke/Program.cs`
- Modify: `tests/Wardrobe.App.Smoke/PhotoStartupChecks.cs`
- Create: `docs/desktop-release-checklist.md`

**Interfaces:**

- Consumes: all prior smoke checks and `DesktopPerformanceProbe`.
- Produces: `--desktop-release-gate` and a checklist for baseline comparison, package validation and rollback.

- [ ] **Step 1: Write failing release-gate checks**

Add a smoke entrypoint that runs all desktop visual/photo checks, emits the final performance snapshot, and asserts a sync failure never disables Armario or Outfits.

- [ ] **Step 2: Run it to verify failure**

Run: `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --desktop-release-gate`

Expected: FAIL because the aggregate release gate and checklist do not exist.

- [ ] **Step 3: Implement release gate and checklist**

Document versioned release folder naming, preservation of the previous folder, verification through the current desktop shortcut and manual process-memory measurement. The gate must be offline-safe and must not send pending operations.

- [ ] **Step 4: Run complete verification**

Run: `dotnet build src/Wardrobe.App/Wardrobe.App.csproj -c Release --no-restore; dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --desktop-release-gate; dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --no-restore; dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj -c Release --no-restore; git diff --check`

Expected: all commands pass; packaged memory does not exceed Task 1 baseline and navigation meets the agreed budget.

- [ ] **Step 5: Stage and smoke the release**

Publish to a new `C:\Users\David\AppData\Local\MiRopero\releases\...` folder, preserve the prior version, update the existing shortcut only after the gate passes, then record actual startup/navigation measurements.

- [ ] **Step 6: Commit**

Run: `git add tests/Wardrobe.App.Smoke/Program.cs tests/Wardrobe.App.Smoke/PhotoStartupChecks.cs docs/desktop-release-checklist.md; git commit -m "test: add desktop release performance gate"`

## Self-review

- **Spec coverage:** Tasks 1–3 implement measured performance, cancellation, virtualized gallery and stable placeholders; Tasks 4–8 cover motion, shell, Today, detail, outfits and statistics; Task 9 covers packaged verification and reversible release.
- **Step granularity:** every task begins with a failing test, has a single implementation boundary, ends in a named passing command and an isolated commit.
- **Type consistency:** Task 2 defines navigation names consumed later; Task 3 retains `ItemRow`/`PhotoBitmapLoader`; sync stays behind existing `DesktopSyncCoordinator`.
- **Review focus:** every user-visible failure mode has an owning smoke test in Tasks 2–5 or Task 9.
- **Scope:** excludes web redesign, recommendation algorithms, infrastructure, migrations and new capture features.
