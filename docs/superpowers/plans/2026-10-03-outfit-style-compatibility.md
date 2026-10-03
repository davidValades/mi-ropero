# Conjuntos coherentes por estilo y ocasión — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Recomendar prendas compatibles por estilo y ocasión antes de ordenar por color, conservando la selección manual, los outfits existentes y la sincronización.

**Architecture:** Un perfil persistido por prenda y un evaluador puro compartido separan elegibilidad manual de recomendación automática. Un buscador de conjuntos valida todas las parejas; la sesión web conserva la ocasión sin incorporarla al contrato de outfits. La API protege perfiles frente a clientes antiguos y el escritorio permite corregirlos.

**Tech Stack:** C#/.NET 10, WPF, Blazor WebAssembly, SQLite, ASP.NET Core/EF Core, xUnit, Microsoft.Playwright. Reutilizar dependencias y servicios actuales.

**Spec:** `docs/superpowers/specs/2026-10-03-outfit-style-compatibility-design.md`, aprobada el 2026-10-03.

## Global Constraints

- `GarmentStyleProfile`: `Unknown=0`, `Training=1`, `Casual=2`, `SmartCasual=3`, `Dress=4`, `Beach=5`.
- Ocasiones visibles: **Diario · Arreglado · Deportivo**, independientes de **Fácil · Tonal · Contraste**.
- Training con SmartCasual o Dress se excluye de recomendación automática; Beach con Dress también.
- Unknown es consultable y elegible manualmente, pero no completa automáticamente una propuesta.
- Cambiar ocasión no reemplaza piezas ni añade un campo a `OutfitSnapshot`.
- `Choose` valida elegibilidad, no pertenencia a Recomendadas; avisos de estilo no bloquean un guardado manual válido.
- Sin IA, servicios nuevos, dependencias nuevas ni cambios a credenciales, fotografías, políticas de conflicto o autenticación.
- Conservar base fijada, abrigo opcional, restricciones de baño, disponibilidad, cola y borradores concurrentes.
- La revisión inicial nunca decide un perfil solo por la marca; casos dudosos permanecen Unknown.
- Trabajar aislado; no actualizar la app instalada ni aplicar datos reales hasta verificar la copia y coordinar su cierre.
- Publicar API compatible antes que clientes; clasificar el catálogo real después. Publicación requiere autorización posterior.

## Review Focus

1. Clientes antiguos con nombres JSON PascalCase/camelCase, campo omitido o Unknown explícito: preservar solo en ausencia, nunca borrar por accidente (tarea 3).
2. Base sin identificador fijo en el constructor del compositor de escritorio: la primera selección debe guiar la ocasión y permitir completar manualmente el outfit (tarea 5).
3. Corrección remota de estilo durante un borrador o guardado: actualizar sugerencias sin borrar selección ni ocasión ni cambios todavía no guardados (tarea 7).
4. Única solución compatible escondida tras muchos candidatos del mismo color: no truncar candidatos ni ocultar un conjunto completo por selección voraz (tarea 6).
5. Revisión inicial repetida o manifiesto obsoleto: no duplicar operaciones ni sobrescribir una corrección concurrente (tarea 10).

## Preparación y mapa de archivos

Base documental comprobada: rama `docs/outfit-style-compatibility`, commit `540262a`, en la copia `C:/Users/David/Documents/Codex/2026-09-28/continua/work/web-visual-wardrobe`. La app instalada usa otra copia, en main. La copia documental es un worktree ya existente: comprobar su estado con using-git-worktrees antes de ejecutarlo y crear allí una rama de implementación si continúa limpio; no crear otra copia innecesaria ni cambiar main.

Responsabilidades nuevas:

- `Wardrobe.Domain/GarmentStyle.cs`: valores y etiquetas compartidas.
- `Wardrobe.Domain/OutfitStyleRules.cs`: compatibilidad y afinidad, sin color ni almacenamiento.
- `Wardrobe.Domain/OutfitEligibility.cs`: piezas activas y restricciones existentes de disponibilidad/baño, sin estilo.
- `Wardrobe.Domain/OutfitProposalSearch.cs`: solución conjunta, sin construir un compositor mutable.
- `Wardrobe.Persistence/WardrobeStore.StyleReview.cs`: aplicación condicional y transaccional de perfiles mediante el diario existente.
- `Wardrobe.StyleReview` en `tools/`: herramienta local de manifiesto y comprobación, sin tokens ni cliente cloud propio.

Los archivos modificados se detallan en cada tarea. Los tests de persistencia viven actualmente en `tests/Wardrobe.Domain.Tests`; no crear un proyecto de tests nuevo. Carpetas relativas del mapa: `src/` y `tests/`. Los manifiestos/evidencias reales se guardan bajo `artifacts/style-review/` local, fuera de Git; comprobar su exclusión antes de generar datos privados.

Dependencias: 1 → 2 → 3; 1 → 4 → 5 → 6 → 7 → 8; 2/5/6 → 9; 2/3/9 → 10; todas → 11. Ejecutar en orden numérico para facilitar revisión y mantener commits de backend separables para la publicación por fases.

## Task 1: Perfil de estilo y contrato compatible

**Files:** Create `src/Wardrobe.Domain/GarmentStyle.cs`, `tests/Wardrobe.Domain.Tests/StyleFixtures.cs`; modify `src/Wardrobe.Domain/ClothingItem.cs`, `src/Wardrobe.Contracts/CatalogContracts.cs`; test `tests/Wardrobe.Domain.Tests/ClothingItemTests.cs`, `tests/Wardrobe.Contracts.Tests/SyncContractTests.cs`.

**Interfaces:** `ClothingItem.StyleProfile { get; private set; }`, `void SetStyleProfile(GarmentStyleProfile value)`; `GarmentSnapshot` añade al final `GarmentStyleProfile StyleProfile = GarmentStyleProfile.Unknown`. `GarmentStyle.Label(profile)` devuelve Sin revisar/Deportivo · entrenamiento/Casual · urbano/Casual arreglado/De vestir/Playa. Helper de tests `StyleFixtures.Item(string id, string category, GarmentStyleProfile profile, ColorFamily color = ColorFamily.White)` crea una prenda con perfil explícito.

- [ ] Escribir `StyleProfileDefaultsToUnknownAndRejectsUndefinedValues`: `Assert.Equal(GarmentStyleProfile.Unknown, ClothingItem.Create("W1", "Camisa").StyleProfile)`; `Assert.Throws<ArgumentOutOfRangeException>(() => item.SetStyleProfile((GarmentStyleProfile)99))`. Añadir `LegacyGarmentWithoutStyleDeserializesAsUnknown` y `StyleProfileRoundTripsWithStableNumericValues`: eliminar la propiedad del JSON de fixture, deserializar, comparar Unknown y los enteros 0–5; fotos e identificador permanecen iguales.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests --filter StyleProfile` y `dotnet test tests/Wardrobe.Contracts.Tests --filter "Style|LegacyGarment"`; esperar fallo por interfaz ausente, no por errores de fixture.
- [ ] Implementar únicamente enum, etiquetas, propiedad validada, parámetro opcional y helper.
- [ ] Repetir comandos y ejecutar todos los tests de Contracts; todos deben pasar sin cambiar constructores existentes.
- [ ] Commit explícito de esos archivos: `feat: add backward-compatible garment style profiles`.

## Task 2: SQLite, mapeadores y copias de seguridad

**Files:** Modify `src/Wardrobe.Persistence/WardrobeStore.cs`, `WardrobeStore.Features.cs`, `Sync/CatalogSnapshotMapper.cs`, `src/Wardrobe.Web/State/WebCatalogMapper.cs`, `src/Wardrobe.DesktopSync/LocalPhotoProvider.cs`; test `tests/Wardrobe.Domain.Tests/WardrobeStoreTests.cs`, `LocalSyncJournalTests.cs`, `LocalPhotoProviderTests.cs`, `tests/Wardrobe.Web.Tests/LocalWardrobeStateTests.cs`.

**Interfaces:** APIs actuales `Save`, `GetById`, `ApplyRemoteSnapshot`, `CatalogSnapshotMapper.ToGarment/ToClothingItem`, `WebCatalogMapper.ToDomain` transportan StyleProfile. Columna `style_profile INTEGER NOT NULL DEFAULT 0` en migración incremental. `SetStyleProfile` es la ruta de asignación validada.

- [ ] Escribir `StyleMigrationPreservesLegacyMetadataAndPhotos`: sobre DB temporal, quitar la columna nueva, inicializar dos veces, comprobar Unknown y equivalencia de todos los campos/fotos anteriores. `StyleSaveQueuesProfileAndBackupRestoresIt`: guardar SmartCasual, leer perfil en la operación, crear backup temporal y reabrir su DB; `Assert.Equal(GarmentStyleProfile.SmartCasual, restored.StyleProfile)`. `WebMappingKeepsProfileAndLegacyUnknown` compara ambos mapeadores. `LegacyPhotoPreparationKeepsStyleFieldAbsent` comprueba que enriquecer fotos de una operación antigua no añade Unknown; `ExplicitStyleSurvivesPhotoPreparation` conserva un valor explícito, incluso cero.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests --filter "StyleMigration|StyleSave|LegacyPhotoPreparation|ExplicitStyleSurvivesPhoto"` y `dotnet test tests/Wardrobe.Web.Tests --filter WebMapping`; esperar fallo de conservación.
- [ ] Extender esquema incremental, parámetros, UPDATE/INSERT, lectura y mapeadores. `LocalPhotoProvider.PrepareAsync` actualmente deserializa y vuelve a serializar el snapshot: conservar la ausencia original del campo al enriquecer fotos, para no convertirla en un restablecimiento explícito. Detectar presencia sin distinción de mayúsculas y retirar la propiedad del JSON enriquecido únicamente cuando estaba ausente; no cambiar la operación almacenada ni su identidad. No reescribir la cola antigua ni inicializar/migrar la base real durante tests.
- [ ] Repetir tests y ejecutar `dotnet test tests/Wardrobe.Domain.Tests --filter "WardrobeStore|LocalSyncJournal|LocalPhotoProvider"`; comprobar preservación de outbox, fotos y versiones.
- [ ] Commit: `feat: persist and sync garment style profiles`.

## Task 3: API que conserva perfiles al recibir clientes antiguos

**Files:** Create `src/Wardrobe.Api/Application/GarmentStylePayload.cs`; modify `src/Wardrobe.Api/Application/SyncApplicationService.cs`; test `tests/Wardrobe.Api.Tests/SyncApplicationServiceTests.cs`, `SyncFixtures.cs`.

**Interfaces:** `GarmentStylePayload.PreserveWhenAbsent(string incomingJson, string? currentJson)` devuelve JSON efectivo. Localizar la propiedad `StyleProfile` sin distinción de mayúsculas; rechazar nombres duplicados de esa propiedad o valores explícitos nulos/no definidos como `invalid_payload`. Campo ausente + estado sin perfil → Unknown; ausente + perfil existente → conservar; Unknown explícito → restablecer.

- [ ] Escribir `LegacyUpsertPreservesStyleInStateAndPull`, con Theory para PascalCase/camelCase; guardar SmartCasual, enviar edición de marca sin campo y comprobar perfil SmartCasual tanto en EntityStates como en último pull, y marca nueva. `ExplicitUnknownClearsStyle` exige Unknown; `RepeatedLegacyReceiptDoesNotReapplyOrDuplicateHistory` exige misma revisión y un único cambio; `LosingForeignOrInvalidStyleOperationCannotMutateProfile` cubre conflicto perdido, otro propietario, null, 99 y propiedad duplicada. `LegacyDeleteAndRestoreKeepStyle` conserva perfil y semántica de borrado/restauración.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Api.Tests --filter "LegacyUpsert|ExplicitUnknown|LegacyReceipt|InvalidStyle|LegacyDelete"`; esperar fallos de pérdida de perfil o validación.
- [ ] Integrar payload efectivo tras autorización/identidad y resolución del ganador, dentro de la transacción existente. Usar el mismo JSON efectivo en estado y revisión; conservar payload original recibido en SyncOperations y estado previo en historial. Replay conserva su recibo, no vuelve a fusionar. No cambiar fecha, BaseVersion, OperationId ni desempate.
- [ ] Repetir y ejecutar `dotnet test tests/Wardrobe.Api.Tests`; todos pasan. Verificar lote ordenado de una clasificación nueva seguido de edición antigua pendiente.
- [ ] Commit separado de backend: `fix: preserve style metadata across legacy sync clients`.

## Task 4: Evaluación pura de ocasión y compatibilidad

**Files:** Create `src/Wardrobe.Domain/OutfitStyleRules.cs`, `tests/Wardrobe.Domain.Tests/OutfitStyleRulesTests.cs`; modify `GarmentStyle.cs`.

**Interfaces:** `OutfitOccasion { Daily=0, Smart=1, Sport=2 }`; `OutfitStyleRules.DefaultOccasion(GarmentStyleProfile profile)`; `Assess(OutfitOccasion occasion, ClothingItem anchor, IReadOnlyCollection<ClothingItem> items)` → `OutfitStyleAssessment(bool IsCompatible, bool RequiresReview, int AffinityPenalty, string? Reason)`. Menor penalización gana. `OutfitOccasionLabels.Label(occasion)` devuelve Diario/Arreglado/Deportivo.

- [ ] Escribir una Theory para toda la matriz de perfiles de la especificación; misma respuesta con parejas invertidas y marca cambiada. `UnknownIsReviewRequiredNotConfirmedCompatible` exige `IsCompatible=false`, `RequiresReview=true`. `SmartChinoAndTrainingShoeNeverAutomaticallyPair` exige incompatibilidad en Daily y Smart. `DefaultOccasionMatchesApprovedProfiles` comprueba Training→Sport, SmartCasual/Dress→Smart y resto→Daily.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests --filter OutfitStyleRules`; esperar fallo de interfaces ausentes.
- [ ] Implementar evaluación de todas las parejas únicas y perfiles admitidos. Penalización individual: igual a base=0; Daily Casual/SmartCasual=1 y otros admitidos=2; Smart otro perfil admitido=1; Sport Training=0. Sumar sin incorporar puntuaciones cromáticas. Unknown o ocasión incompatible de la base no confirman compatibilidad. No leer marca ni deducir perfiles.
- [ ] Repetir tests; añadir `ThreePiecesRejectAnIncompatibleNonAnchorPair` y comprobar que no basta con evaluar solo la base.
- [ ] Commit: `feat: evaluate outfit occasion and style compatibility`.

## Task 5: Elegibilidad manual independiente de las sugerencias

**Files:** Create `src/Wardrobe.Domain/OutfitEligibility.cs`; modify `OutfitComposer.cs`, `ColorRules.cs`, `ContextualPalette.cs` solo si exige pasar la ocasión; test `tests/Wardrobe.Domain.Tests/OutfitComposerTests.cs`, `WardrobeRulesTests.cs`, `ContextualPaletteTests.cs`.

**Interfaces:** `OutfitEligibility.ActiveSlotsFor(ClothingItem? anchor)` y `IsEligible(ClothingItem item, CategoryGroup slot, IReadOnlyList<CategoryGroup> activeSlots)`. Constructor compatible `OutfitComposer(wardrobe, anchorId, OutfitOccasion? occasion = null)`; `Occasion`, `SetOccasion(OutfitOccasion occasion)`, `EligibleCandidates(CategoryGroup group)`, `StyleAssessment`. `Candidates` sigue proyectando Recomendadas; `Choose`/refresh utilizan elegibles. `RecommendedCandidates` conserva `OutfitCandidate` y ordena por penalización de estilo, después Score/HarmonyPriority/Id. `OutfitRecommendationEngine.GetFor(anchor, wardrobe, OutfitOccasion? occasion = null)` aplica el mismo criterio a sugerencias de una pieza.

- [ ] Escribir `TrainingShoesAreManualOnlyForSmartChinos`: `Assert.DoesNotContain(draft.RecommendedCandidates(Footwear), c => c.Item.Id == "SPORT")`; `Assert.Contains(draft.EligibleCandidates(Footwear), i => i.Id == "SPORT")`; al elegirla, `Assert.Equal("SPORT", draft.Selected(Footwear)!.Id)` y assessment incompatible. `StyleAffinityPrecedesPerfectColor`, `StyleRefreshDoesNotRemoveManualChoice`, `FirstManualBaseSetsDefaultOccasionUntilUserOverrides` y `ContextEligibilityKeepsSwimwearAndAvailabilityRules` fijan los otros límites.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests --filter "TrainingShoes|StyleAffinity|StyleRefresh|FirstManualBase|ContextEligibility"`; esperar fallos funcionales.
- [ ] Extraer sin cambiar las reglas existentes de baño/disponibilidad. Validar ocasión en SetOccasion; no reemplazar piezas. Sin AnchorId, usar primera selección como referencia estable y ocasión inicial; tras SetOccasion explícito no recalcularla. Si la referencia se quita, elegir otra pieza determinista sin cambiar una ocasión explícita. Filtrar candidatos contra todas las selecciones de otros tipos.
- [ ] Repetir tests. Adaptar fixtures cromáticos existentes con perfiles explícitos, sin convertir Unknown automáticamente. Añadir regresión del motor de una pieza para que el panel de escritorio no conserve sugerencias incoherentes.
- [ ] Commit: `feat: separate manual outfit choices from recommendations`.

## Task 6: Búsqueda de conjuntos completos y cambios conjuntos

**Files:** Create `src/Wardrobe.Domain/OutfitProposalSearch.cs`, `tests/Wardrobe.Domain.Tests/OutfitProposalSearchTests.cs`; modify `StyledOutfitEngine.cs`, `OutfitComposer.cs`, `WardrobeFeatures.cs` (CompleteOutfitEngine); test `StyledOutfitTests.cs`, `OutfitComposerTests.cs`, `WardrobeFeaturesTests.cs`.

**Interfaces:** `OutfitProposalSearch.Find(ClothingItem anchor, IReadOnlyCollection<ClothingItem> wardrobe, OutfitOccasion occasion, PaletteIntent? intent, IReadOnlyCollection<ClothingItem>? fixedItems = null, IReadOnlyCollection<string>? previousSelectionIds = null, bool includeOptionalOuterwear = false)` → `OutfitSearchResult(CompleteOutfit Outfit, bool PaletteAvailable, string Explanation)`. `StyledOutfitEngine.GetFor(anchor, wardrobe, bool includeSwimwear = false, OutfitOccasion? occasion = null, IReadOnlyCollection<ClothingItem>? fixedItems = null)` mantiene el resultado actual. El buscador no construye OutfitComposer, evitando recursión.

- [ ] Escribir `SearchRejectsNonAnchorIncompatiblePairs`, `SearchFindsOnlyValidSolutionBeyondFirstHundredCandidates`, `InputPermutationDoesNotChangeProposal`, `PartialProposalDoesNotUseUnknownAsFiller`, `OneAccentOnlyAndMissingNeutralRemainHonest` y `PinnedCoatIsAssessedButOptionalCoatIsNotAdded`. Comprobar `Assert.True(OutfitStyleRules.Assess(occasion, anchor, proposal.Outfit.Items).IsCompatible)` para cada propuesta automática con base clasificada.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests --filter "OutfitProposalSearch|StyledOutfit"`; exigir fallos de comportamiento antes de implementar.
- [ ] Implementar búsqueda por tipos con evaluación completa y poda de incompatibilidades. Balanced permite neutros; Related necesita una pieza relacionada y admite relacionadas/neutras; Accent necesita exactamente un acento y resto neutro. Sin intent, solo coherencia y color. Comparar primero número de piezas obligatorias cubiertas y presencia de la armonía solicitada, después penalización de estilo, puntuación de todos los pares y firma de IDs ordinal. Con previousSelectionIds, entre soluciones de igual integridad, armonía y penalización preferir una selección distinta antes del desempate cromático; no degradar una completa a parcial solo para variar. Para acelerar, agrupar candidatos equivalentes por tipo/perfil/color efectivo tras elegibilidad y disponibilidad; conservar el representante de menor ID, y el menor ID fuera de previousSelectionIds si se pide variar. Esta reducción solo se admite porque esas propiedades determinan todas las reglas, no como límite arbitrario de candidatos.
- [ ] En caso de base/fijadas desconocidas o incompatibles, conservar fijadas, no rellenar ni afirmar PaletteAvailable; devolver motivo. Excluir abrigo no fijado de la búsqueda salvo includeOptionalOuterwear: ChangeUnlocked solo lo activa si ya había abrigo seleccionado. En ese caso añadir la pieza opcional entre soluciones de igual integridad/armonía si es compatible, sin convertirla en requisito ni usarla como relleno de un tipo obligatorio. Base/fijadas abrigo siempre se incluyen. StyledOutfitEngine conserva gate de baño y color desconocido actuales. Constructor/ChangeUnlocked usan búsqueda conjunta con fijadas; ChangeUnlocked pasa previousSelectionIds para no devolver siempre el mismo conjunto. `Change(slot)` busca alternativa compatible individual. Cambiar no fijadas nunca sobreescribe fijadas manuales.
- [ ] Delegar CompleteOutfitEngine al buscador compartido, devolver variantes distintas sin inventar prendas ni añadir abrigo. Actualizar fixtures conocidos, conservando tests de restricciones existentes. Añadir `ShuffleCanReplaceTwoUnpinnedPiecesWithoutGreedyDeadEnd`, `LockedManualConflictIsKeptWithNoAutomaticFiller`, `ShuffleKeepsCompatibleOptionalCoatButNeverAddsUnchosenCoat`.
- [ ] Ejecutar suite Domain; medir diez búsquedas sobre 1.000 prendas sintéticas tras calentamiento, en la misma máquina y en navegador al cerrar tarea 11. Registrar tiempo y representantes explorados; objetivo p95 inferior a 500 ms por conjunto en Chromium de prueba. Si no se cumple, optimizar sin descartar soluciones y repetir, sin afirmar rendimiento de iPhone no probado.
- [ ] Commit: `feat: generate whole outfits with coherent style constraints`.

Ampliación solicitada por el usuario durante la ejecución: `OutfitComposer.ChangeUnlocked(PaletteIntent? intent = null)` pasa la armonía al buscador. Tarea 7 pasa `ActiveStyle`, conserva su valor y no aplica una alternativa cuya PaletteAvailable sea false o cuya integridad/afinidad sea peor. Añadir regresiones para las tres estrategias, variación de una sola pieza, base fija y ausencia de alternativa; tarea 8 verifica el flujo Tonal → Otra combinación y mensaje sin alternativa. Personalizado usa intent null. No cambia publicación ni datos reales.

## Task 7: Sesión web estable, avisos y caché de propuestas

**Files:** Modify `src/Wardrobe.Web/State/OutfitEditorSession.cs`; test `tests/Wardrobe.Web.Tests/OutfitEditorSessionTests.cs`, `OutfitEditingTests.cs`, `FinalReviewRegressionTests.cs`; modify `WebFixtures.cs` para perfiles explícitos.

**Interfaces:** `OutfitEditorSession.Occasion`, `void SetOccasion(OutfitOccasion occasion)`, `OutfitStyleAssessment? StyleAssessment`. `Issues` conserva exclusivamente bloqueos existentes; incompatibilidad/Unknown no se añade a Issues. `Proposals` se cachea por catálogo, ocasión y piezas fijadas; no por nombre o render. Rebuild utiliza EligibleCandidates para cargar selecciones exactas.

- [ ] Escribir `ChangingOccasionDoesNotChangeSelectionOrDirtyState`: abrir outfit limpio, capturar IntendedIds, SetOccasion(Sport), `Assert.Equal(before, session.IntendedIds)` y `Assert.False(session.IsDirty)`. `LegacyMixedStyleOutfitOpensEditsAndDuplicatesWithoutReplacement`, `RemoteStyleCorrectionKeepsDraftOccasionAndManualIds`, `CaptureAndCopyKeepOccasionDuringPendingSave`, `RepeatedProposalReadReusesCacheUntilRelevantChange` fijan persistencia/caché.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests --filter "Occasion|MixedStyle|RemoteStyle|ProposalRead"`; esperar fallo.
- [ ] Añadir preferencia de sesión, copiarla en CaptureForSave/CopyDraft, conservarla en refresh/rebuild; Reload conserva ocasión explícita. Reparar base solo recalcula ocasión si no había elección explícita. Separar aviso de guardado y limpiar ActiveStyle al cambiar ocasión sin tocar IntendedIds/Fingerprint. ApplyStyle aplica piezas de la solución como una única transición antes de reevaluar, sin competir con la selección previa.
- [ ] Repetir tests y ejecutar `dotnet test tests/Wardrobe.Web.Tests --filter "OutfitEditorSession|OutfitEditing|FinalReviewRegression"`; CAS/ediciones durante guardado permanecen verdes.
- [ ] Commit: `feat: add stable occasion-aware web outfit sessions`.

## Task 8: Selector visual web y elección manual clara

**Files:** Modify `src/Wardrobe.Web/Components/OutfitEditor.razor`, `OutfitPiecePicker.razor`, `GarmentDetailsModal.razor`, `src/Wardrobe.Web/wwwroot/css/app.css`; test `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`, `OutfitFlowTests.cs`, `PublishedPwaHost.cs` para fixtures.

**Interfaces:** Editor presenta Occasion y StyleAssessment de tarea 7. Picker añade modo Recomendadas/Ver todas las prendas; el filtro cromático Todas se etiqueta Todas las armonías. Elegibles manuales usan GarmentCard existentes, sin duplicar proveedor fotográfico.

- [ ] Añadir E2E `OccasionPickerSeparatesColorStrategiesFromManualCatalog`: chinos SmartCasual; zapatilla Training ausente en Recomendadas, visible al pulsar Ver todas las prendas; elección conserva foto/ID y aviso, guardado completo habilitado. `NoReviewedFootwearShowsGapInsteadOfFiller`, `OccasionControlsExposeSelectedStateAndKeepFocus`, `ProfileIsVisibleInGarmentDetails` comprueban vacíos, accesibilidad y datos.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests --filter "OccasionPicker|ReviewedFootwear|OccasionControls|ProfileIsVisible"`; esperar fallo funcional contra interfaz antigua.
- [ ] Implementar chips compactos con aria-pressed y selección visible sin depender del color, ayuda breve tras Cómo combinar, y aviso fuera de tarjetas. No añadir modal o navegación extra. Recomendadas puede incluir Sin guía de color cuando el perfil sí es conocido. Ver todas no afirma armonía estilística; elige por foto, conserva restricciones de disponibilidad/baño y permite volver a Recomendadas.
- [ ] Corregir en el editor el resumen de una pieza con Model ausente: nombre de categoría/marca, no “Elige una pieza” si existe ID seleccionado; añadir `SelectedLegacyModelNullHasRealLabel` para ese caso directamente relacionado con claridad del selector.
- [ ] Repetir tests; verificar a 390×844, 844×390 y 1280×900, teclado y texto ampliado. Guardar capturas locales sin escribir datos de usuario.
- [ ] Commit: `feat: show occasion-aware outfit recommendations visually`.

## Task 9: Clasificación editable y selección manual en escritorio

**Files:** Modify `src/Wardrobe.App/MainWindow.xaml`, `MainWindow.Editing.cs`, `MainWindow.Features.cs`, `WardrobeDashboard.xaml`, `WardrobeDashboard.Builder.cs`, `WardrobeDashboard.xaml.cs`, `GarmentPicker.xaml`, `GarmentPicker.xaml.cs`; create `tests/Wardrobe.App.Smoke/StyleChecks.cs`; modify smoke `Program.cs`, `PickerChecks.cs`, `OutfitCreationChecks.cs`.

**Interfaces:** Control `StyleProfileBox` usa opciones/etiquetas compartidas; entra en PopulateEditor/ReadEditor/CaptureEditor/RefreshPreservingDraft. Picker conserva constructores actuales y añade parámetro opcional `IReadOnlyList<ClothingItem>? manualCandidates = null`. Dashboard ofrece ocasión y aviso usando compositor; HarmonyPicker no se convierte en editor de perfiles.

- [ ] Añadir smoke `--style-check` sobre sandbox: editar perfil, cancelar conserva anterior; guardar persiste perfil y operación; refrescar datos no pierde valor no guardado; crear chinos con calzado Training requiere Ver todas; mezcla manual se conserva con aviso. Aserciones: `Require(saved.StyleProfile == GarmentStyleProfile.SmartCasual, "Style selection persists")` y `Require(CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson).StyleProfile == GarmentStyleProfile.SmartCasual, "Style selection queues sync")`, tomando pending de la cola del store.
- [ ] Ejecutar `dotnet run --project tests/Wardrobe.App.Smoke -- "<copia-con-datos-de-prueba>" --style-check`; exigir fallo porque control/flujo no existe. Preparar esa copia desde fixtures temporales, no migrar DB real para construir el test; extender rama de smoke dedicada antes del código de aplicación.
- [ ] Implementar selector con estilo visual actual, aviso no bloqueante, ocasión del builder y catálogo manual completo. Actualizar habilitación de botones: selector disponible si hay elegibles aunque Recomendadas esté vacío; Shuffle requiere alternativas compatibles. Conservar búsqueda/favoritos/agrupación del picker.
- [ ] Repetir smoke y `dotnet build src/Wardrobe.App/Wardrobe.App.csproj`; ejecutar smoke existentes de picker/outfits sobre la misma copia. No compilar sobre ejecutable instalado abierto.
- [ ] Commit: `feat: manage and use style profiles in desktop wardrobe`.

## Task 10: Revisión inicial segura y repetible

**Files:** Create `src/Wardrobe.Persistence/WardrobeStore.StyleReview.cs`, `tools/Wardrobe.StyleReview/Wardrobe.StyleReview.csproj`, `Program.cs`, `StyleReviewManifest.cs`, `tests/Wardrobe.Domain.Tests/StyleReviewTests.cs`; documentation `docs/style-review.md`. Cambiar `.gitignore` solo si falta excluir artefactos privados.

**Interfaces:** `StyleReviewEntry(string ItemId, string ExpectedFingerprint, GarmentStyleProfile Profile, string Evidence)` en la herramienta; `StyleReviewFingerprint.For(ClothingItem item)` devuelve huella SHA-256 de CatalogSnapshotMapper.ToGarment(item, false, null, 0) serializado con orden estable de fotos y vive en `WardrobeStore.StyleReview.cs`. `WardrobeStore.TrySetStyleProfile(string id, string expectedFingerprint, GarmentStyleProfile profile)` → `StyleProfileApplyResult { Applied, AlreadyApplied, Stale, Missing }`. Compare-and-set dentro de transacción existente y AppendLocalMutation al aplicar. No sobrescribir otros campos.

- [ ] Escribir `StyleReviewRepeatDoesNotQueueTwice`, `StaleManifestCannotOverwriteCorrectedProfileOrMetadata`, `ProfileApplyRollsBackWithoutDetachedOutbox`, `DeletedGarmentIsNotReclassified`. Guardar una prenda, aplicar perfil y exigir una sola operación nueva; modificar talla/perfil después del manifiesto y exigir Stale con datos intactos. Missing también cubre borradas. AlreadyApplied solo si perfil objetivo ya coincide, sin mutación ni falsa confirmación de metadatos.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests --filter StyleReview`; esperar fallo de interfaz ausente.
- [ ] Implementar CAS transaccional, validación y CLI con `export --database <path> --output <manifest>`, `check --database <path> --manifest <path>` (lectura), `apply --database <path> --manifest <path> --backup-directory <path> --confirm`. Export deja Unknown y evidencia vacía; check/apply rechazan asignaciones conocidas sin evidencia, IDs duplicados o perfiles inválidos. apply crea/verifica snapshot previo con API SQLite del store y rechaza sin confirmación, DB ausente o app instalada aún abierta. No regenerar JSON con datos ajenos ni incluir tokens.
- [ ] Repetir tests y probar CLI sobre copia. Preparar revisión visual manual de fotos existentes y una instantánea SQLite consistente del catálogo real; migrar únicamente esa copia para exportar, sin usar Initialize sobre la DB instalada en esta etapa. Llenar evidencia por ID, dejando Unknown en dudas. No asignar por marca. Manifiesto privado y lista de casos dudosos fuera de commits; aplicar solo en tarea 11 tras publicación y cierre coordinado.
- [ ] Commit de herramienta/tests/docs únicamente: `feat: safely review initial wardrobe style classifications`. Aplicación real y sincronización quedan pendientes del gate de tarea 11.

## Task 11: Verificación integral, revisión y publicación por fases

**Files:** Modify `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`, `PublishedPwaHost.cs`, `tests/Wardrobe.Domain.Tests/DesktopSyncCoordinatorTests.cs`; documentation `docs/style-review.md`. Evidencias privadas locales en artifacts, no snapshots reales en Git. No modificar workflow/proveedores si no resulta necesario y autorizado.

- [ ] Escribir `StyleProfilesReachWebAndOfflineOutfitSurvivesReload`: fixture con perfiles, pull a IndexedDB, offline, elegir conjunto y guardar; recargar, comprobar IDs/avisos/perfiles, volver online y verificar última selección en API sin duplicados. `LegacyPendingDesktopEditCannotEraseReviewedProfile` prueba envío antiguo sin campo, pull y proyección local conservada. Ejecutar primero los tests nuevos y confirmar fallo relevante antes de completar cualquier integración pendiente.
- [ ] Ejecutar `dotnet test Wardrobe.sln --logger "console;verbosity=minimal"`, `node --test deploy/vercel/build.test.mjs`, `dotnet build src/Wardrobe.App/Wardrobe.App.csproj` y smoke de tarea 9. Esperar cero fallos; registrar recuentos nuevos, no reutilizar el recuento de la entrega anterior. La suite Web publica su host local con SQLite/blob de prueba, no contra producción. No liberar site data/IndexedDB para cambiar service worker.
- [ ] Repetir comprobación visual local móvil/escritorio y latencia de tarea 6. Registrar límites: simulación Chromium no equivale a verificar teclado/latencia en iPhone físico.
- [ ] Obtener revisión independiente de toda la rama contra spec, diff y evidencias; resolver hallazgos con tests y repetir verificaciones afectadas. Inspeccionar especialmente payload omitido/explicito, selección manual, equivalencia de candidatos y conservación de borradores.
- [ ] Presentar resultado y pedir autorización para publicar/actualizar. Hasta recibirla, no fusionar/push a main (el workflow main despliega Vercel automáticamente), tocar Render ni aplicar manifiesto real. Entregar instrucciones de prueba local si la publicación espera.
- [ ] Tras autorización, publicar primero los commits de contrato/persistencia/API 1–3 en la secuencia de release existente, dejando el comportamiento antiguo de recomendación en los clientes de esa fase. Verificar API Ready y una prueba compatible en entorno controlado; si falla, no avanzar. La web antigua puede desplegarse otra vez por main, pero no introducir todavía las nuevas recomendaciones.
- [ ] Publicar el resto de clientes tras API compatible, verificar build/deployment por commit y salud, actualizar el escritorio tras guardado/cierre coordinado. Las operaciones antiguas pendientes conservan su perfil gracias a fase anterior. No imprimir ni regenerar credenciales.
- [ ] Aplicar manifiesto real después del backup y check sin divergencias; sincronizar por DesktopSyncCoordinator ya emparejado. Si hay Stale o dudas, dejar esas prendas sin tocar y reportarlas. Verificar outbox y perfiles remotos, fotos de estudio sin cambios, outfits previos intactos y muestra de recomendaciones reales. No presentar “sincronizado” ante cola pendiente o rechazos.
- [ ] Registrar commit, despliegue, backup recuperable, IDs revisados/dudosos, resultados de pruebas y limitaciones; entregar enlace web e instrucciones mínimas. Conservación/archivo del worktree según utilidad de artefactos, sin borrar evidencias necesarias.

## Revisión del plan y método de ejecución

Este plan cubre clasificación, reglas, búsqueda, interfaz, compatibilidad antigua, uso offline y revisión inicial. No incorpora OCR, cámara, nuevos retoques, recomendaciones con IA ni editor web general de prendas.

Recomendación: **ejecución nativa**, implementando las tareas en esta sesión y realizando revisión independiente de la rama al terminar. Las interfaces están muy acopladas (perfil → sincronización → motor → sesión) y conviene mantener una única integración. Alternativa: ejecución con subagentes por tarea y revisión por tarea, con mayor separación y coste de coordinación.

Gate: el usuario ha aprobado este plan y la ejecución nativa el 2026-10-03. La publicación se aprueba después de las verificaciones.
