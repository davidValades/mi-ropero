# Lavado automático selectivo Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Registrar todos los usos, pero aplicar la retención automática de lavado de 96 horas solo a camisetas, camisas, polos, bañadores y ropa deportiva.

**Architecture:** Una política de dominio determinará si una categoría activa lavado automático. El protocolo seguirá usando grupos `WearWithLaundry` para preservar la identidad atómica del look, con una marca compatible que indica si cada miembro crea una retención. Web, escritorio y API proyectarán esa misma marca.

**Tech Stack:** .NET 10, C#, WPF, Blazor WebAssembly/PWA, SQLite, ASP.NET Core, EF Core, xUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-10-13-selective-auto-laundry-design.md`

## Global Constraints

- Registrar el uso de todas las prendas seleccionadas.
- Aplicar automáticamente 96 horas solo a `Camiseta`, `Camisa`, `Polo`, `Bañador` y `Ropa deportiva`.
- No aplicar automáticamente lavado a `Sudadera`, `Jersey`, calzado, pantalones, abrigos, accesorios ni categorías desconocidas.
- Mantener el envío manual a lavado existente y no cambiar retrospectivamente retenciones ya creadas.
- Mantener compatibilidad: la ausencia de la nueva marca en `WearWithLaundrySnapshot` sigue significando lavado temporizado.
- Sin IA ni cambios de historial ya sincronizado.

## Review Focus

- Variantes con tildes o mayúsculas de categorías permitidas deben decidir igual; Task 1.
- Un look mixto debe conservar todos los IDs y crear retención solo para miembros permitidos; Tasks 2 y 3.
- Un sobre antiguo sin marca debe seguir creando retención; Task 2.
- Deshacer un uso sin lavado no debe alterar una retención manual posterior; Task 3.
- Reintento o pull remoto no puede materializar una retención para un miembro sin lavado; Task 4.

---

### Task 1: Política y contrato de lavado selectivo

**Files:**
- Create: `src/Wardrobe.Domain/AutomaticLaundryPolicy.cs`
- Modify: `src/Wardrobe.Contracts/LaundryContracts.cs`
- Test: `tests/Wardrobe.Domain.Tests/AutomaticLaundryPolicyTests.cs`
- Test: `tests/Wardrobe.Contracts.Tests/WearLookEnvelopeTests.cs`

**Interfaces:**
- Produces: `AutomaticLaundryPolicy.RequiresTimedHold(string? category) -> bool`.
- Produces: `WearWithLaundrySnapshot.AppliesTimedLaundryHold` (`bool?`, where `null` means `true` for historical payloads) and a computed `HasTimedLaundryHold`.

- [ ] **Step 1: Write failing policy and compatibility tests**

Add `RequiresTimedHoldRecognizesOnlyFrequentWashCategories` for permitted categories, accented/case variants, `Sudadera`, `Jersey`, `Zapatillas`, `Pantalón`, unknown and null. Add `LegacyLaundryEnvelopeDefaultsToTimedHold` for JSON without the marker.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore --filter "FullyQualifiedName~AutomaticLaundryPolicyTests"` and `dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj --no-restore --filter "FullyQualifiedName~WearLookEnvelopeTests"`.

Expected: FAIL because policy and marker do not exist.

- [ ] **Step 3: Implement policy and nullable marker**

Normalize category text using the existing diacritic convention, return true only for the approved categories, and treat a missing marker as true.

- [ ] **Step 4: Run test to verify it passes**

Run the commands from Step 2. Expected: PASS.

- [ ] **Step 5: Commit**

Stage only Task 1 files and commit `feat: define selective automatic laundry policy`.

### Task 2: Web y API proyectan grupos mixtos

**Files:**
- Modify: `src/Wardrobe.Web/State/PwaWardrobeState.OutfitWear.cs`
- Modify: `src/Wardrobe.Web/Offline/LocalWardrobeState.cs`
- Modify: `src/Wardrobe.Api/Application/SyncApplicationService.Laundry.cs`
- Test: `tests/Wardrobe.Web.Tests/OutfitLaundryOfflineTests.cs`
- Test: `tests/Wardrobe.Api.Tests/OutfitLaundrySyncTests.cs`

**Interfaces:**
- Consumes: `AutomaticLaundryPolicy.RequiresTimedHold` and `WearWithLaundrySnapshot.HasTimedLaundryHold`.
- Produces: grupos con un look inmutable donde solo miembros aplicables tienen retención.

- [ ] **Step 1: Write failing web/API tests**

Add `MixedOutfitKeepsLookButOnlyFrequentWashPiecesEnterLaundry` using camiseta and zapatillas. Assert both wear records share look/group identity, only camiseta gets `Laundry`, and footwear marker is false. Add API coverage applying that group and persisting both wears while only changing camiseta availability.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --no-restore --filter "FullyQualifiedName~OutfitLaundryOfflineTests"` and `dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj --no-restore --filter "FullyQualifiedName~OutfitLaundrySyncTests"`.

Expected: FAIL because every member currently acquires a timed hold.

- [ ] **Step 3: Project the marker in web and API**

Set the marker from category when enqueueing. Always write wear/look history, but validate and write laundry state only when `HasTimedLaundryHold`; preserve legacy envelopes as timed holds. Bump `outfitLaundryProtocol` to 2 and block a queue containing a no-hold member from an older server, so an older API cannot turn excluded garments into laundry.

- [ ] **Step 4: Run test to verify it passes**

Run the commands from Step 2. Expected: PASS.

- [ ] **Step 5: Commit**

Stage only Task 2 files and commit `feat: skip automatic laundry for excluded web categories`.

### Task 3: Escritorio y deshacer conservan la regla

**Files:**
- Modify: `src/Wardrobe.Persistence/WardrobeStore.WearLooks.cs`
- Modify: `src/Wardrobe.Persistence/WardrobeStore.cs`
- Test: `tests/Wardrobe.Domain.Tests/DesktopWearLookSyncTests.cs`
- Test: `tests/Wardrobe.Domain.Tests/LaundryPersistenceTests.cs`

**Interfaces:**
- Consumes: Task 1 policy and envelope marker.
- Produces: escritorio que registra uso/look para cada prenda sin bloquear calzado, jerseys o sudaderas automáticamente.

- [ ] **Step 1: Write failing desktop tests**

Add `DesktopMixedOutfitOnlyHoldsFrequentWashPieces` and `UndoNonLaundryWearPreservesManualLaundry`. Assert look preserved, only camiseta held, and a later manual footwear hold remains intact.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore --filter "FullyQualifiedName~DesktopWearLookSyncTests|FullyQualifiedName~LaundryPersistenceTests"`.

Expected: FAIL because desktop currently assigns every member a hold.

- [ ] **Step 3: Apply policy in SQLite use and undo projection**

Set envelope marker from `item.Category`; write availability/laundry only for hold-bearing members. Preserve provenance for every member and release only a matching automatic hold on undo.

- [ ] **Step 4: Run test to verify it passes**

Run the command from Step 2. Expected: PASS.

- [ ] **Step 5: Commit**

Stage only Task 3 files and commit `feat: apply selective laundry policy on desktop`.

### Task 4: Recuperación y regresión de sincronización

**Files:**
- Modify: `tests/Wardrobe.Web.Tests/PublishedWearLookSyncTests.cs`
- Modify: `tests/Wardrobe.Postgres.Tests/WearLookConcurrencyTests.cs`
- Modify: `tests/Wardrobe.Api.Tests/WearLookSyncTests.cs`

**Interfaces:**
- Consumes: Tasks 1–3.
- Produces: evidencia de offline reload, replay y persistencia de grupos mixtos.

- [ ] **Step 1: Write failing integration tests**

Add a published flow for camiseta + zapatillas offline; after IndexedDB reload only camiseta is in basket. Add replay coverage proving no delayed footwear hold appears.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --no-restore --filter "FullyQualifiedName~PublishedWearLookSyncTests"`; run the Postgres suite with its temporary test database procedure.

Expected: FAIL until Tasks 1–3 project the marker end-to-end.

- [ ] **Step 3: Fix only integration gaps exposed by tests**

Do not add user-facing behavior. Correct serialization, replay or projection gaps while retaining the immutable group and legacy default.

- [ ] **Step 4: Run release verification**

Run Contracts, Domain and API test projects; run Web tests filtered to `OutfitLaundryOfflineTests|PublishedWearLookSyncTests|GarmentWearLookTests`; then `dotnet build Wardrobe.sln -c Release --no-restore`.

Expected: PASS with no new warnings or errors.

- [ ] **Step 5: Commit**

Stage only Task 4 files and commit `test: cover selective automatic laundry synchronization`.

## Self-Review

- Spec coverage: Tasks 1–3 apply category rule, preserve manual laundry and prevent retrospective changes; Task 4 covers offline and replay.
- Step scan: every task has RED, GREEN and commit steps with exact behavior.
- Type consistency: the nullable marker is always read through `HasTimedLaundryHold`; its absence keeps legacy timed-laundry behavior.
- Review focus: each listed failure mode has an owning test task.
- Proportion: four reviewable tasks cover one shared protocol change without unrelated UI work.
