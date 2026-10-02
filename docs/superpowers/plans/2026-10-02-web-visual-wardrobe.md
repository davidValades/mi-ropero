# Visual Web Wardrobe Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Simplificar la web móvil de Mi Ropero con familias visuales, un editor compartido y una galería de outfits editables, conservando fotografías y cambios sin conexión.

**Architecture:** Una sesión local aislada encapsula cada borrador y reutiliza `OutfitComposer` y `StyledOutfitEngine`. El editor visual consume esa sesión desde el modal y la página de creación; la galería abre sesiones de edición o duplicación. El almacén IndexedDB usa comparación y escritura atómica para que guardar y aplicar respuestas de sincronización no se sobrescriban.

**Tech Stack:** C#/.NET 10, Blazor WebAssembly, IndexedDB y CacheStorage existentes, JavaScript sin dependencias nuevas, xUnit y Playwright del proyecto. API y contratos actuales, sin migraciones.

**Spec:** `docs/superpowers/specs/2026-10-02-web-visual-wardrobe-design.md` (aprobada por el usuario).

## Global Constraints

- Una sola navegación: **Armario · Mis outfits · Ajustes**.
- Familias: **Arriba, Pantalones, Calzado, Abrigos y Baño**; **Otros** evita ocultar accesorios o prendas sin clasificación.
- Opciones del editor: **Fácil · Tonal · Contraste**; selección manual: **Personalizado**; colores desconocidos: **Sin guía de color**.
- Fotografías verticales 4:5 centradas y sin recortar la prenda; fondo crema; ninguna modificación de imágenes ni del catálogo por este rediseño.
- Editar conserva el identificador; duplicar solo crea uno nuevo al guardar; no se añade eliminación de outfits.
- Bañador: arriba y calzado apropiado, sin pantalón ni abrigo. Una base abrigo permanece en el outfit.
- IndexedDB, operaciones Upsert, contratos y política de conflicto del servidor existentes; sin nuevos contratos ni esquema de base de datos.
- Se distingue **Guardado en este dispositivo** de **Sincronizado**. No borrar cola, credenciales, fotografías de estudio ni historial para resolver errores.
- No sobrescribir el ejecutable de escritorio abierto, no incluir documentos ajenos y no publicar sin confirmar la publicación.

## Review Focus

1. Dos pestañas o un pull que termina durante un guardado: ninguna operación ni selección posterior puede perderse (Tareas 1–2).
2. Reloj fijo/retrocedido y UUID aleatorios: varias ediciones del mismo outfit deben llegar al servidor en orden cronológico, no por clave de IndexedDB (Tareas 1–2).
3. Un conjunto antiguo pierde su base o contiene categorías duplicadas: no rellenar ni descartar prendas al abrirlo (Tareas 2 y 5).
4. Una carga de imagen anterior termina después de elegir una prenda sin foto: no mostrar la foto de la pieza previa ni anidar botones en la galería (Tareas 3 y 5).
5. Teclado móvil, orientación horizontal o cierre con cambios: las acciones deben seguir visibles y el foco no debe escapar del modal ni perder el borrador (Tareas 4 y 7).

## Preparación y mapa de responsabilidades

La base comprobada es `ed9ccbb` más la aprobación documentada en esta entrega. Antes de ejecutar: revisar `git status`, instrucciones `AGENTS.md` y artefactos adjuntos; usar `using-git-worktrees` para decidir aislamiento, sin copiar datos privados al worktree. No hacer push durante tareas intermedias, porque `main` dispara despliegues.

Nuevas unidades: `State/OutfitEditorSession.cs` (borrador), `State/OutfitChangedException.cs` (edición obsoleta), `State/CatalogBrowseState.cs` (familias/búsqueda), `Components/StudioPhoto.razor` (imagen no interactiva), `Components/CatalogBrowser.razor` (selección compartida), `Components/OutfitEditor.razor`, `Components/OutfitPiecePicker.razor`, `Components/DiscardChangesGuard.razor`, `Components/OutfitCard.razor`, `Components/OutfitDetailsModal.razor`, `Components/AppNavigation.razor`, y `Pages/Outfits.razor`/`Pages/Ajustes.razor`. Todas estas rutas son relativas a `src/Wardrobe.Web/`.

Se modifican las páginas actuales y `PwaWardrobeState`, sin rehacer autenticación. La concurrencia se resuelve en el almacén y su puente JS; la política de color sigue en dominio. Los tests nuevos viven en `tests/Wardrobe.Web.Tests/`; las pruebas publicadas siguen usando `PublishedPwaHost` y datos ficticios, nunca el armario real.

## Tarea 1: Almacén atómico, orden de operaciones y proyección pendiente

**Files:** Modify `src/Wardrobe.Web/Offline/{ILocalWardrobeStore,IndexedDbWardrobeStore,LocalWardrobeState}.cs`, `src/Wardrobe.Web/wwwroot/js/wardrobe-indexeddb.js`, `src/Wardrobe.Web/Sync/WebSyncClient.cs`, `tests/Wardrobe.Web.Tests/{LocalWardrobeStateTests,WebSyncClientTests,PublishedPwaOfflineTests}.cs`, `tests/Wardrobe.Web.Tests/Fakes/FakeLocalWardrobeStore.cs`.

**Interfaces:** Añadir `Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken cancellationToken)` a `ILocalWardrobeStore` y sus dos implementaciones. JS exporta `trySaveSnapshot(expectedEnvelopeJson, nextEnvelopeJson) -> Promise<boolean>`. Conservar las firmas públicas existentes. `LocalWardrobeState.Normalize()` produce una cola ordenada por `ClientChangedAtUtc`, seguida de `OperationId.ToString("N")` con comparación ordinal; `ApplyRemote(...)` conserva pendientes de outfits sobre la última versión recibida. Añadir `SyncStatus.PendingChanges` para un intento online correcto al que se añadieron cambios mientras estaba en curso, sin llamarlo Offline ni Failed.

- [ ] **1. Escribir tests rojos.** Añadir `CompareAndSwapRejectsStaleSnapshotWithoutWriting`, `PendingOutfitSurvivesOlderPullAndRetainsServerVersion`, `ReceiptDoesNotRemoveLaterSave`, `OnlineSyncWithConcurrentSaveReturnsPendingChanges` y `IndexedDbOrdersEditsByTimestampInsteadOfUuid`. Arrange: UUID anterior `ffffffff-ffff-ffff-ffff-ffffffffffff`, UUID posterior `00000000-0000-0000-0000-000000000001`; el posterior tiene fecha +1 ms. Las aserciones centrales serán:

```csharp
Assert.False(await store.TrySaveSnapshotAsync(stale, replacement, CancellationToken.None));
Assert.Equal("Última edición local", merged.Outfits["O001"].Name);
Assert.Equal(7, merged.Outfits["O001"].Version);
Assert.Equal([later.OperationId], merged.Outbox.Select(o => o.OperationId));
Assert.Equal([earlier.OperationId, later.OperationId], reloaded.Outbox.Select(o => o.OperationId));
Assert.Equal(SyncStatus.PendingChanges, statusAfterConcurrentSave);
```

- [ ] **2. Comprobar el fallo.** `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --filter "FullyQualifiedName~LocalWardrobeStateTests|FullyQualifiedName~WebSyncClientTests|FullyQualifiedName~IndexedDbOrdersEdits" --verbosity minimal`. Antes de implementar faltará CAS o fallará la proyección/orden; registrar el fallo observado.
- [ ] **3. Implementar las interfaces.** CAS compara estado y conjunto de operaciones dentro de una única transacción readwrite `state/outbox`, antes de escribir cualquiera. Comparación estructural canónica: claves de objetos ordenadas, outbox ordenado por ID para comparar conjuntos, arrays de prendas sin reordenar, snapshot ausente equivalente al estado vacío normalizado. Solicitar ambas lecturas al crear la transacción; no esperar llamadas .NET dentro de ella. No incrementar versión de IndexedDB ni crear stores nuevos. `ApplyRemoteAsync` relee y recalcula mediante CAS, máximo cinco intentos con cancelación; si hay contención, deja el estado intacto y devuelve error recuperable. Aplicar solo acknowledgements Applied/AlreadyApplied; volver a proyectar cada Upsert pendiente de outfit en orden, conservando su contenido pero la versión de servidor conocida. Rechazados siguen en la cola. `WebSyncClient` no anuncia Synchronized si quedan pendientes tras terminar el intento; contención se informa como Failed, no como falta de red.
- [ ] **4. Verificar verde.** Repetir el comando y comprobar también una carrera real en dos páginas del mismo contexto Playwright: un CAS obsoleto devuelve false y no borra la operación de la otra. La prueba publicada de orden captura el push enviado por la web después de recargar, no interpreta el orden bruto de `getAll()` como cola cronológica. Los tests de autenticación, favoritos, prendas y cursor existentes deben seguir pasando.
- [ ] **5. Commit.** Solo archivos de esta tarea; `git diff --cached --check`; mensaje `fix: preserve concurrent web outfit changes and queue order`.

## Tarea 2: Sesión aislada y guardar Crear/Editar/Duplicar

**Files:** Create `src/Wardrobe.Web/State/{OutfitEditorSession,OutfitChangedException}.cs`, `tests/Wardrobe.Web.Tests/{OutfitEditorSessionTests,OutfitEditingTests}.cs`; Modify `src/Wardrobe.Web/State/PwaWardrobeState.cs`, `tests/Wardrobe.Web.Tests/{OutfitFlowTests,WebFixtures}.cs`, `tests/Wardrobe.Api.Tests/SyncApplicationServiceTests.cs`.

**Interfaces:** Consumir CAS de Tarea 1 y los motores existentes. En `OutfitEditorSession.cs` definir `enum OutfitEditMode { Create, Edit, Duplicate }` y clase con fábricas `Create(LocalWardrobeState catalog, string baseId)`/`Open(LocalWardrobeState catalog, string outfitId, OutfitEditMode mode)`, ambas retornan `OutfitEditorSession`. Propiedades: `Mode`, `Name` (settable), `Composer` (`OutfitComposer?`), `Source` (`OutfitSnapshot?` inicial), `Issues` (`IReadOnlyList<string>`), `CanEdit`/`IsDirty`/`RequiresBaseRepair` (`bool`), `RequiredRepairGroup` (`CategoryGroup?`), `ActiveStyle` (`PaletteIntent?`), `Proposals` (`IReadOnlyList<StyledOutfit>`). Métodos `void Choose(CategoryGroup group, string? garmentId)`, `bool ApplyStyle(PaletteIntent intent)`, `int ChangeUnlocked()`, `void RepairBase(string garmentId)`, `void Refresh(LocalWardrobeState catalog)`, `void Reload(LocalWardrobeState catalog)`, `void MarkSaved(OutfitSnapshot saved)` y `OutfitEditorSession CopyDraft()`. Añadir `Task<OutfitSnapshot> SaveOutfitAsync(OutfitEditorSession session, CancellationToken cancellationToken)` a `PwaWardrobeState`. `OutfitChangedException : InvalidOperationException` distingue una edición obsoleta.

- [ ] **1. Escribir tests rojos.** `EditLoadsExactPiecesWithoutAutofill`, `DuplicateDoesNotPersistUntilSave`, `UnknownOrDuplicateSlotsBlockEditingWithoutDroppingIds`, `MissingBaseRequiresExplicitRepair`, `SwimwearRepairDoesNotTurnIntoTrouserOutfit`, `EditKeepsIdAndQueuesKnownBaseVersion`, `FixedOrBackwardClockProducesIncreasingEditTimes`, `StaleLocalEditRequiresReloadOrCopy`, `SavingTwiceAfterCreationUpdatesSameOutfit`, `CopyDraftRetainsUnsavedSelectionWithoutMutatingOtherSessions`. Asserts:

```csharp
Assert.Equal(original.ItemIds.Order(), session.Composer!.Build().Items.Select(i => i.Id).Order());
Assert.False(session.IsDirty); // Edit recién abierto, incluso si requiere reparación.
Assert.Equal(original.Id, saved.Id);
Assert.Equal(original.Version, operation.BaseVersion);
Assert.True(second.ClientChangedAtUtc > first.ClientChangedAtUtc);
await Assert.ThrowsAsync<OutfitChangedException>(() => state.SaveOutfitAsync(staleSession, CancellationToken.None));
Assert.NotEqual(original.Id, savedCopy.Id);
Assert.Single(local.Outfits.Values.Where(o => o.Id == saved.Id));
```

- [ ] **2. Comprobar el fallo.** `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --filter "FullyQualifiedName~OutfitEditorSessionTests|FullyQualifiedName~OutfitEditingTests" --verbosity minimal`; esperar fallos de interfaz ausente antes de escribir producción.
- [ ] **3. Implementar las interfaces.** Sesión conserva copia inmutable de referencia inicial y no usa el compositor global. Crear aplica Fácil si existe, aunque sea parcial; sin guía de color mantiene selección manual marcada Personalizado. Edit/Duplicate limpian el autorrelleno del constructor antes de reponer exactamente las referencias admitidas. Abrir cualquier sesión fija la selección inicial como baseline limpio; IsDirty cambia cuando el usuario modifica nombre/piezas/repara la base, no por abrirla ni expandir ayuda. Base: Swimwear, Tops, Bottoms, Footwear, Outerwear; desempate por ID ordinal. Una base perdida no se reemplaza con otra automáticamente: `Composer` queda pendiente de reparación; preservar referencias originales y contexto de baño detectado del catálogo, incluyendo prendas eliminadas. `RepairBase` en baño solo admite otro bañador (RequiredRepairGroup=Swimwear) y repone únicamente piezas originales compatibles; no añade relleno. IDs ausentes requieren completar huecos; duplicidad de grupo o categoría incompatible bloquea edición, no descarta piezas. `Refresh` no reinicia nombre ni selección del usuario. Elegir/shuffle limpia `ActiveStyle`; aplicar estilo reemplaza solo piezas no fijadas y permite propuesta parcial sin fingir completitud. `CopyDraft()` clona la selección actual, base e incidencias sin compartir el compositor, pasa a Duplicate y añade « — copia» al nombre; no vuelve a cargar el outfit remoto ni pierde cambios aún no guardados.
- [ ] **4. Implementar y verificar guardado.** Validar con estado releído y CAS, máximo cinco intentos; conservar validaciones actuales de base/disponibilidad y nombre. Edit comprueba original vs estado vigente (nombre, conjunto de IDs, IsDeleted y versión); si cambió, lanzar `OutfitChangedException` sin escribir. Timestamp = máximo de reloj actual y última operación pendiente del mismo outfit +1 ms. No compactar operaciones previas. CAS exitoso llama `MarkSaved`, pasa la sesión a Edit, conserva la base y limpia IsDirty. Mantener overloads actuales delegando en el mismo escritor para no romper callers/tests. Repetir tests web y añadir `SequentialOutfitEditsWithKnownVersionReachLatestSelection` en API con dos fechas crecientes/baseVersion igual: ambos Applied, un ID y último contenido al pull; `dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj --filter FullyQualifiedName~SequentialOutfitEdits --verbosity minimal`.
- [ ] **5. Commit.** Solo archivos de esta tarea; `git diff --cached --check`; mensaje `feat: support isolated create edit and duplicate outfit sessions`.

## Tarea 3: Familias, búsqueda reutilizable y fotos seguras

**Files:** Create `src/Wardrobe.Web/State/CatalogBrowseState.cs`, `src/Wardrobe.Web/Components/{CatalogBrowser,StudioPhoto}.razor`, `tests/Wardrobe.Web.Tests/CatalogBrowseStateTests.cs`; Modify `src/Wardrobe.Web/{Pages/Armario,Components/GarmentCard}.razor`, `src/Wardrobe.Web/wwwroot/css/app.css`, `tests/Wardrobe.Web.Tests/{PublishedPwaOfflineTests,PublishedPwaHost}.cs`, `tests/Wardrobe.Web.Tests/fixtures/wardrobe.json`.

**Interfaces:** `enum WardrobeFamily { Tops, Bottoms, Footwear, Outerwear, Swimwear, Other }`; `record CatalogFamilyTile(WardrobeFamily Family, string Label, int Count, GarmentSnapshot? Representative)`; `CatalogBrowseState` con `Query`, `Category` (strings nullable), `Family` (`WardrobeFamily?`), `ShowsFamilies`/`AvailableOnly` (bool); métodos `SelectFamily(WardrobeFamily family)`, `ShowAll()`, `BackToFamilies()`, `IReadOnlyList<CatalogFamilyTile> Families(IEnumerable<GarmentSnapshot> garments)`, `IReadOnlyList<GarmentSnapshot> Filter(IEnumerable<GarmentSnapshot> garments)`, `IReadOnlyList<string> Categories(IEnumerable<GarmentSnapshot> garments)`. `CatalogBrowser`: parámetros `IReadOnlyList<GarmentSnapshot> Garments`, `bool AvailableOnly`, `string IdPrefix`, `EventCallback<GarmentSnapshot> OnSelect`. `StudioPhoto`: `PhotoSnapshot? Photo`, `string Alt`, `bool Decorative`.

- [ ] **1. Escribir tests rojos.** `FamiliesIncludeUnknownAndUnavailableButExcludeDeleted`, `SearchFromFamiliesIsGlobalAndClearingRestoresFamilies`, `FamilySearchStaysScoped`, `BasePickerOnlyShowsAvailableSupportedGarments` y E2E `StudioPhotoCannotReuseOldImageAfterMissingOrDelayedLoad`. Fijar orden/nombres y assertions:

```csharp
Assert.Equal(["Arriba", "Pantalones", "Calzado", "Abrigos", "Baño", "Otros"], tiles.Select(t => t.Label));
Assert.Equal(nonDeletedCount, tiles.Sum(t => t.Count));
Assert.True(browse.ShowsFamilies); // después de limpiar búsqueda iniciada desde familias
Assert.Empty(await page.Locator("#selected-without-photo img").AllAsync());
```

- [ ] **2. Comprobar el fallo.** `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --filter "FullyQualifiedName~CatalogBrowseStateTests|FullyQualifiedName~StudioPhotoCannotReuse" --verbosity minimal`; confirmar la ausencia de agrupación o la imagen obsoleta.
- [ ] **3. Implementar selección y medios.** Taxonomía existente; Other une Unknown/Accessories, orden de familias fijado arriba, vacías ocultas. `AvailableOnly` restringe bases a grupos admitidos por compositor. Buscar reutiliza `CatalogFilter`, con familia/subcategoría aplicadas cuando corresponda; volver a familias limpia filtro específico y búsqueda. Representante estable: primer Front con SHA por ID, o primer miembro sin foto. `StudioPhoto` consume exclusivamente StudioOnly, limpia URL al cambiar de foto y valida clave/generación antes de aceptar un resultado asíncrono tardío; marcador no interactivo sin depender de un primer carácter válido. `GarmentCard` utiliza esta unidad, mantiene OnActivate/IDs y muestra disponibilidad. El selector no modifica catálogo ni metadatos.
- [ ] **4. Verificar verde.** Repetir comando; extender E2E Armario: entra en Pantalones, vuelve, busca Camisa globalmente, limpia búsqueda y vuelve a familias, comprueba Otros y cero resultados. A 390 px, fotos 4:5 contain y ninguna barra global de todas las categorías. Conservar tests del proveedor de caché.
- [ ] **5. Commit.** Solo archivos de esta tarea; `git diff --cached --check`; mensaje `feat: browse wardrobe through visual families`.

## Tarea 4: Editor visual único, modal y salida sin pérdidas

**Files:** Create `src/Wardrobe.Web/Components/{OutfitEditor,OutfitPiecePicker,DiscardChangesGuard}.razor`; Modify `src/Wardrobe.Web/Components/{GarmentOutfitPanel,GarmentDetailsModal}.razor`, `src/Wardrobe.Web/Pages/CrearOutfit.razor`, `src/Wardrobe.Web/wwwroot/{css/app.css,js/ui.js}`, `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`.

**Interfaces:** `OutfitEditor`: parámetros `OutfitEditorSession Session`, `string IdPrefix`, `EventCallback<OutfitSnapshot> OnSaved`, `EventCallback OnCancel`; método público `Task<bool> RequestLeaveAsync()`. `GarmentOutfitPanel` expone el mismo método reenviándolo al editor. `OutfitPiecePicker`: `OutfitEditorSession Session`, `CategoryGroup Slot`, `string IdPrefix`, `EventCallback<string> OnSelect`, `EventCallback OnCancel`. `DiscardChangesGuard`: `bool HasChanges` y método `Task<bool> ConfirmLeaveAsync()`; true solo si no hay cambios o el usuario descarta. JS mantiene `focusById` y añade `activateDialog(dialogId, returnFocusId)` / `deactivateDialog(dialogId)` para foco e inert/scroll restaurables.

- [ ] **1. Escribir tests rojos.** Adaptar el recorrido de `GarmentModalCreatesContextualOutfitsOfflineWithoutReplacingThePageDraft` a la única propuesta y a confirmación de salida; comprobar independencia de borradores con dos sesiones en Tarea 2, sin exigir recuperar un borrador descartado al navegar. Mantener las verificaciones de prendas reales, abrigo opcional, baño, fotos sin guía, offline y pull. Añadir `SharedEditorPreservesBaseAndMarksManualSelection`, `SwimwearAndJacketBasesRespectActiveSlots`, `LeaveGuardKeepsDraftAndTrapsFocus`. Dentro del diálogo, assertions:

```csharp
Assert.Equal(1, await dialog.Locator("[data-outfit-preview]").CountAsync());
Assert.Equal(0, await dialog.Locator("[data-slot='Bottoms']").CountAsync()); // bañador
await Assertions.Expect(dialog.GetByText("Personalizado", new() { Exact = true })).ToBeVisibleAsync();
Assert.Equal("W005", await dialog.Locator("[data-slot='Tops']").GetAttributeAsync("data-garment-id"));
```

- [ ] **2. Comprobar el fallo.** `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --filter "FullyQualifiedName~GarmentModalCreates|FullyQualifiedName~SharedEditor|FullyQualifiedName~SwimwearAndJacket|FullyQualifiedName~LeaveGuard" --verbosity minimal`. La UI antigua debe fallar la única propuesta/selector compartido.
- [ ] **3. Implementar componentes.** Editor muestra una cuadrícula `[data-outfit-preview]`, piezas `[data-slot]`/`data-garment-id`, base fija y abrigo opcional. Si RequiresBaseRepair, mostrar CatalogBrowser con las bases admitidas por RequiredRepairGroup y llamar RepairBase solo al elegir explícitamente. Tabs Fácil/Tonal/Contraste invocan sesión; explicación solo en Cómo combinar. Picker fotográfico usa RecommendedCandidates en orden existente: Balanced→Fácil, Monochromatic/Analogous→Tonal, Accent/Flexible→Contraste, Unrated→Sin guía de color; Todas muestra grupos expandibles sin duplicar candidatos. Guardado con bloqueo de doble clic y manejo diferenciado de error obsoleto: Recargar conjunto invoca Reload tras confirmar descarte; Guardar como copia usa CopyDraft sin perder la selección actual. Nombre se conserva tras guardar; el estado local no se presenta como sincronización completada.
- [ ] **4. Integrar y verificar.** `GarmentOutfitPanel` se reduce a anfitrión del editor, sin motor/guardado propios; `CrearOutfit` usa CatalogBrowser para bases y el mismo editor. Cambiar pieza abre selector inline, no otro modal. Cada anfitrión tiene sesión independiente y alternar datos/editor del modal no la reinicia. GarmentDetailsModal ofrece Crear outfit y datos desplegables; no se apilan dos editores/modales abiertos. Guard conecta cerrar/backdrop/Escape/cambiar base y navegación interna (`NavigationLock`), con Seguir editando/Descartar cambios en la misma superficie, no otro modal. Salida externa usa confirmación del navegador. JS atrapa Tab/Shift+Tab entre controles visibles, restaura inert/scroll previos al cerrar y devuelve foco al disparador o al main si desapareció; desmontar limpia listeners. Repetir tests, sin imágenes de propuestas duplicadas ni selectores textuales heredados.
- [ ] **5. Commit.** Solo archivos de esta tarea; `git diff --cached --check`; mensaje `feat: unify visual outfit editor and protect unsaved changes`.

## Tarea 5: Galería y vista de conjuntos guardados

**Files:** Create `src/Wardrobe.Web/Pages/Outfits.razor`, `src/Wardrobe.Web/Components/{OutfitCard,OutfitDetailsModal}.razor`; Modify `src/Wardrobe.Web/State/PwaWardrobeState.cs`, `src/Wardrobe.Web/wwwroot/css/app.css`, `tests/Wardrobe.Web.Tests/{PublishedPwaOfflineTests,PublishedPwaHost}.cs`.

**Interfaces:** Ruta `/outfits`. `PwaWardrobeState.FindOutfitSnapshot(string outfitId) -> OutfitSnapshot?` y `FilterOutfits(string? query) -> IReadOnlyList<OutfitSnapshot>` (no eliminados, búsqueda nombre, orden nombre cultura actual + ID ordinal). `OutfitCard`: `OutfitSnapshot Outfit`, `IReadOnlyDictionary<string, GarmentSnapshot> Garments`, `EventCallback<OutfitSnapshot> OnOpen`. `OutfitDetailsModal`: `OutfitSnapshot? Outfit`, `bool IsOpen`, `string? ReturnFocusId`, `EventCallback OnClose`, `EventCallback<OutfitSnapshot> OnSaved`.

- [ ] **1. Escribir tests rojos.** `OutfitGalleryEditsSameIdAndDuplicatesOnlyOnSave`, `LegacyOutfitShowsMissingReferencesWithoutChangingSavedData`, `GalleryDoesNotNestInteractivePhotoButtons`. Guardar original, abrir Editar/cancelar, editar offline/recargar, Duplicar/cancelar, Duplicar/guardar. Assertions:

```csharp
Assert.Equal(original.Id, edited.Id);
Assert.Equal(2, snapshots.Count); // original editado y una copia guardada
Assert.Equal(original.ItemIds, cancelled.ItemIds);
Assert.Equal(0, await page.Locator(".outfit-card button button").CountAsync());
Assert.Equal(0, await page.Locator("button button").CountAsync());
```

- [ ] **2. Comprobar el fallo.** `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --filter "FullyQualifiedName~OutfitGallery|FullyQualifiedName~LegacyOutfit|FullyQualifiedName~GalleryDoesNotNest" --verbosity minimal`; esperar ruta/galería ausente.
- [ ] **3. Implementar vista.** Cargar autenticación y copia local como páginas existentes. Galería y estado vacío con Crear outfit (`/crear-outfit`), búsqueda y orden estable. Tarjetas componen `StudioPhoto` no interactivos dentro de un único control de apertura; etiquetas de referencias perdidas en lugar de otra prenda. Vista de conjunto conserva todos los IDs; Editar/Duplicar abren sesión de Tarea 2 y editor de Tarea 4 en el mismo modal. No grabar al abrir ni al cancelar. Si CanEdit=false, mostrar motivo y Crear otro conjunto, sin descartar categorías heredadas.
- [ ] **4. Verificar verde.** Repetir comando; confirmar que un outfit pendiente rechazado sigue visible con selección local y se puede abrir/guardar como copia sin retirar la operación original. Probar conjunto vacío, una referencia inexistente, una prenda en lavandería y dos partes de arriba: mostrar problemas, no autorrellenar ni habilitar Guardar inválido. Tras guardar, refrescar galería/cola y conservar foco/cierre.
- [ ] **5. Commit.** Solo archivos de esta tarea; `git diff --cached --check`; mensaje `feat: add saved outfit gallery editing and duplication`.

## Tarea 6: Navegación única y Ajustes

**Files:** Create `src/Wardrobe.Web/Components/AppNavigation.razor`, `src/Wardrobe.Web/Pages/Ajustes.razor`; Modify `src/Wardrobe.Web/Layout/MainLayout.razor`, `src/Wardrobe.Web/Pages/{Armario,CrearOutfit,Seguridad}.razor`, `src/Wardrobe.Web/Components/{LibraryDownloadPanel,SyncStatusPill}.razor`, `src/Wardrobe.Web/wwwroot/css/app.css`, `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`.

**Interfaces:** `AppNavigation` posee solo los enlaces `/armario`, `/outfits`, `/ajustes` y ruta activa: `/crear-outfit` activa Mis outfits; `/seguridad` activa Ajustes. Ruta `/ajustes` reúne sincronización, LibraryDownloadPanel y enlace a `/seguridad`. Reutilizar `SynchronizeAsync`, WebAuthenticationState y componentes existentes; no servicios/contratos nuevos.

- [ ] **1. Escribir tests rojos.** `OneNavigationExposesGalleryAndSettings`, `SettingsKeepsSecurityAndOfflineDownloadsAccessible`, `FailedSyncWithPendingChangesDoesNotLookSuccessful`. Assertions a 390 px y 1280 px:

```csharp
Assert.Equal(1, await page.GetByRole(AriaRole.Navigation, new() { Name = "Navegación principal" }).CountAsync());
Assert.Equal(["Armario", "Mis outfits", "Ajustes"], await nav.GetByRole(AriaRole.Link).AllTextContentsAsync());
await Assertions.Expect(page.GetByText("Revisa la sincronización", new() { Exact = false })).ToBeVisibleAsync();
```

- [ ] **2. Comprobar el fallo.** `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --filter "FullyQualifiedName~OneNavigation|FullyQualifiedName~SettingsKeeps|FullyQualifiedName~FailedSyncWithPending" --verbosity minimal`; esperar destinos anteriores o duplicación.
- [ ] **3. Implementar navegación y ajustes.** Eliminar las section-navigation de páginas, mantener una sola instancia del componente con media queries. Mobile: barra inferior con texto, aria-current y safe-area; escritorio: misma instancia en encabezado. Ajustes muestra copia/sync, acción Sincronizar y controles de descarga/seguridad; no ejecutar descargas ni limpieza al entrar. Conservar ruta `/seguridad` y flujo de emparejamiento sin modificar identidad. LibraryDownloadPanel sale de Armario y su copy promete solo estudio/etiquetas/traseras disponibles. No añadir redirecciones ni cambios a la portada pública fuera del alcance aprobado.
- [ ] **4. Verificar verde.** Repetir comando. SyncStatusPill prioriza AuthenticationRequired/Failed y añade el recuento pendiente, evitando ocultar errores detrás de «cambios pendientes»; OfflineWithPendingChanges no se presenta como Al día y PendingChanges se etiqueta «Cambios pendientes» sin afirmar falta de red. Comprobar Revocar y Liberar espacio siguen pidiendo confirmación y no afectan estudio. Recorrer las rutas antiguas y nueva galería, entrada sin sesión y copia autorizada offline.
- [ ] **5. Commit.** Solo archivos de esta tarea; `git diff --cached --check`; mensaje `feat: simplify web navigation and consolidate settings`.

## Tarea 7: Verificación completa, revisión y entrega

**Files:** Modify `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`, `tests/Wardrobe.Domain.Tests/{OutfitComposerTests,StyledOutfitTests}.cs`; screenshots de pruebas bajo `artifacts/` (ignorados). No nuevos secretos ni archivos privados.

**Interfaces:** Consumir el flujo terminado de Tareas 1–6. No ampliar APIs. Si una regresión requiere cambiar código, volver al test rojo y corregir la unidad responsable antes de cerrar.

- [ ] **1. Añadir regresiones finales antes de ajustar estilos.** `MobileActionsRemainVisibleWithKeyboardAndLandscape`, `PublishedOfflineEditSurvivesReloadAndSynchronizesLatestOnly`, `DesktopDefaultsStillExcludeSwimwearProposals`. Assert foto correcta/marcador, foco retenido, una fila por outfit original y copia, ID original estable y última selección en pull. En cada viewport:

```csharp
Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
Assert.True(saveBounds.Y + saveBounds.Height <= viewportHeight);
Assert.Equal(original.Id, finalOriginal.Id);
Assert.Equal(lastSavedIds.Order(), finalOriginal.ItemIds.Order());
```

- [ ] **2. Verificar las regresiones nuevas.** Ejecutar los filtros con `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --filter "FullyQualifiedName~MobileActions|FullyQualifiedName~PublishedOfflineEdit" --verbosity minimal`; si falta el comportamiento, observar rojo antes de corregirlo. Las guardas de compatibilidad que ya pasan se registran como tales, sin romper código para forzar un fallo. Simular 390×844, 844×390 y altura reducida por teclado; comprobar móvil real antes de publicar si no se puede reproducir apertura de teclado con el harness. No afirmar prueba de teclado físico a partir de viewport únicamente.
- [ ] **3. Completar la revisión visual/accesible.** Ajustes mínimos de estilos para evitar solapes, marcador de foto, focus-visible, controles táctiles y texto ampliado al 200 %. Capturar familias, modal/editor, selector, galería y Ajustes. Revisar las capturas, Tab/Shift+Tab, Escape/Seguir editando y restauración de foco. No borrar IndexedDB o caché real para probarlo; utilizar contextos de fixture separados.
- [ ] **4. Ejecutar verificación y revisión independiente.** `dotnet test Wardrobe.sln --no-restore --verbosity minimal`; `node --test deploy/vercel/build.test.mjs`; `dotnet publish src/Wardrobe.Web/Wardrobe.Web.csproj --no-restore -c Release -o artifacts/web-visual-publish`; `dotnet build src/Wardrobe.App/Wardrobe.App.csproj --no-restore --output artifacts/web-visual-desktop-check`. Confirmar los resultados frescos, no cifras de sesiones anteriores. Usar requesting-code-review para revisar diff completo frente a spec/plan, corregir hallazgos y repetir tests afectados. `git diff --check`, revisar cambios y asegurar que fotos, credenciales y contratos quedaron intactos.
- [ ] **5. Cerrar y entregar.** Commit solo correcciones/tests propios: `test: verify visual wardrobe offline and responsive flows`. Informar qué está implementado y verificado, limitaciones reales y ubicación de pruebas. Solicitar confirmación para publicar en `mi-ropero.vercel.app`; hasta obtenerla, no push a main ni despliegue. Tras autorización seguir la guía de despliegue y verificar workflow, assets publicados e integridad, sin borrar la copia privada del usuario.

## Cobertura y orden de ejecución

Spec §§1–2/9 → límites globales y interfaces; §3 → Tareas 3/6; §§4–5 → Tareas 2/4; §6 → Tareas 2/5; §7 → Tareas 1/2/5; §8 → Tareas 3/4/6; §§10–11 → Tarea 7 y gate de publicación. Las siete tareas se ejecutan en orden; cada una tiene un entregable verificable y un commit propio, sin dejar flags temporales ni dos editores activos.

Método recomendado: **ejecución nativa en esta sesión**, seguida de revisión independiente del conjunto. Las tareas dependen de las interfaces de persistencia y sesión anteriores; mantener un implementador reduce traspasos y permite verificar juntas las carreras y la UI. El usuario debe revisar este plan y confirmar el método antes de ejecutar.
