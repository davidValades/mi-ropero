# Uso, rotación e información útil del armario Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (- [ ]) syntax for tracking.

**Goal:** Registrar cualquier uso como un look histórico inmutable, mejorar recomendaciones y exponer calendario, estadísticas, calidad de datos e impacto de compras en web y escritorio.

**Architecture:** WearLookSnapshot se sincroniza como entidad independiente del outfit editable y nace junto al uso/lavado atómico. Calendario, rotación, estadísticas y calidad leen el estado local sincronizado; jamás reconstruyen historia desde un outfit actual. Escritorio guarda la misma entidad en SQLite.

**Tech Stack:** .NET 10, C#, Blazor PWA, WPF, SQLite, ASP.NET Core, EF Core/PostgreSQL, xUnit.

**Spec:** docs/superpowers/specs/2026-10-11-wardrobe-usage-insights-design.md

## Global Constraints

- Cada uso confirmado bloquea sus prendas exactamente 96 horas, desde ficha u outfit.
- WearLookSnapshot guarda fecha local, orden, origen/nombre opcionales, versión e inmutabilidad.
- El historial existente permanece válido; solo los usos nuevos tienen look.
- Sincronización idempotente; conflicto nunca reconstruye desde un outfit editable.
- Estadísticas, cola y sugerencias ignoran prendas retiradas y reflejan cambios locales.
- Escritorio conserva carga diferida y miniaturas reducidas.
- No IA, geolocalización adicional, compras reales ni avisos automáticos.

## Review Focus

- Reintento tras perder la respuesta deja una sola instantánea y lavado.
- Borrar/editar el outfit de origen no altera el calendario.
- Deshacer un primer uso no elimina un uso/lavado posterior.
- Un día legado sin instantánea lista usos sin inventar un conjunto.
- Armario vacío/incompleto devuelve estados útiles, no errores.

---

## File Structure

- src/Wardrobe.Contracts/SyncContracts.cs y WearLookContracts.cs: contrato.
- src/Wardrobe.Domain/WearLookHistory.cs y WardrobeUsageInsights.cs: historial, rotación, calidad y métricas.
- src/Wardrobe.Web/Offline/LocalWardrobeState.cs y State/PwaWardrobeState.*.cs: uso y proyección local.
- src/Wardrobe.Api/Application/SyncApplicationService*.cs: validación y revisiones remotas.
- src/Wardrobe.Persistence/WardrobeStore*.cs y Sync/CatalogSnapshotMapper.cs: SQLite/sync escritorio.
- src/Wardrobe.Web/Pages/Outfits.razor y componentes nuevos: calendario, inicio y estadísticas.
- src/Wardrobe.App/TodayView.*, StatisticsView.* y calendario nuevo: paridad WPF.

### Task 1: Contrato sincronizable de looks

**Files:**
- Modify: src/Wardrobe.Contracts/SyncContracts.cs
- Create: src/Wardrobe.Contracts/WearLookContracts.cs
- Test: tests/Wardrobe.Contracts.Tests/SyncContractTests.cs

**Interfaces:**
- Produces: SyncEntityKind.WearLook y WearLookSnapshot(Guid Id, DateOnly Date, IReadOnlyList<string> ItemIds, string? SourceOutfitId, string? SourceOutfitName, long Version, bool IsDeleted).

- [ ] **Step 1: Write the failing test**

Use a look W001,W002, assert its order and parse WearLook from SyncEntityKind.

- [ ] **Step 2: Run test to verify it fails**

Run: dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj --no-restore --filter FullyQualifiedName~SyncContractTests

Expected: FAIL; the entity and snapshot are absent.

- [ ] **Step 3: Implement the contract**

Add enum value without renumbering existing values. Define snapshot separately; callers must reject blank or duplicate item ids.

- [ ] **Step 4: Run test to verify it passes**

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.Contracts tests/Wardrobe.Contracts.Tests; git commit -m "feat: add wearable look sync contract"

### Task 2: Dominio de historial, rotación, calidad y estadísticas

**Files:**
- Create: src/Wardrobe.Domain/WearLookHistory.cs
- Create: src/Wardrobe.Domain/WardrobeUsageInsights.cs
- Modify: src/Wardrobe.Domain/WardrobeVisualStatistics.cs
- Test: tests/Wardrobe.Domain.Tests/WearLookHistoryTests.cs
- Test: tests/Wardrobe.Domain.Tests/WardrobeUsageInsightsTests.cs

**Interfaces:**
- Consumes: WearLookSnapshot, ClothingItem y WearEntry.
- Produces: WearLookHistory.ForMonth, WardrobeUsageInsights.RankToday, GetDataQualityQueue y ComputeUsageSummary.

- [ ] **Step 1: Write failing domain tests**

Assert month filtering, rejected duplicate signatures, first incomplete garment W001, retired item excluded. Cover outfit deleted, deterministic ranking, legacy missing snapshot and empty wardrobe.

- [ ] **Step 2: Run tests to verify they fail**

Run: dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore --filter "FullyQualifiedName~WearLookHistoryTests|FullyQualifiedName~WardrobeUsageInsightsTests"

Expected: FAIL; services absent.

- [ ] **Step 3: Implement pure services**

Rank less-recent garments first with stable tie-breaker; reject same sorted signature. Queue exact priority: color/style unknown, season/occasion, price, composition. Return explicit empties.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.Domain tests/Wardrobe.Domain.Tests; git commit -m "feat: derive wardrobe usage insights"

### Task 3: Estado local web y uso individual con lavado

**Files:**
- Modify: src/Wardrobe.Web/Offline/LocalWardrobeState.cs
- Modify: src/Wardrobe.Web/State/PwaWardrobeState.Wear.cs
- Modify: src/Wardrobe.Web/State/PwaWardrobeState.OutfitWear.cs
- Create: src/Wardrobe.Web/State/PwaWardrobeState.WearLooks.cs
- Modify: src/Wardrobe.Web/State/PwaWardrobeState.Reviews.cs
- Test: tests/Wardrobe.Web.Tests/GarmentWearLookTests.cs
- Test: tests/Wardrobe.Web.Tests/OutfitWearLookTests.cs

**Interfaces:**
- Produces: direct use creates laundry plus a one-item look; outfit use creates one ordered look; GetWearLooks reads them.

- [ ] **Step 1: Write failing state tests**

Use W001 directly: assert Laundry and one look containing W001. Use W002,W001 as outfit: assert exactly that order. Assert retry is idempotent and undo preserves later use/laundry.

- [ ] **Step 2: Run tests to verify they fail**

Run: dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --no-restore --filter "FullyQualifiedName~GarmentWearLookTests|FullyQualifiedName~OutfitWearLookTests"

Expected: FAIL; direct use has no laundry/look.

- [ ] **Step 3: Implement atomic local projection**

Add WearLooks and versions to local state. Enqueue a WearLook operation with accepted use group. Route direct use through same one-item path. Undo only removes its own snapshot if no later use owns it.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.Web tests/Wardrobe.Web.Tests; git commit -m "feat: save look history with garment use"

### Task 4: API/PostgreSQL sincronizado e idempotente

**Files:**
- Modify: src/Wardrobe.Api/Application/SyncApplicationService.cs
- Modify: src/Wardrobe.Api/Application/SyncApplicationService.Laundry.cs
- Modify: src/Wardrobe.Api/Storage files only where enum/schema mapping requires it
- Test: tests/Wardrobe.Api.Tests/WearLookSyncTests.cs
- Test: tests/Wardrobe.Postgres.Tests/WearLookConcurrencyTests.cs

**Interfaces:**
- Consumes: contract and outbox from Tasks 1 and 3.
- Produces: accepted/pulled WearLook revisions, replay-safe receipts and rejected operations for review.

- [ ] **Step 1: Write failing API tests**

Push a wear plus look operation twice and assert one remote WearLook change plus AlreadyApplied receipts. Reject empty/duplicate ids, unknown garment, future date and stale conflict.

- [ ] **Step 2: Run API test to verify it fails**

Run: dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj --no-restore --filter FullyQualifiedName~WearLookSyncTests

Expected: FAIL; API has no WearLook support.

- [ ] **Step 3: Implement validation and revisions**

Validate owner, entity id, source-independent ids, local date, ownership and versions. Persist exact payload; never dereference mutable outfit. Reuse replay logic and transactions.

- [ ] **Step 4: Run API and concurrency tests**

Run: dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj --no-restore --filter FullyQualifiedName~WearLookSyncTests
Run: dotnet test tests/Wardrobe.Postgres.Tests/Wardrobe.Postgres.Tests.csproj --no-restore --filter FullyQualifiedName~WearLookConcurrencyTests

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.Api tests/Wardrobe.Api.Tests tests/Wardrobe.Postgres.Tests; git commit -m "feat: sync immutable wear looks"

### Task 5: Persistencia y sincronización de escritorio

**Files:**
- Modify: src/Wardrobe.Persistence/WardrobeStore.Features.cs
- Modify: src/Wardrobe.Persistence/WardrobeStore.cs
- Modify: src/Wardrobe.Persistence/Sync/CatalogSnapshotMapper.cs
- Modify: src/Wardrobe.DesktopSync/DesktopSyncCoordinator.cs
- Test: tests/Wardrobe.Domain.Tests/DesktopWearLookSyncTests.cs
- Test: src/Wardrobe.App.Smoke/TodayChecks.cs

**Interfaces:**
- Produces: WardrobeStore.GetWearLooks(DateOnly from, DateOnly to) and desktop sync/apply support.

- [ ] **Step 1: Write failing SQLite/desktop test**

Save a W001 look, assert it reads locally, sync it to another store, and open a legacy database with only wear_history without fabricated look.

- [ ] **Step 2: Run test to verify it fails**

Run: dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore --filter FullyQualifiedName~DesktopWearLookSyncTests

Expected: FAIL; SQLite lacks wear-look tables/mapper.

- [ ] **Step 3: Implement migration and mapper**

Create normalized header/items tables preserving order. Add initialization migration and local journal/remote application support.

- [ ] **Step 4: Run test and smoke verification**

Run: dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore --filter FullyQualifiedName~DesktopWearLookSyncTests
Run: dotnet run --project src/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj --no-restore

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.Persistence src/Wardrobe.DesktopSync src/Wardrobe.App.Smoke tests/Wardrobe.Domain.Tests; git commit -m "feat: persist wear looks on desktop"

### Task 6: Web — calendario, rotación y cola de calidad

**Files:**
- Modify: src/Wardrobe.Web/Pages/Outfits.razor
- Create: src/Wardrobe.Web/Components/WearLookCalendar.razor
- Create: src/Wardrobe.Web/Components/DataQualityQueue.razor
- Modify: src/Wardrobe.Web/Components/TodayDashboard.razor and .cs
- Modify: src/Wardrobe.Web/Today/TodayOutfitService.cs
- Modify: src/Wardrobe.Web/Components/GarmentInformation.razor and GarmentDetailsModal.razor
- Test: tests/Wardrobe.Web.Tests/TodayOutfitRotationTests.cs
- Test: tests/Wardrobe.Web.Tests/WearLookCalendarTests.cs

**Interfaces:**
- Consumes: GetWearLooks and Task 2 insight results.
- Produces: Guardados/Calendario tabs, history detail, use feedback, three distinct Today signatures and quality navigation.

- [ ] **Step 1: Write failing tests**

Assert three distinct Today signatures, visible Calendario, legacy label Sin outfit guardado and compact Completar ficha. Assert deletion/rename of source outfit cannot change historical item order/name.

- [ ] **Step 2: Run test to verify it fails**

Run: dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --no-restore --filter "FullyQualifiedName~TodayOutfitRotationTests|FullyQualifiedName~WearLookCalendarTests"

Expected: FAIL; calendar, quality widget and history-aware rotation absent.

- [ ] **Step 3: Implement compact web interactions**

Add accessible Guardados/Calendario tabs, current-month indicators and day detail. Use stored historical fields/current garment media when available. Add last-worn cue and quality widget before collapsed laundry.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.Web tests/Wardrobe.Web.Tests; git commit -m "feat: show wear calendar and quality queue"

### Task 7: Estadísticas web e impacto de ideas de compra

**Files:**
- Create: src/Wardrobe.Web/Pages/Statistics.razor
- Create: src/Wardrobe.Web/Components/WardrobeUsageStatistics.razor
- Modify: src/Wardrobe.Web/Components/AppNavigation.razor
- Modify: src/Wardrobe.Web/Components/WardrobeGapIdeas.razor and GapIdeaModal.razor
- Modify: src/Wardrobe.Domain/WardrobeGapAnalysisJob.cs
- Test: tests/Wardrobe.Web.Tests/WardrobeUsageStatisticsTests.cs
- Test: tests/Wardrobe.Domain.Tests/WardrobeGapImpactTests.cs

**Interfaces:**
- Produces: /estadisticas and typed purchase impact with coverage plus esencial, versátil or prescindible.

- [ ] **Step 1: Write failing tests**

Assert Prendas sin uso and Coste por uso render; assert impact label esencial; assert no idea repeats same slot/color.

- [ ] **Step 2: Run tests to verify they fail**

Run: dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --no-restore --filter FullyQualifiedName~WardrobeUsageStatisticsTests
Run: dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore --filter FullyQualifiedName~WardrobeGapImpactTests

Expected: FAIL; no statistics route or typed impact.

- [ ] **Step 3: Implement readable summaries and impact**

Use bars, chips and text equivalents. Compute coverage from available valid combinations, classify two non-duplicated read-only suggestions.

- [ ] **Step 4: Run tests to verify they pass**

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.Domain src/Wardrobe.Web tests/Wardrobe.Domain.Tests tests/Wardrobe.Web.Tests; git commit -m "feat: add wardrobe statistics and purchase impact"

### Task 8: Escritorio — calendario, uso unificado y resumen

**Files:**
- Modify: src/Wardrobe.App/TodayView.xaml and .cs
- Modify: src/Wardrobe.App/StatisticsView.xaml and .cs
- Create: src/Wardrobe.App/WearCalendarWindow.xaml and .cs
- Modify: src/Wardrobe.App/MainWindow.Today.cs
- Test: src/Wardrobe.App.Smoke/TodayChecks.cs

**Interfaces:**
- Consumes: Task 5 store and Task 2 insights.
- Produces: use-to-laundry parity, calendar access, statistics and compact quality action.

- [ ] **Step 1: Write failing smoke checks**

Assert direct use creates one-item historical look and Today can open calendar. Cover missing photo so only reduced thumbnails can be requested.

- [ ] **Step 2: Run smoke check to verify it fails**

Run: dotnet run --project src/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj --no-restore

Expected: FAIL; desktop lacks history calendar/unified direct use.

- [ ] **Step 3: Implement desktop equivalents**

Wire store unified usage into detail/outfit flows. Add light calendar window, extend statistics with use/cost summaries, defer ItemRow thumbnails until first render.

- [ ] **Step 4: Run smoke check to verify it passes**

Expected: PASS.

- [ ] **Step 5: Commit**

Run: git add src/Wardrobe.App src/Wardrobe.App.Smoke; git commit -m "feat: bring usage insights to desktop"

### Task 9: Verificación offline y rechazo visible

**Files:**
- Modify: tests/Wardrobe.Web.Tests/PublishedWearUndoSyncTests.cs
- Create: tests/Wardrobe.Web.Tests/PublishedWearLookSyncTests.cs
- Modify: tests/Wardrobe.Web.Tests/LocalChangeReviewTests.cs

**Interfaces:**
- Consumes: all prior tasks.
- Produces: browser evidence that local-first, rejection, retry and cross-device recovery preserve history and laundry.

- [ ] **Step 1: Write failing published-flow tests**

Click La he usado hoy, assert one historical look; simulate rejected push, assert review names WearLook.

- [ ] **Step 2: Run test to verify it fails**

Run: dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --no-restore --filter FullyQualifiedName~PublishedWearLookSyncTests

Expected: FAIL; review UI does not understand WearLook.

- [ ] **Step 3: Complete review/retry wiring**

Show rejected look operation in review UI; retry keeps immutable payload and never silently deletes accepted use/laundry.

- [ ] **Step 4: Run focused and release verification**

Run: dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj --no-restore
Run: dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore
Run: dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj --no-restore --filter "FullyQualifiedName~WearLookSyncTests|FullyQualifiedName~GarmentWearSyncTests"
Run: dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --no-restore --filter "FullyQualifiedName~GarmentWearLookTests|FullyQualifiedName~OutfitWearLookTests|FullyQualifiedName~PublishedWearLookSyncTests|FullyQualifiedName~TodayOutfitRotationTests|FullyQualifiedName~WearLookCalendarTests|FullyQualifiedName~WardrobeUsageStatisticsTests"
Run: dotnet build src/Wardrobe.Web/Wardrobe.Web.csproj -c Release --no-restore
Run: dotnet build src/Wardrobe.App/Wardrobe.App.csproj -c Release --no-restore

Expected: PASS. If the known hosted web suite remains blocked, report exact command and focused evidence; do not call it green.

- [ ] **Step 5: Commit**

Run: git add tests/Wardrobe.Web.Tests; git commit -m "test: cover offline wear look recovery"

## Self-Review

- Spec coverage: Tasks 1-5 establish immutable data, use/laundry parity, desktop persistence and sync. Tasks 6-8 build calendar, rotation, quality, stats, impact and desktop parity. Task 9 proves offline/rejection behavior.
- Step scan: every task starts red, implements named interfaces, verifies green and commits.
- Type consistency: WearLookSnapshot is shared; WearLooks local; GetWearLooks read surface.
- Review focus: replay Tasks 3/4/9; deleted source/legacy Tasks 2/6; later undo Task 3; empty data Tasks 2/7.
- Proportion: plan fixes interfaces, test evidence and data boundaries while preserving existing design tokens.
