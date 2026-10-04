# Mejoras del ropero: planes de implementación independientes

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Permitir borrar outfits, crear conjuntos por capas y renovar las portadas del armario.

**Architecture:** Tres entregas independientes, cada una con pruebas y commit propios. Las capas usan posiciones compartidas distintas de las familias del catálogo; borrado y portadas reutilizan el almacenamiento local existente.

**Tech Stack:** C#, .NET, Blazor, WPF, IndexedDB, pruebas xUnit y sincronización existente.

**Spec:** `docs/superpowers/specs/2026-10-04-layered-outfits-showcase-design.md`.

## Global Constraints

- «Cambiar» solo varía posiciones marcadas; mantiene ancla, modo y posiciones opcionales vacías.
- No modificar el inventario real, originales, credenciales ni servicios durante las pruebas.
- Conservar `ItemIds`, identificadores y contrato de sincronización existente.
- No publicar ni fusionar sin autorización específica; commits solo de archivos propios.

## Review Focus

- Outfit modificado en otra pestaña: no borrar ni sobrescribir una versión no revisada (A1).
- Fallo de almacenamiento offline: no mostrar éxito ni perder una operación (A1 y C1).
- Outfit con dos prendas de la misma posición: conservar identificadores y mostrar conflicto (B2).
- Capa opcional vacía: no autocompletar durante rotación (B1).
- Candidata de portada eliminada y sesión cruzando medianoche: sustitución válida sin cambios inesperados (C1).

## Plan A — Eliminar outfits

### Task 1: A1. Persistencia atómica y acción confirmada

**Files:** Modify `src/Wardrobe.Web/State/PwaWardrobeState.cs`, `src/Wardrobe.Web/Components/OutfitDetailsModal.razor`, `src/Wardrobe.Web/Pages/Outfits.razor`; create `tests/Wardrobe.Web.Tests/OutfitDeletionTests.cs`; extend `tests/Wardrobe.Domain.Tests/WardrobeStoreTests.cs` and `tests/Wardrobe.Api.Tests/SyncApplicationServiceTests.cs`.

**Interfaces:** Produce `Task DeleteOutfitAsync(OutfitSnapshot expected, CancellationToken cancellationToken)` in `PwaWardrobeState`. Modal produces `EventCallback<string> OnDeleted`; page closes selection and restores focus to the list heading after deletion.

- [ ] Write failing tests `DeleteOutfitPersistsTombstoneAndOutboxAtomically`, `DeleteOutfitRejectsChangedVersion`, `RepeatedDeleteIsIdempotent`, `PersistenceFailureLeavesOutfitVisible`. Assert `IsDeleted == true`, exactly one pending Delete for a fresh confirmation, unchanged garment/photo collections and no mutation on failure.
- [ ] Run `dotnet test tests/Wardrobe.Web.Tests --filter FullyQualifiedName~OutfitDeletion`; confirm failures express missing behavior.
- [ ] Implement compare-and-save using `TrySaveSnapshotAsync`, existing operation/version conventions and `OutfitChangedException`; update visible state only after persistence. Preserve existing conflicts policy rather than invent a deletion-wins rule.
- [ ] Add modal action menu and inline confirmation with the spec's exact copy, busy state, accessible buttons and error message. Test cancel does not invoke deletion, failure keeps modal open, successful delete closes it; preserve focus trapping and edit-discard protection.
- [ ] Test offline reload and API→desktop propagation of tombstone, with garments and photos unchanged. Run `dotnet test Wardrobe.sln --filter "FullyQualifiedName!~Published"`; expected all selected tests pass.
- [ ] Commit only these files with `feat: allow confirmed offline outfit deletion`.

## Plan B — Outfits por capas

### Task 2: B1. Posiciones y compositor compartido

**Files:** Create `src/Wardrobe.Domain/OutfitSlot.cs`; modify `OutfitComposer.cs`, `OutfitProposalSearch.cs`, `OutfitEligibility.cs` in that directory. Extend `tests/Wardrobe.Domain.Tests/OutfitComposerTests.cs`, `OutfitProposalSearchTests.cs`, `OutfitRotationTests.cs`.

**Interfaces:** Define `enum OutfitSlot { Base, MidLayer, Bottoms, Footwear, Outerwear, Swimwear }` and `static OutfitSlot? OutfitSlots.ForCategory(string category)`. Composer's slot operations consume `OutfitSlot` instead of `CategoryGroup`; catalog taxonomy remains unchanged. Completion requires Base OR MidLayer plus bottoms/calzado, with swimwear eligibility retained.

- [ ] Write failing tests for shirt+sweater coexisting, sweater alone, five pieces, optional empty layers preserved, swimsuit excludes MidLayer/Outerwear, and freshness rotation for each chromatic mode. Assert an unchanged ancla and unmarked IDs after every variation.
- [ ] Run `dotnet test tests/Wardrobe.Domain.Tests --filter "FullyQualifiedName~OutfitComposer|FullyQualifiedName~OutfitProposalSearch|FullyQualifiedName~OutfitRotation"`; confirm new tests fail.
- [ ] Implement role resolver and migrate slot-keyed search/composer interfaces together, preserving catalog enums and rotation ranking. Rank candidates against all other selected layers. Compile all consumers to enumerate required adapters.
- [ ] Run domain tests; expected pass, including many-compatible-candidate rotation regression cases.
- [ ] Commit the tested shared layer changes and compiling adapters as `feat: model separate outfit layers`.

### Task 3: B2. Editor, UX y compatibilidad

**Files:** Modify `src/Wardrobe.Web/State/OutfitEditorSession.cs`, `Components/OutfitEditor.razor`, `OutfitPiecePicker.razor`, `GarmentOutfitPanel.razor`; update slot consumers in `src/Wardrobe.App/WardrobeDashboard.xaml.cs`. Extend `tests/Wardrobe.Web.Tests/OutfitEditorSessionTests.cs`, `OutfitEditingTests.cs`, `OutfitRotationTests.cs` and `tests/Wardrobe.App.Smoke/OutfitCreationChecks.cs`.

**Interfaces:** Consume B1 roles; persisted `OutfitSnapshot.ItemIds` remains unchanged. Session undo and marked-piece state use OutfitSlot; editor activation of an optional slot opens its picker without selecting a garment implicitly.

- [ ] Write failing tests for loading legacy one-top outfits, shirt+sweater round-trip, duplicate shirt conflict preserving exact IDs, removing optional layers, and undo restoring activation/selection. Add API round-trip of five ItemIds without contract changes.
- [ ] Run `dotnet test tests/Wardrobe.Web.Tests --filter "FullyQualifiedName~OutfitEditor|FullyQualifiedName~OutfitEditing|FullyQualifiedName~OutfitRotation"`; confirm failures identify new requirements.
- [ ] Implement «+ Añadir jersey o sudadera» and «+ Añadir camisa o camiseta», remove/fix/mark controls and resolver-based editor reconstruction. Update desktop adapters so editing cannot silently lose MidLayer; explicitly block unsupported legacy edits if necessary.
- [ ] Run full solution tests and native smoke checks. Verify mobile browser: create five-piece outfit, vary only one layer, undo, save, reload offline, sync and reopen on desktop. Verify toolbar stays accessible and no unwanted optional piece appears.
- [ ] Commit reviewed files with `feat: compose and edit layered outfits`.

## Plan C — Portadas rotatorias

### Task 4: C1. Rotación local estable y presentación

**Files:** Create `src/Wardrobe.Web/State/CatalogCoverRotation.cs`, `tests/Wardrobe.Web.Tests/CatalogCoverRotationTests.cs`; modify `State/CatalogBrowseState.cs`, `Components/CatalogBrowser.razor`, `wwwroot/js/wardrobe-indexeddb.js`, `wwwroot/css/app.css` as needed.

**Interfaces:** `CatalogCoverRotation.Select(WardrobeFamily family, IReadOnlyList<string> eligibleIds, DateOnly date, bool renew)` returns `string?`. Persist per-family traversal and active date in private per-device preferences, isolated from catalog/outbox. `CatalogBrowseState` accepts the selected representative ID without changing membership or counts.

- [ ] Write failing tests for zero/one/many candidates, full traversal before repetition, stable reload and rerender, next-day opening, manual renewal, deletion/unavailability fallback and preference-write failure preserving session selection.
- [ ] Run `dotnet test tests/Wardrobe.Web.Tests --filter FullyQualifiedName~CatalogCover`; confirm missing behavior fails.
- [ ] Implement fair ID-based traversal and persisted preferences. Advance date only on armario opening, not midnight timer. Filter eligible covers by availability and verified studio front photo; inspect existing photo metadata and never infer studio status solely from presence of a hash.
- [ ] Connect family tiles and «Renovar escaparate». Preserve catalog order, counts, subtype selection and existing media placeholder; no automatic animations. Handle unavailable storage in memory and clear private preferences on sign-out.
- [ ] Run web tests and browser checks with cached and uncached media offline. Expected same-day stability, neutral missing cover and no catalog reorder.
- [ ] Commit only reviewed cover files with `feat: rotate wardrobe family covers`.

## Handoff

Review this plan before product changes. Recommended execution: native in this isolated worktree, A → B → C, with focused verification after each delivery and a whole-branch review at the end. Publishing and merging remain separate actions.
