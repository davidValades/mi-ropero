# Outfit Timed Laundry Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Registrar un outfit y bloquear sus prendas durante 96 horas de forma atómica, sincronizable y reversible sin sobrescribir cambios posteriores.

**Architecture:** Añadir procedencia y vencimiento al JSON de la prenda existente; no crear entidades nuevas de sincronización ni tablas del servidor. Cada nuevo uso conserva su OperationId y lleva un manifiesto de grupo; el servidor valida y aplica el grupo completo antes de guardar. Una política compartida evalúa vencimiento; transiciones explícitas y condicionales controlan la liberación.

**Tech Stack:** .NET 10, C#, Blazor WASM/PWA, WPF, SQLite, EF Core, PostgreSQL; xUnit y Playwright existentes.

**Spec:** `docs/superpowers/specs/2026-10-08-outfit-laundry-daily-weather-design.md`

## Global Constraints

- Cuatro días significa 96 horas desde la primera confirmación local guardada, con vencimiento UTC y presentación en hora local.
- Incluir calzado y abrigo cuando estén seleccionados; no lavar prendas excluidas por el usuario.
- Los estados manuales Laundry sin fecha, Repair y Retired no vencen. No convertir usos antiguos en lavados al instalar la actualización.
- Conservar prenda base, piezas protegidas, abrigo vacío y modo Fácil/Tonal/Contraste en Cambiar.
- No alterar fotos, credenciales, permisos ni inventario real para probar. No publicar al terminar tareas individuales.
- Trabajar en copia aislada desde main a3fbeaa o su sucesor documental; preservar el worktree `design/layered-outfits-showcase` y su índice.
- API compatible antes de clientes nuevos; ninguna degradación silenciosa a uso y disponibilidad independientes.

## Review Focus

1. Un grupo cruza el límite de 100 operaciones o 2 MiB del escritorio: no dividir ni confirmar parcialmente (tarea 4).
2. Dos dispositivos tienen cambios offline sobre la misma prenda: uno no libera el bloqueo del otro (tareas 2–3).
3. Una caché optimista es reemplazada por un pull autoritativo: conservar intención pendiente, restaurar todas las prendas del grupo rechazado (tarea 3).
4. Una edición antigua incluye disponibilidad Available sin conocer el bloqueo: no liberar ni borrar procedencia (tarea 2).
5. Un uso existe antes del lavado, pero la prenda está ahora bloqueada: identificarlo como ya registrado, no duplicarlo ni reiniciar el plazo (tareas 3–4).

## Mapa de archivos y decisiones de interfaz

Crear `src/Wardrobe.Domain/LaundryHold.cs` y `LaundryPolicy.cs`; modificar `ClothingItem.cs`. `LaundryHold(Guid Id, Guid SourceWearOperationId, DateTimeOffset StartedAtUtc, DateTimeOffset AvailableAtUtc)` es inmutable; para un nuevo uso Id = SourceWearOperationId = OperationId. `LaundryPolicy.EffectiveAvailability(Availability stored, LaundryHold? hold, DateTimeOffset now)` solo devuelve Available por vencimiento si stored es Laundry y hold es válido; los demás estados prevalecen. No muta el catálogo.

Crear `src/Wardrobe.Contracts/LaundryContracts.cs`; añadir `LaundryHold? Laundry = null` al final de `GarmentSnapshot`. Añadir valores al final de SyncOperationKind: `WearWithLaundry = 4`, `SetLaundryAvailability = 5`. No cambiar valores existentes ni SyncEntityKind.

`WearWithLaundrySnapshot(WearSnapshot Wear, Guid GroupId, IReadOnlyList<Guid> GroupOperationIds, long GarmentBaseVersion, DateTimeOffset StartedAtUtc, DateTimeOffset AvailableAtUtc)` vive en contratos. Un grupo contiene 1–100 usos distintos del mismo dispositivo/fecha; todos repiten el mismo manifiesto ordenado, instante y vencimiento. El manifiesto enumera exactamente las operaciones nuevas, nunca las prendas ya registradas. `SetLaundryAvailabilitySnapshot(string ItemId, Guid? ExpectedHoldId, Availability Availability)` requiere BaseVersion de prenda exacta; sin hold permite cambios manuales solo si el servidor tampoco tiene hold. Destinos Available, Laundry, Repair y Retired. Toda alteración explícita termina el hold vigente; Laundry manual no recibe plazo.

`SyncCapabilities(int WearUndoProtocol, int OutfitLaundryProtocol)` y `GetCapabilitiesAsync(CancellationToken)` se añaden a ambos clientes API. `/health` conserva wearUndoProtocol=1 y añade outfitLaundryProtocol=1. La cola nueva puede guardarse offline pero solo se envía con capacidad 1. Estado incompatibilidad: `Actualiza la conexión para sincronizar el lavado`; intención permanece pendiente.

### Tarea 1: Política, contratos y persistencia local aditiva

**Files:** Crear los cuatro archivos compartidos anteriores. Modificar `CatalogContracts.cs`, `SyncContracts.cs`, `ClothingItem.cs`, `WardrobeStore.cs`, `WardrobeStore.Features.cs`, `Persistence/Sync/CatalogSnapshotMapper.cs`. Crear `src/Wardrobe.Persistence/WardrobeStore.Laundry.cs`, `tests/Wardrobe.Domain.Tests/LaundryPolicyTests.cs`, `LaundryPersistenceTests.cs`, `tests/Wardrobe.Contracts.Tests/LaundryContractTests.cs`.

**Interfaces:** Produce los tipos anteriores y mapeo bidireccional. SQLite añade únicamente `laundry_json TEXT NULL` mediante el patrón de inspección/adición existente; lectura/escritura parametrizada dentro de la transacción de la prenda. JSON nulo significa ausencia de plazo, no liberación intencionada.

- [ ] Escribir `TimedLaundryReturnsAt96Hours`, `ManualStatesNeverExpire`, `SnapshotWithoutLaundryStillLoads` y `LocalDatabaseUpgradePreservesPhotosAndUses`. Assertions decisivas:

```csharp
Assert.Equal(start.AddHours(96), hold.AvailableAtUtc);
Assert.Equal(Availability.Laundry, LaundryPolicy.EffectiveAvailability(Availability.Laundry, hold, start.AddHours(96).AddTicks(-1)));
Assert.Equal(Availability.Available, LaundryPolicy.EffectiveAvailability(Availability.Laundry, hold, start.AddHours(96)));
Assert.Equal(Availability.Repair, LaundryPolicy.EffectiveAvailability(Availability.Repair, hold, start.AddDays(10)));
```

- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --filter Laundry` y equivalente Contracts; confirmar RED por comportamiento/tipos ausentes.
- [ ] Implementar validación de IDs no vacíos, fechas UTC y diferencia exacta de 96 horas; snapshot antiguo con null sigue válido. No actualizar filas históricas ni modificar bytes de fotos.
- [ ] Repetir las pruebas y suites Domain/Contracts completas; exigir GREEN y round-trip SQLite/JSON con hold intacto.
- [ ] Commit solo archivos de esta tarea: `feat: persist source-bound timed laundry`.

### Tarea 2: Aplicación atómica y compatibilidad del servidor

**Files:** Crear `src/Wardrobe.Api/Application/SyncApplicationService.Laundry.cs`; modificar `SyncApplicationService.cs`, `GarmentSyncValidation.cs`, `Program.cs`. Crear `tests/Wardrobe.Api.Tests/OutfitLaundrySyncTests.cs` y `LaundryCompatibilityTests.cs`. Crear en esta rama `tests/Wardrobe.Postgres.Tests/Wardrobe.Postgres.Tests.csproj`, `PostgresLaundryFixture.cs` y `OutfitLaundryConcurrencyTests.cs`, sin reutilizar a ciegas archivos no confirmados del worktree anterior.

**Interfaces:** Consume tarea 1. Añade `ApplyWearLaundryGroupAsync(Guid ownerId, Guid deviceId, IReadOnlyList<SyncOperation> operations, CancellationToken ct) -> Task<IReadOnlyList<SyncOperationReceipt>>` y `ReconcileExpiredLaundryAsync(Guid ownerId, CancellationToken ct) -> Task` privados en el servicio. Las revisiones emitidas son Wear/Upsert y Garment/Upsert normales; el recibo de cada uso apunta a su revisión Wear original, necesaria para Undo.

- [ ] Escribir `OneUnavailableMemberRejectsWholeGroup`, `ReplayDoesNotExtendDeadline`, `MissingOrAlteredManifestRejectsGroup`, `OldMetadataCannotClearHold` y `ExpiryIsOwnerScopedAndIdempotent`. Comprobar cero usos/bloqueos nuevos tras rechazo; tras replay, misma fecha de retorno y número de revisiones; preservar hold ante campos omitidos o null explícito en Upsert genérico.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj -c Release --filter Laundry`; verificar RED.
- [ ] En PushTransaction agrupar antes de aplicar, mantener orden respecto a operaciones ordinarias y prevalidar TODOS los miembros antes de mutar. Un grupo completo ya aceptado devuelve sus recibos; mezcla de miembros aceptados/desconocidos o payload distinto se rechaza sin nuevos efectos. No permitir reutilizar IDs con contenido distinto.
- [ ] Validar identidad/propiedad/fecha, versión de uso y prenda, disponibilidad efectiva, 96 horas, manifiesto completo y único. Fechas futuras respecto al reloj del servidor se rechazan con intención conservada; fechas pasadas por offline son válidas y no desplazan el vencimiento. Usos ya activos creados por otro dispositivo provocan conflicto del grupo, no doble contador.
- [ ] Aplicar usos y GarmentSnapshot con hold en la transacción serializable existente. Si hay rechazo posterior a cualquier escritura, rollback del grupo completo mediante savepoint antes de registrar rechazos. Concurrencia provoca rollback/reintento seguro, nunca recibos Applied de una transacción abortada.
- [ ] Implementar SetLaundryAvailability con versión exacta y ExpectedHoldId. Upsert genérico preserva hold y no cambia disponibilidad bajo hold, aunque un cliente antiguo envíe Available; Repair/Retired manuales usan la operación explícita. Delete conserva procedencia pero sigue no disponible; Restore no revive un hold ya vencido.
- [ ] Reconciliar expirados del propietario dentro de transacción en push/pull autorizados: pasar Laundry a Available solo si hold sigue siendo el leído, escribir revisión ordinaria y no tocar Repair/Retired/borrados. Mantener filtrado por propietario y parámetros EF existentes; sin migración PostgreSQL ni credenciales cloud.
- [ ] Añadir `ConcurrentGroupsOnlyOneCanWin`, `ExpiryAndManualRepairNeverLoseRepair` y `GroupFaultRollsBackEveryWearAndHold` en PostgreSQL real de pruebas. Fixture acepta exclusivamente loopback, crea una base temporal con nombre validado y ejecuta el modelo EF del producto; nunca usa la cadena de producción. Ejecutar `dotnet test tests/Wardrobe.Postgres.Tests/Wardrobe.Postgres.Tests.csproj -c Release` con conexión local: GREEN sin skips y ausencia de filas parciales. Si no hay runtime local, usar servicio PostgreSQL efímero en CI solo con autorización de ese paso; no sustituir la evidencia concurrente por SQLite.
- [ ] Ejecutar API completa y las regresiones de wear/metadata; commit `feat: apply outfit laundry groups atomically`.

### Tarea 3: PWA offline, Deshacer y candidatos

**Files:** Modificar `PwaWardrobeState.OutfitWear.cs`, `PwaWardrobeState.Garments.cs`, `LocalWardrobeState.cs`, `WebSyncClient.cs`, `IWardrobeApiClient.cs`, `HttpWardrobeApiClient.cs`, `SyncApplicationService.WearUndo.cs`. Crear `PwaWardrobeState.Laundry.cs`, `tests/Wardrobe.Web.Tests/OutfitLaundryOfflineTests.cs`; ampliar `OutfitWearTests.cs`, `WearUndoOfflineTests.cs`, `WearUndoSyncTests.cs`, `WebSyncClientTests.cs`.

**Interfaces:** Conservar RecordOutfitWearTodayAsync y OutfitWearResult/Change; las operaciones nuevas siguen teniendo un ID por uso. Añadir `ReleaseLaundryAsync(string garmentId, Guid expectedHoldId, CancellationToken ct) -> Task` al estado PWA. Para candidatos, usar copias con disponibilidad efectiva calculada al consultar, nunca guardar esta proyección como edición genérica.

- [ ] Escribir `RecordingOutfitPersistsUsesAndHoldsInOneCas`, `AlreadyRecordedDoesNotRestartLaundry`, `OfflineReloadAndExpiry`, `AuthoritativeRejectionRestoresWholeGroup`, `UndoPreservesNewerHold` y `OldApiLeavesIntentPending`. Comprobar selección parcial y calzado/abrigo incluidos; ningún commit parcial al forzar fallo CAS; Date/OperationIds estables durante reintentos.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --filter Laundry`; verificar RED.
- [ ] Identificar usos ya existentes antes de validar disponibilidad de los nuevos; generar una vez manifiesto, IDs e instante. Guardar historia, holds, bases y cola mediante un único TrySaveSnapshotAsync ligado al dispositivo/outfit; la proyección/rebase de la cola entiende el grupo entero y sus rechazos. No recurrir a dos escrituras independientes.
- [ ] Consultar capacidad antes de push de operaciones nuevas; no retirar cola por ausencia de capacidad. Conservar la protección CAS de identidad durante push/pull y la recuperación de recibos perdidos.
- [ ] Extender UndoWear para admitir origen WearWithLaundry y su revisión Wear/Upsert normal. Borrar uso solo con autorización original existente; liberar el hold únicamente si referencia ese OperationId, sigue vigente y prenda no tiene estado posterior. Uso y liberación propia se confirman transaccionalmente. Si el hold cambió, preservar y comunicarlo; no restaurar una disponibilidad guardada en una foto del pasado.
- [ ] Añadir fechas/motivos de preservación al resultado/status de Undo de forma aditiva; confirmar solo con recibos y revisión autoritativa. Mantener soportados usos antiguos sin hold.
- [ ] Sustituir las comparaciones directas relevantes por la política o la proyección efectiva: `CatalogBrowseState.cs`, `CatalogCoverRotation.cs`, `OutfitEditorSession.cs`, `PwaWardrobeState.cs`, `PwaWardrobeState.Wear.cs`, `PwaWardrobeState.Reviews.cs`, `WardrobeGapState.cs`; en Domain, `OutfitEligibility.cs`, `OutfitComposer.cs`, `ColorRules.cs`, `StyledOutfitEngine.cs`, `WardrobeFeatures.cs`, `WardrobeGapAnalysisJob.cs`; en Today, `TodayOutfitService.cs`. Recibir reloj/now explícito donde se evalúe el estado; no usar tiempo real en tests.
- [ ] Añadir `BlockedCandidatesStayOutUntilDeadline` y `ChangingSelectedKeepsProtectedSlotsAndMode` con frontera de 96 horas y abrigo vacío; ejecutar Web/Domain/API completas. Commit `feat: keep laundry offline and undo source-safe`.

### Tarea 4: Escritorio compatible y grupo indivisible

**Files:** Crear `src/Wardrobe.Persistence/WardrobeStore.OutfitLaundry.cs`. Modificar `DesktopSyncCoordinator.cs`, `ICloudWardrobeClient.cs`, `CloudWardrobeClient.cs`, `RemoteChangeApplier.cs`, `Persistence/Sync/LocalSyncJournal.cs`, `MainWindow.Today.cs`, `MainWindow.Editing.cs`, `MainWindow.Features.cs`, `WardrobeDashboard.Today.cs`, `WardrobeDashboard.Builder.cs`, `WardrobeDashboard.Create.cs`, `WardrobeDashboard.xaml.cs`. Crear `tests/Wardrobe.Domain.Tests/DesktopLaundrySyncTests.cs` y `tests/Wardrobe.App.Smoke/LaundryChecks.cs`.

**Interfaces:** `WardrobeStore.RecordOutfitWearWithLaundry(IReadOnlyList<string> itemIds, DateOnly day, DateTimeOffset now, Guid groupId) -> IReadOnlyList<SyncOperation>` guarda selección, historia, holds y cola en una transacción SQLite. `WardrobeStore.SetLaundryAvailability(string itemId, Guid? expectedHoldId, Availability target, DateTimeOffset now) -> bool` encola intención explícita. Sync comparte payloads/capacidades de tareas anteriores.

- [ ] Escribir `DesktopGroupIsNotSplitAtBatchBoundary`, `OversizedGroupRemainsPending`, `DesktopReadWriteKeepsRemoteHold`, `DesktopRepeatedWearDoesNotExtendHold`, `ManualRepairPreservedAfterExpiry`. Afirmar que lote cercano a 100 o 2 MiB no contiene manifiesto incompleto; que error no elimina operaciones; que SQLite rechaza toda selección si una nueva pieza no es válida.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --filter Laundry`; verificar RED.
- [ ] Implementar almacenamiento atómico y mapeo remoto sin producir eco en la cola. Preparar lotes por unidades de grupo, nunca por operación aislada; grupo que supera límite falla de forma recuperable. Desactivar renovación individual de IDs para grupos rechazados: no reutilizar referencias inconsistentes; conservar intención y revisión necesaria.
- [ ] Añadir evaluación efectiva a usos, Today y selección del escritorio; Laundry_Click usa liberación condicional del hold, edición explícita de estado usa SetLaundryAvailability. Reconsultar al activar la ventana, sin dejar candidatos obsoletos ni manipular piezas protegidas.
- [ ] Ejecutar Domain y smoke `dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- --laundry-check` sobre catálogo temporal. Commit `feat: synchronize timed laundry on desktop`.

### Tarea 5: Presentación web y pruebas de recorrido completo

**Files:** Modificar `OutfitWearAction.razor`, `GarmentInformation.razor`, `GarmentMetadataEditor.razor`, `GarmentCard.razor`, `OutfitDetailsModal.razor`, `GarmentLabels.cs`, `wwwroot/css/app.css`. Crear `tests/Wardrobe.Web.Tests/PublishedOutfitLaundryTests.cs`; ampliar `PublishedWearUndoSyncTests.cs` y `OutfitWearTests.cs`.

**Interfaces:** Consume ReleaseLaundryAsync y disponibilidad efectiva. Confirmación: «Registrar uso y enviar a lavado durante 4 días». Estado: «En lavado · disponible [fecha]»; acción: «Disponible de nuevo». No anunciar sincronización sin recibo.

- [ ] Escribir recorrido Playwright con servidor/almacén sintéticos: seleccionar parte del outfit, confirmar, ver lavados, reiniciar offline, saltar reloj y ver retorno; liberar una pieza manualmente; Deshacer sin alterar modificación posterior. Comprobar outfit guardado permanece y se indica indisponibilidad. Antes de implementar, ejecutar filtro PublishedOutfitLaundry y constatar RED.
- [ ] Implementar copy breve, selección por prenda, estado pendiente/conflicto y botón de liberación sin perder fotos. La edición de metadatos conserva hold; cambiar disponibilidad exige transición explícita.
- [ ] Ejecutar las pruebas nuevas y `dotnet test Wardrobe.sln -c Release` en salida limpia. Ejecutar smoke nativo Today/navigation/photos/style y laundry; revisar el diff con un revisor independiente disponible, sin usar la cuenta real como fixture.
- [ ] Commit `feat: show outfit laundry status and return dates`. Dejar la rama lista para revisión; no fusionar/publicar automáticamente.

## Entrega

Informe de pruebas nuevas y regresiones, contratos/capacidad comprobados, capturas móviles con datos ficticios y lista precisa de archivos. No se necesita alterar Supabase ni rotar claves. Antes de una publicación autorizada, verificar API con outfitLaundryProtocol=1 y solo después frontend; instalar escritorio únicamente con la app cerrada y respaldo del acceso anterior.
