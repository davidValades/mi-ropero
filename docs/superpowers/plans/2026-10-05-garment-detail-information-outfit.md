# Garment Detail Information and Outfit Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Convertir la ficha web de una prenda en un modal visual Información | Conjunto, con datos editables, colores precisos y coste por uso, conservando sincronización y fotos de estudio.

**Architecture:** Reutilizar el compositor actual y separar lectura, edición y coordinación del modal. Mantener GarmentSnapshot y WearSnapshot como contratos remotos, añadiendo únicamente metadatos locales retrocompatibles para usos y cambios rechazados. Persistir operaciones y estado con el compare-and-swap existente y probar el recorrido navegador/API/escritorio con inventarios de prueba.

**Tech Stack:** .NET 10, C#, Blazor WebAssembly, IndexedDB y JavaScript existentes, ASP.NET Core, EF Core, SQLite de prueba, xUnit y Microsoft.Playwright 1.62.0. Sin nuevas dependencias de producto.

**Spec:** `docs/superpowers/specs/2026-10-05-garment-detail-information-outfit-design.md` — aprobada por David el 2026-10-05. Ejecutores deben leerla completa junto con este plan.

## Global Constraints

- «Esta especificación desarrolla solo la primera entrega». No implementar todavía Hoy, alta móvil, navegación global, estadísticas generales ni preferencias.
- «No se cambian credenciales, buckets, fotos originales o inventario real durante el desarrollo».
- «No se añaden propiedades al contrato ni columnas a las bases de datos para estos tonos». Conservar los valores de ColorFamily y los campos cromáticos heredados cuando no se editan.
- «Un registro con solo secundarios usa explícitamente `PrimaryColor = Unknown`, no `null`».
- «La identidad sincronizada del uso es `ItemId|yyyy-MM-dd`» y «un día cuenta una vez».
- «La comprobación de fecha no futura usa la zona del armario, Europe/Madrid para David»; el botón toma la fecha local del navegador, no UTC.
- «Cambiar» conserva ancla, posiciones no marcadas, opcionales vacías y Fácil/Tonal/Contraste.
- «Controles táctiles de al menos 44 px» y comprobación a «360, 390 y 768 px».
- «Fusionar o publicar requerirá una decisión posterior basada en verificación».
- Trabajar en `C:/Users/David/Documents/Codex/2026-09-28/continua/work/web-visual-wardrobe`, rama actual `design/layered-outfits-showcase`. No editar los cambios nativos preexistentes ni incluirlos en commits de este bloque.
- El índice Git común está fuera de las rutas escribibles de esta sesión: `git add` ya falló por permisos. No eludirlos ni repetirlo en cada tarea. Registrar el mensaje de commit previsto y los archivos propios en el ledger; efectuar commits solo si el entorno pasa a permitirlos.

## Review Focus

1. Texto heredado como «verde botella con dibujo» o estación personalizada: debe sobrevivir intacto al cambiar solo talla (tareas 1 y 2).
2. Dos pestañas cambian una prenda manteniendo Version=0: la segunda edición no debe sobrescribir la primera por confiar solo en Version (tarea 4).
3. Medianoche en Madrid cuando el servidor aún está en el día UTC anterior: registrar hoy debe funcionar; mañana debe rechazarse (tareas 4 y 5).
4. El servidor acepta un cambio pero se pierde la respuesta, o rechaza otro definitivamente: recuperación idempotente, sin duplicados, sin pérdida del intento y sin reenvío infinito (tarea 3).
5. Cambiar pestaña, ampliar texto o abrir el teclado móvil: conservar el outfit y hacer accesibles las acciones, sin solapamientos ni pérdida de foco (tareas 6 a 8).

## Estructura y dependencias

| Unidad | Responsabilidad y archivos |
| --- | --- |
| Colores | `src/Wardrobe.Domain/GarmentColorCatalog.cs`, `src/Wardrobe.Web/State/GarmentColorSelection.cs`: catálogo visual y adaptación sin pérdida de texto. |
| Sesión de ficha | `src/Wardrobe.Web/State/GarmentEditValues.cs`, `GarmentEditorSession.cs`, `GarmentChangedException.cs`: borrador, validación y comparación del original. |
| Copia privada | `src/Wardrobe.Web/Offline/LocalWardrobeState.cs`, `LocalChangeReview.cs`, `IndexedDbWardrobeStore.cs`, `wwwroot/js/wardrobe-indexeddb.js`: cola, bases locales, versiones Wear y revisión de rechazos. |
| Escrituras | `src/Wardrobe.Web/State/PwaWardrobeState.Garments.cs`, `.Wear.cs`, `.Reviews.cs`: guardados atómicos, registro diario y resolución explícita. |
| Fecha y uso | `src/Wardrobe.Web/State/IClientDateProvider.cs`, `BrowserClientDateProvider.cs`, `GarmentUsage.cs`, `src/Wardrobe.Domain/WearStatistics.cs`: fecha del navegador y estadísticas puras. |
| Validación API | `src/Wardrobe.Api/Application/GarmentSyncValidation.cs`, `WardrobeCalendarSettings.cs`, `SyncApplicationService.cs`, `Program.cs`: validar metadatos, identidad Wear, propietario y fecha. |
| Presentación | `src/Wardrobe.Web/Components/GarmentInformation.razor`, `GarmentColorPicker.razor`, `GarmentMetadataEditor.razor`, `GarmentChangeReview.razor`: lectura, paleta, formulario y comparación. |
| Coordinación | `GarmentDetailsModal.razor`, `GarmentOutfitPanel.razor`, `Pages/Armario.razor`, `wwwroot/js/ui.js`, `wwwroot/css/app.css`: pestañas, sesión, foco y adaptación móvil. |

Tareas 1 y 2 preparan la ficha; 3 prepara persistencia; 4 consume 1–3; 5 endurece la API sin modificar contratos; 6 presenta lectura y conjunto; 7 integra edición; 8 verifica el recorrido completo. Las rutas de tabla sin prefijo se resuelven en la carpeta indicada en su fila.

Crear ledger de ejecución en `.superpowers/sdd/2026-10-05-garment-details/progress.md` al empezar la implementación. Registrar RED/GREEN, archivos propios, revisión y limitaciones; no guardar datos reales ni secretos. La planificación no inicia pruebas ni modifica producto.

### Task 1: Catálogo visual y selección cromática compatible

**Files:** Create `src/Wardrobe.Domain/GarmentColorCatalog.cs`, `src/Wardrobe.Web/State/GarmentColorSelection.cs`, `tests/Wardrobe.Domain.Tests/GarmentColorCatalogTests.cs`, `tests/Wardrobe.Web.Tests/GarmentColorSelectionTests.cs`.

**Interfaces:**
- `NamedGarmentColor(string Id, string Label, string Hex, ColorFamily Family)`; `GarmentColorCatalog.All` y `Get(string id)` devuelven el catálogo de la tabla de la especificación. IDs: nombre español en minúscula, sin acentos, espacios como guiones (`azul-cielo`, `oliva-oscuro`). Muestras sRGB constantes, no extraídas de las fotos.
- `GarmentColorSelection.From(GarmentSnapshot source)` conserva los tres campos originales y expone `PrimaryId`, `SecondaryIds`, `LegacyText`, `HasChanges`.
- `SelectPrimary(string? id)`, `ToggleSecondary(string id)` y `ApplyTo(GarmentSnapshot target)` validan ID, evitan duplicados y aplican solo un cambio explícito. Seleccionar como principal un secundario lo retira de los secundarios. Un principal no puede añadirse como secundario.

- [ ] **Step 1 — RED:** escribir `ToneUsesExistingFamily`, `UnknownLegacyTextSurvivesUnrelatedSave`, `SecondaryOnlyDoesNotBecomePrimary`, `PrimaryAndSecondaryCannotRepeat`. Assertions mínimas:

```csharp
Assert.Equal(ColorFamily.LightBlue, GarmentColorCatalog.Get("azul-cielo").Family);
Assert.Equal(ColorFamily.Navy, GarmentColorCatalog.Get("azul-marino").Family);
var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"] with { Colors = "verde botella con dibujo" };
Assert.Equal(source, GarmentColorSelection.From(source).ApplyTo(source));
```

- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter FullyQualifiedName~GarmentColorSelectionTests` y `dotnet test tests/Wardrobe.Domain.Tests --filter FullyQualifiedName~GarmentColorCatalogTests`; deben fallar por los tipos ausentes.
- [ ] **Step 3 — GREEN:** implementar únicamente los tipos/interfaces anteriores, todos los tonos y familias de la especificación. Descripción nueva: nombres separados por comas, principal primero. Si hay texto ambiguo, no convertirlo hasta que el usuario cambie los colores. Probar registros sin Colors pero con PrimaryColor y secundarios no reconocidos.
- [ ] **Step 4:** repetir ambos comandos y exigir cero fallos; registrar archivos y commit previsto `feat: add compatible visual garment colors`.

### Task 2: Borrador de metadatos y validación sin pérdida

**Files:** Create `src/Wardrobe.Web/State/GarmentEditValues.cs`, `GarmentEditorSession.cs`, `GarmentChangedException.cs`, `tests/Wardrobe.Web.Tests/GarmentEditorSessionTests.cs`.

**Interfaces:**
- `GarmentEditValues` es un record con Category obligatorio y Subcategory, Brand, Model, Size, Materials, Fit, Season, Uses, Notes como texto nullable; PriceText y PurchaseYearText como texto de entrada; Condition, Availability, SleeveLength y StyleProfile tipados. Photos, Id, Version y marcas de eliminación no son editables.
- `GarmentEditorSession.Open(GarmentSnapshot source)` expone `Source`, `Values`, `Colors`, `IsDirty`; `Update(GarmentEditValues values)` y `CaptureForSave(int currentYear)` producen un `GarmentSnapshot` completo sin modificar Source. `MatchesSource(GarmentSnapshot current)` compara contenido completo y versión, no igualdad referencial de Photos.
- Opciones de estación y ocasión de la especificación; una ayuda `GarmentTagSelection` en el mismo archivo de valores expone `From(string? raw, IReadOnlyList<string> known)`, `Select(string label, bool enabled)`, `ToText()`. Conserva texto ajeno sin reordenarlo si no se tocó. Todo el año desmarca las cuatro estaciones.

- [ ] **Step 1 — RED:** `PriceAcceptsCommaAndDot`, `BlankPriceIsUnknownAndZeroIsValid`, `OnlyChangedFieldsAreReplaced`, `LegacyTagsAndColorsArePreserved`, `LocalChangeWithoutVersionChangeIsDetected`. Usar CultureInfo es-ES y en-US; comprobar valores 29,95, 29.95, 0, vacío y -1; año 1900, actual+1 y actual+2. Assertions:

```csharp
var source = WebFixtures.OutfitReadyWardrobe().Garments["W001"];
var session = GarmentEditorSession.Open(source);
session.Update(session.Values with { PriceText = "29,95", Size = "XL" });
var saved = session.CaptureForSave(2026);
Assert.Equal(29.95m, saved.Price);
Assert.Equal(source.Photos, saved.Photos);
Assert.False(session.MatchesSource(source with { Size = "M" }));
```

- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter FullyQualifiedName~GarmentEditorSessionTests`; confirmar RED por interfaces nuevas.
- [ ] **Step 3 — GREEN:** implementar el borrador y opciones, validación de enumerados, categoría y números; respetar sin truncar campos no editados. Precio permite coma o punto decimal sin interpretar un separador decimal como miles. Rechazar una entrada numérica ambigua en vez de adivinar. Año vacío y texto vacío de un campo explícitamente editado equivalen a null.
- [ ] **Step 4:** repetir comando, exigir GREEN y registrar commit previsto `feat: model lossless garment metadata editing`.

### Task 3: Proyección offline y revisión persistente de rechazos

**Files:** Modify `src/Wardrobe.Web/Offline/LocalWardrobeState.cs`, `IndexedDbWardrobeStore.cs`, `wwwroot/js/wardrobe-indexeddb.js`, `src/Wardrobe.Web/Sync/WebSyncClient.cs`, `tests/Wardrobe.Web.Tests/WebSyncClientTests.cs`; Create `src/Wardrobe.Web/Offline/LocalChangeReview.cs`, `tests/Wardrobe.Web.Tests/GarmentPendingSyncTests.cs`, `LocalChangeReviewTests.cs`, `Fakes/ScriptedWardrobeApiClient.cs`; extend `PublishedPwaOfflineTests.cs` con pruebas reales de IndexedDB.

**Interfaces:**
- Añadir propiedades init retrocompatibles a LocalWardrobeState, con colecciones vacías por defecto: `PendingBasePayloads: IReadOnlyDictionary<Guid,string>`, `WearVersions: IReadOnlyDictionary<string,long>`, `ChangeReviews: IReadOnlyList<LocalChangeReview>`.
- `LocalChangeReview(Guid OperationId, SyncOperation Attempted, string Detail, string? BasePayloadJson, string? RemotePayloadJson, long RemoteVersion)` conserva intento y comparación. Copiar estos campos en PersistedState, Normalize, serialization y comparador JS; mantener databaseVersion=1 y los object stores existentes.
- ScriptedWardrobeApiClient implementa las dos firmas de IWardrobeApiClient. Tiene callbacks `OnPush: Func<SyncPushRequest,CancellationToken,Task<IReadOnlyList<SyncOperationReceipt>>>`, `OnPull: Func<long,CancellationToken,Task<SyncPullResponse>>` y lista de solicitudes enviadas, para demostrar rechazo terminal y recuperación sin modificar FakeWardrobeApiClient existente.
- `LocalWardrobeState.ApplyRemote(current, receipts, pull)` mantiene su firma. Capturar rechazos terminales, retirar esas operaciones de Outbox y mantener su revisión; actualizar remoto de la revisión cuando llegan nuevas revisiones. Aplicar el pull antes de reaplicar Garment/Wear pendientes en orden cronológico. Preservar tombstones y versiones Wear aunque desaparezca el registro del historial.
- Rechazo revisable significa SyncStatus.PendingChanges; nunca Synchronized mientras exista una revisión. Failed sigue reservado para errores no resueltos del transporte/protocolo. Sign-out borra también estos metadatos privados.

- [ ] **Step 1 — RED:** `PendingGarmentAndWearSurvivePull`, `WearDeleteVersionSurvivesReload`, `TerminalRejectionIsRetainedButNeverResent`, `LostReceiptCanBeRecovered`, `OlderRejectedEditCannotReplaceLaterAcceptedEdit`, `LegacyEnvelopeDefaultsAndCasCoverReviewFields`. Usar receipts mezclados Applied/Rejected, operación posterior aún pendiente y pull sin nuevos cambios; comprobar Outbox, revisión y versiones sin duplicados ni pérdida de payload.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter "FullyQualifiedName~GarmentPendingSyncTests|FullyQualifiedName~LocalChangeReviewTests"`; confirmar RED. Para CAS de nuevos campos, prueba publicada que cambia solo ChangeReviews desde otra pestaña y exige que el snapshot anterior sea rechazado.
- [ ] **Step 3 — GREEN:** implementar proyección. Ante un rechazo sin versión remota fiable, WebSyncClient hace un único PullAsync(0) adicional antes de confirmar la revisión; si falla, mantiene las operaciones para recuperar sus receipts idempotentes en el siguiente intento. Las revisiones pueden obtener el payload más reciente de ese pull completo aunque su revisión ya esté bajo Cursor; el catálogo no se retrocede. Si tampoco existe la entidad en esa copia remota, guardar RemotePayloadJson=null y bloquear el reenvío hasta revisión, no presentar la base local como remota. Mostrar el intento en ChangeReviews, no sobrescribir una operación posterior aceptada. Nunca retirar operaciones posteriores por compartir EntityId. En lecturas antiguas, campos omitidos equivalen a colecciones vacías y WearVersions se inicializa desde versiones activas conocidas.
- [ ] **Step 4:** repetir los tests nuevos más `LocalWardrobeStateTests` y `WebSyncClientTests`, exigir GREEN; registrar commit previsto `fix: preserve offline garment edits and rejected changes`.

### Task 4: Guardado atómico de ficha y registro diario

**Files:** Modify `src/Wardrobe.Web/State/PwaWardrobeState.cs` (declararlo partial, conservar ctor y API existentes), `src/Wardrobe.Web/Program.cs`, `wwwroot/js/ui.js`; Create `PwaWardrobeState.Garments.cs`, `.Wear.cs`, `.Reviews.cs`, `IClientDateProvider.cs`, `BrowserClientDateProvider.cs`, `GarmentUsage.cs`, `src/Wardrobe.Domain/WearStatistics.cs`; tests `GarmentSavingTests.cs`, `GarmentWearTests.cs`, `GarmentReviewResolutionTests.cs`, `Fakes/FakeClientDateProvider.cs`, `tests/Wardrobe.Domain.Tests/WearStatisticsTests.cs`.

**Interfaces:**
- `IClientDateProvider.GetTodayAsync(CancellationToken): Task<DateOnly>`; BrowserClientDateProvider usa `wardrobeUi.localDate()` (componentes de fecha local, ISO yyyy-MM-dd). Registrar servicio por DI. Firma de constructor: `PwaWardrobeState(ILocalWardrobeStore local, WebSyncClient sync, TimeProvider? timeProvider = null, IClientDateProvider? clientDateProvider = null)`. El fallback para consumidores sin proveedor utiliza GetLocalNow del TimeProvider; la app web siempre registra BrowserClientDateProvider y las pruebas de fecha inyectan FakeClientDateProvider.
- `SaveGarmentAsync(GarmentEditorSession session, CancellationToken): Task<GarmentSnapshot>`; `RecordWearTodayAsync(string garmentId, bool worn, CancellationToken): Task<WearActionResult>` donde `WearActionResult(DateOnly Date, bool Changed)` diferencia pulsación duplicada.
- `WearStatistics.Calculate(decimal? price, IEnumerable<WearEntry> history): WearStats`; `GarmentUsage.For(GarmentSnapshot garment, IEnumerable<WearSnapshot> history): WearStats` filtra IsDeleted e ItemId y delega cálculo. LastWorn es Max; deduplicar fechas; CostPerWear null con cero días o precio null.
- `DiscardReviewAsync(Guid operationId, CancellationToken): Task`; `ResendReviewAsync(Guid operationId, GarmentEditorSession? reviewedGarment, CancellationToken): Task`. Para Garment exigir formulario revisado sobre el remoto actual y preservar sus fotos. Para Wear validar estado y fecha actuales; no permitir reenviar registro futuro ni registrar sobre prenda eliminada/no disponible. Mantener otras operaciones.

- [ ] **Step 1 — RED:** tests de guardado atómico, FailWrites, dispositivo ausente, CAS agotado, prenda eliminada o modificada sin cambio de Version, uso duplicado, alta→Deshacer→alta offline, revisión sobre remoto eliminado, y estadísticas con fechas desordenadas/duplicadas. `OpeningBeforeMidnightRecordsTheDayOfTheClick` cambia el proveedor entre abrir ficha y registrar, y comprueba la identidad del día nuevo. Ejemplos:

```csharp
Assert.Equal(29.95m / 3m, WearStatistics.Calculate(29.95m,
    new[] { new WearEntry("W001", new(2026,10,1)), new WearEntry("W001", new(2026,10,2)), new WearEntry("W001", new(2026,10,3)) }).CostPerWear);
// Tras dos RecordWearTodayAsync("W001", true, ct): un WearSnapshot y una operación.
// Tras FailWrites: ficha original, Outbox vacío y borrador aún modificado.
```

- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter "FullyQualifiedName~GarmentSavingTests|FullyQualifiedName~GarmentWearTests|FullyQualifiedName~GarmentReviewResolutionTests"` y test de dominio WearStatisticsTests; confirmar RED.
- [ ] **Step 3 — GREEN:** guardar local snapshot y operación juntos mediante TrySaveSnapshotAsync; usar GUID de operación estable durante los reintentos CAS, máximo cinco intentos, timestamp monotónico por entidad y BaseVersion conocida. Capturar base para poder revisar rechazos. No marcar sesión limpia hasta que el guardado se confirme. RecordWearTodayAsync consulta la fecha al pulsar, no al abrir la ficha. Delete de hoy puede deshacer un registro aunque la prenda pase a lavandería; nunca altera otros días.
- [ ] **Step 4:** exigir GREEN y probar reload/revisión del mismo store. Reenviar genera nuevo OperationId y versión de referencia revisada; descartar no borra un guardado posterior. Registrar commit previsto `feat: save garment information and daily wear offline`.

### Task 5: Validación de metadatos y usos en la API

**Files:** Create `src/Wardrobe.Api/Application/GarmentSyncValidation.cs`, `WardrobeCalendarSettings.cs`, `tests/Wardrobe.Api.Tests/GarmentMetadataSyncTests.cs`, `GarmentWearSyncTests.cs`, `Fakes/GarmentSyncHarness.cs`; Modify `SyncApplicationService.cs`, `Program.cs`, `tests/Wardrobe.Web.Tests/PublishedPwaHost.cs`. Los tests anteriores de Wear que carezcan de prenda propia deben sembrarla mediante SyncFixtures.GarmentOperation, no relajar la validación.

**Interfaces:**
- `WardrobeCalendarSettings` resuelve `TimeZoneInfo` desde `Wardrobe:TimeZoneId`, defecto Europe/Madrid; configurar y validar al iniciar. Argumento opcional adicional a SyncApplicationService conserva construcciones actuales de tres argumentos.
- `GarmentSyncValidation.ValidateGarment(GarmentSnapshot item, int currentYear): void`; `ValidateWearIdentity(SyncOperation operation, WearSnapshot wear): void`. Un resultado inválido se traduce a receipt Rejected con `invalid_payload`; conservar `media_not_found`, `conflict_lost`, seguridad y validación de StyleProfile existentes.
- `GarmentSyncHarness.CreateAsync(DateTimeOffset utcNow): Task<GarmentSyncHarness>` reutiliza ApiDbFixture, Fakes.MutableClock y Fakes.InMemoryBlobStore; expone Db, Clock, OwnerId, DeviceId y Service y libera el fixture en DisposeAsync. Los harness privados de otros tests no son accesibles desde las nuevas clases.
- En ValidatePayloadAndMediaAsync verificar para Wear la entidad Garment del mismo owner. Upsert exige prenda disponible/no eliminada y fecha <= hoy en zona configurada; Delete permite retirar uso de una prenda propia ya no disponible. Incluir EntityId=ItemId|fecha, valor IsDeleted coherente con Kind. No validar el acceso solo por el ID suministrado por el cliente.

- [ ] **Step 1 — RED:** `MadridTodayIsValidBeforeUtcMidnight`, `FutureWearIsRejected`, `WearMustReferenceOwnedGarment`, `WrongWearEntityIdIsRejected`, `InvalidEnumsAndNegativePriceAreRejected`, `RepeatedWearOperationIsIdempotent`, `ToneTextSurvivesDesktopRoundTrip`. Fijar clock UTC a 2026-10-05T22:30:00Z: Madrid ya es 2026-10-06; hoy válido, 2026-10-07 inválido. Comprobar autorización de dispositivo revocado y owner distinto sin filtración de datos.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Api.Tests --filter "FullyQualifiedName~GarmentMetadataSyncTests|FullyQualifiedName~GarmentWearSyncTests"`; confirmar RED.
- [ ] **Step 3 — GREEN:** implementar validaciones y configuración; preservar campos omitidos según contrato heredado de StyleProfile. En PublishedPwaHost, sembrar EntityStates coherentes con SyncRevisions (IDs, OwnerId, versión, payload y revisión) para que la pertenencia se compruebe con datos reales de prueba, no una excepción de desarrollo. Añadir prueba de ida/vuelta usando `Wardrobe.Persistence.Sync.CatalogSnapshotMapper` y store temporal, nunca DB instalada.
- [ ] **Step 4:** exigir GREEN y ejecutar todo `dotnet test tests/Wardrobe.Api.Tests`; registrar commit previsto `fix: validate garment and wear synchronization payloads`.

### Task 6: Información visual y pestañas accesibles

**Files:** Create `src/Wardrobe.Web/Components/GarmentInformation.razor`, `GarmentColorPicker.razor`, `tests/Wardrobe.Web.Tests/PublishedGarmentDetailsTests.cs`; Modify `GarmentDetailsModal.razor`, `GarmentOutfitPanel.razor`, `Pages/Armario.razor`, `wwwroot/css/app.css`, `wwwroot/js/ui.js`, `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`, `PublishedCombinationBarTests.cs`, `PublishedSelectiveVariationTests.cs` (selectores de apertura del conjunto, sin reducir sus assertions).

**Interfaces:**
- GarmentInformation parámetros `Garment: GarmentSnapshot`, `Stats: WearStats`, `Today: DateOnly`, `IsBusy: bool`, `OnEdit: EventCallback`, `OnWearChanged: EventCallback<bool>`. Fotos/etiquetas usan IMediaCache existente y bloque expandible; no usar rutas originales como fallback de frontal.
- GarmentColorPicker recibe `Selection: GarmentColorSelection`, `ReadOnly: bool`, `OnChanged: EventCallback`; los botones de paleta llevan aria-pressed y etiqueta, los de lectura distinguen principal/secundarios.
- Modal usa enum privado Information/Outfit y paneles montados con hidden al alternar. ID `garment-dialog` y retorno de foco existentes permanecen. Tabs IDs `garment-tab-information`, `garment-tab-outfit`; paneles enlazados por aria-controls/aria-labelledby. GarmentOutfitPanel expone `HasPendingChanges` desde `_session?.IsDirty` y conserva `RequestLeaveAsync()` para coordinación.

- [ ] **Step 1 — RED:** prueba publicada `InformationAndOutfitTabsPreserveMarkedPiecesAndUndoSession`: abrir camisa, verificar rol tab y datos, pasar a Conjunto, seleccionar Tonal y piezas, marcar solo pantalón y generar una variación, volver a Información y regresar; IDs, marcas, modo y nombre deben ser idénticos, y Deshacer debe recuperar la propuesta anterior. `InformationShowsCostAndNoOriginalFallback`: precio 29,95 y tres días da texto 9,98 €; sin precio/usos muestra Sin calcular. `TabsWorkWithKeyboardAndReturnFocus`: Left/Right/Home/End, Escape y foco en tarjeta.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter FullyQualifiedName~InformationAndOutfitTabsPreserveMarkedPiecesAndUndoSession`; confirmar RED por tabs ausentes, no por harness roto. El nombre actualizado añade comprobación explícita de marcas y Deshacer.
- [ ] **Step 3 — GREEN:** implementar componentes y grupos de datos de la especificación, etiquetas españolas, sin filas vacías; notas expandibles y miniaturas con rol en español. Inicio de cada ficha en Información; lazy mount del conjunto solo la primera vez; no desmontarlo al alternar. Mostrar uso diario tras persistir y mantener la acción deshabilitada mientras guarda. Estado de guardado/sync en aria-live, sin mensajes de éxito anticipados.
- [ ] **Step 4:** exigir GREEN para las pruebas del archivo PublishedGarmentDetailsTests y regresión del panel (`--filter FullyQualifiedName~PublishedPwaOfflineTests` cubre la clase parcial compartida); registrar commit previsto `feat: add information and outfit tabs to garment details`.

### Task 7: Formulario dentro de la ficha y revisión de conflictos

**Files:** Create `src/Wardrobe.Web/Components/GarmentMetadataEditor.razor`, `GarmentChangeReview.razor`, `tests/Wardrobe.Web.Tests/PublishedGarmentEditingTests.cs`; Modify `GarmentDetailsModal.razor`, `Pages/Armario.razor`, `wwwroot/css/app.css`; reutilizar `DiscardChangesGuard.razor`, sin cambiar su contrato si no es necesario.

**Interfaces:**
- GarmentMetadataEditor recibe `Session: GarmentEditorSession`, `IsBusy: bool`, `OnSave: EventCallback<GarmentEditorSession>`, `OnCancel: EventCallback`. Expone `RequestLeaveAsync(): Task<bool>` para guardar/descartar protección de salida del borrador.
- GarmentChangeReview recibe `Review: LocalChangeReview`, `OnDiscard: EventCallback<Guid>`, `OnResend: EventCallback<GarmentEditorSession?>`; comparar etiquetas/campos del intento y remoto, fotos readonly. No permitir reenviar sin comprobar el estado remoto actual.
- `Armario` actualiza `_selectedGarment` con la instantánea persistida y refresca catálogo después de guardar, sin cerrar el modal. En el modal, editar metadatos exige resolver primero una sesión de outfit pendiente; después de guardar se invalida solo la sesión limpia anterior y la próxima apertura usa datos nuevos.

- [ ] **Step 1 — RED:** pruebas `EditWithinModalPersistsAndSurvivesOfflineReload`, `CancelAndDiscardDoNotApplyMetadata`, `StorageErrorPreservesDirtyForm`, `EditingMetadataRequiresResolvingOutfitDraft`, `RejectedEditCanBeReviewedAfterReload`. Seleccionar Azul cielo principal y Blanco secundario, cambiar talla y ocasión, guardar; verificar PrimaryColor=LightBlue, texto exacto, hashes/fotos intactos y operación Garment. Fallo de IndexedDB mantiene formulario y catálogo originales, sin éxito. Rechazo permite descartar o reenviar revisado, nunca automáticamente.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter FullyQualifiedName~PublishedPwaOfflineTests`; confirmar RED. Las pruebas del archivo PublishedGarmentEditingTests pertenecen a esa clase parcial, no a una clase con el nombre del archivo.
- [ ] **Step 3 — GREEN:** formulario compacto por grupos, paleta solo al editar y botones Guardar/Cancelar. Lista de estaciones/ocasiones seleccionables y texto adicional conservado. Mensajes de validación junto al campo, conservación del borrador al fallar y protección al cerrar/cambiar de prenda, más NavigationLock para salida interna/externa como en OutfitEditor. Resolver un descarte de outfit destruye esa sesión solo después de confirmar; no basta con ocultarla. No abrir otro dialog ni ventana; los avisos de decisión se integran en el modal existente. Revisiones Wear usan comparación de día/estado y acciones pertinentes sin abrir formulario de metadatos.
- [ ] **Step 4:** exigir GREEN y regresión de cambios pendientes del outfit; registrar commit previsto `feat: edit and review garment information in place`.

### Task 8: Recorrido completo, responsive y revisión final

**Files:** Extend `tests/Wardrobe.Web.Tests/PublishedGarmentDetailsTests.cs`, `PublishedGarmentEditingTests.cs`; Create `PublishedGarmentSyncTests.cs`; update documentación de verificación en `docs/superpowers/plans/2026-10-05-garment-details-review.md` solo con evidencia nueva.

**Interfaces:** Consumir todas las anteriores y el PublishedPwaHost existente. Pruebas de interfaz deben usar roles/etiquetas y datos de prueba; no dar por buena una prueba con fixtures desactualizados. No cambiar comportamiento de producto aquí salvo correcciones con test RED previo.

- [ ] **Step 1 — RED:** tests `TwoDevicesShareMetadataAndSingleDailyUse`, `MobileTabsDoNotOverlapCombinationActions`, `OfflineEditThenRemoteConflictKeepsBothForReview`. Dos contextos de navegador con sesiones de dispositivos distintos del owner de prueba; registrar el mismo día, sincronizar, contar una entrada. Editar color/talla, recibirlos en contexto segundo y comprobar modelo de escritorio temporal. Probar 360×780, 390×844 y 768×1024, zoom de texto 200%, viewport bajo con teclado y prefieres movimiento reducido; sin overflow horizontal, controles >=44 px, foco visible y barras sin intersección que oculte controles.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter "FullyQualifiedName~TwoDevicesShareMetadataAndSingleDailyUse|FullyQualifiedName~MobileTabsDoNotOverlapCombinationActions|FullyQualifiedName~OfflineEditThenRemoteConflictKeepsBothForReview|FullyQualifiedName~LegacyEnvelopeDefaultsAndCasCoverReviewFields"`; confirmar RED si falta comportamiento y registrar hallazgos reales de layout. Filtrar por métodos reales, no por el nombre del archivo PublishedGarmentSyncTests.
- [ ] **Step 3 — GREEN:** corregir solo hallazgos propios con pruebas. Repetir fixtures de camisa+jersey, bañador, prenda no disponible, foto no descargada y vista de información extensa. Usar la suite existente de variación, capas, rotación y barra: no reducir assertions para acomodar una regresión.
- [ ] **Step 4:** ejecutar `dotnet test Wardrobe.sln`, `node --test deploy/vercel/build.test.mjs`, `dotnet build src/Wardrobe.App/Wardrobe.App.csproj --no-restore`, `git diff --check`. Exigir exit 0 y contar resultados nuevos; no reutilizar números de pruebas anteriores como evidencia actual. Inspeccionar visualmente un preview local con fixtures sin iniciar sesión real; no publicar para probar.
- [ ] **Step 5:** revisión independiente de toda la rama, si hay herramienta de subagentes disponible; proporcionar spec, plan, diff propio y evidencia. Si no está disponible, declarar la limitación y hacer revisión inline sin llamarla independiente. Corregir hallazgos, repetir verificaciones afectadas y registrar commit previsto `test: verify visual garment detail and synchronization flows`.
- [ ] **Step 6:** entregar resumen de funciones verificadas y pendientes, ledger y cambios propios. Pedir decisión separada para integración/publicación. No fusionar ni subir por el hecho de terminar estas pruebas.

## Auto-revisión del plan

Cobertura: spec §§1–2 fijan alcance y contexto; §3 → tareas 6–8; §4 → 2,4,5,7; §5 → 1,2,5,6,7; §6 → 3–6,8; §7 → 2–5,7,8; §8 → 6,8; §9 → pruebas de las ocho tareas; §10 → handoff y límites globales. Las cinco condiciones Review Focus tienen tests nombrados. Interfaces y nombres se mantienen entre tareas. No se modifica GarmentSnapshot ni WearSnapshot, no se prometen datos inferidos y no hay instrucciones para editar inventario de producción.

## Execution Handoff

Estado actual (2026-10-05): David autorizó fusionar y publicar antes de continuar con la siguiente entrega. Tras cambiar el acceso de la sesión, el build real de la solución y la ejecución de tests funcionan. Las incidencias reproducidas en las pruebas de navegador se corrigen y comprueban antes de la suite final. La integración/publicación se ejecutará después de esa verificación; no se pide a David que use PowerShell, cambie credenciales o haga pruebas locales.

Las tareas 1–7 tienen implementación y cobertura escrita; la tarea 8 registra evidencia y revisión en `2026-10-05-garment-details-review.md` y en `.superpowers/sdd/2026-10-05-garment-detail-information-outfit/progress.md`. Los datos de las pruebas son temporales. Se preservan los cambios nativos sin commit, fotos, inventario instalado y credenciales. No se cambia el esquema remoto.

Contexto histórico: David había aprobado continuar en la copia aislada con una excepción de compilación estática porque MSBuild/VSTest no podían conectarse a sus hosts auxiliares y el índice Git común no era escribible. Esos resultados siguen documentados como compilación parcial, nunca como tests aprobados. Las restricciones dejaron de reproducirse después del cambio de permisos efectuado por David, no por una modificación de seguridad del producto.
