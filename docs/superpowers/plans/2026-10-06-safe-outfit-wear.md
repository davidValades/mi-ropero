# Safe Outfit Wear Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Registrar el outfit realmente utilizado y permitir Deshacer sin eliminar usos anteriores o modificados desde otro dispositivo.

**Architecture:** Reutilizar Wear por prenda/día y su outbox; añadir UndoWear, condicionado por el servidor a la operación original aceptada y todavía vigente. El resultado remoto sigue siendo un Delete Wear ordinario para clientes antiguos. La interfaz conserva el resultado de cada escritura, bloquea cambios durante ella y distingue pendiente, confirmado y rechazado.

**Tech Stack:** .NET 10, Blazor WebAssembly, EF Core 10.0.12, Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3, IndexedDB, Playwright 1.62.0, xUnit 2.9.3, Node 24, GitHub Actions/Render/Vercel existentes. No actualizar dependencias del producto.

**Spec:** [2026-10-06-safe-outfit-wear-design.md](../specs/2026-10-06-safe-outfit-wear-design.md), aprobada por David con «si» después de elegir protección completa. Este plan está pendiente de revisión y elección de ejecución.

## Global Constraints

- «Me lo he puesto hoy» en Mis outfits y en las propuestas de Hoy.
- Confirmación con fotos para excluir piezas no utilizadas, deduplicación por prenda/día, cálculo de coste por uso, funcionamiento offline y Deshacer que conserve los usos anteriores.
- Añadir `SyncOperationKind.UndoWear = 3`, manteniendo `Upsert = 0`, `Delete = 1` y `Restore = 2`. Solo se admite con `SyncEntityKind.Wear`.
- El payload nuevo es `WearUndoSnapshot(ItemId, Date, OriginalOperationId)`.
- La identidad sigue siendo `ItemId|yyyy-MM-dd`.
- `OriginalOperationId` es obligatorio y no vacío.
- La solicitud lleva su propio `OperationId`, estable en todos los reintentos.
- Ninguna ruta de revisión o reenvío convierte UndoWear en Delete.
- El resultado aceptado se publica en el pull como un cambio Wear Delete con un WearSnapshot ordinario y su versión real.
- No cambiar RLS, grants, credenciales, Supabase Auth ni Storage.
- Las garantías se probarán sobre PostgreSQL real desechable, no únicamente con SQLite o mocks.
- La escritura local es conjunta, pero no se promete una entidad ni una decisión remota indivisible de outfit.
- No introducir calendario, IA/OCR, historial independiente de outfits ni modificar prendas, fotografías u outfits al registrar usos. Undo transitorio en el modal; outbox duradera.
- Conservar Fácil/Tonal/Contraste, base, prendas sin marcar y abrigo vacío. Conservar cambios nativos ajenos y no utilizar inventario/credenciales reales para pruebas.
- No fusionar ni publicar antes de las verificaciones y autorización de publicación. La API debe actualizarse/verificarse antes de publicar el cliente.

## Review Focus

1. Rechazo del alta + descarte en otra pestaña: nunca rehabilitar autorización para borrar el uso ganador. Pruebas en tareas 1, 3 y 5.
2. Recibo perdido o envío dividido antes de UndoWear: mantener IDs/referencia, sin asumir que la cola demuestra que nunca se envió. Pruebas en tareas 2, 3 y 5.
3. Cambio de parámetros, logout o resultado de sincronización mientras IndexedDB está escribiendo: no perder resultado guardado ni mostrarlo en otro dispositivo. Pruebas en tareas 3 y 4.
4. Dos prendas deshechas y una protegida por un cambio remoto: informar del resultado parcial, no afirmar éxito completo. Pruebas en tareas 1, 4 y 5.
5. Rollback o despliegue con API antigua: rechazo seguro, cola/estado conservados y sin fallback Delete. Pruebas en tareas 3 y 5.

## Archivos y punto de partida

Trabajar en la copia aislada existente `work/web-visual-wardrobe`, rama `design/layered-outfits-showcase`, HEAD documental `30d4628`. La candidata tiene diez archivos propios staged; no es un commit completo ni está lista para integrar. La suite anterior terminó 748/748, pero carece de las garantías nuevas. Leer también `artifacts/outfit-wear-final/review.md`.

Responsabilidades:

- Contrato: `src/Wardrobe.Contracts/SyncContracts.cs` y nuevo `WearUndoSnapshot.cs`.
- Validación/escritura autoritativa: `SyncApplicationService.cs`, nuevo parcial `SyncApplicationService.WearUndo.cs`, `GarmentSyncValidation.cs`, nuevo `SyncWriteContentionException.cs`; respuesta transitoria en `Endpoints/ApiEndpointSupport.cs`.
- Proyección: nuevo `src/Wardrobe.Web/Offline/WearOperationPayload.cs`, `LocalWardrobeState.cs` y estado/revisión Wear.
- Resultados de sincronización: `WebSyncClient.cs` y `PwaWardrobeState.cs`; sin alterar firmas públicas ya utilizadas innecesariamente.
- Interacción: `OutfitWearAction.razor`, `OutfitEditor.razor`, `OutfitDetailsModal.razor`, `TodayOutfitModal.razor`, `TodayDashboard.razor(.cs)`, `Pages/Outfits.razor`, `GarmentChangeReview.razor`, CSS existente.
- Pruebas: contratos/API/web existentes; nuevo proyecto PostgreSQL separado de la solución principal y job CI obligatorio. Fixtures siempre sintéticas.
- Publicación: marcador de capacidad en `/health` y barrera comprobable de Vercel; no ejecutar despliegues durante la implementación.

Antes de cada commit, comprobar la lista staged y excluir los tres archivos `src/Wardrobe.App/WardrobeDashboard.*`, los dos archivos de smoke modificados y sus notas/fichero nuevo ajenos. Para commits parciales usar `git commit --only -- <lista exacta>` con archivos nuevos previamente añadidos; no incluir el resto de la candidata por accidente. No stash/reset/limpieza de trabajo ajeno.

---

### Task 1: Protocolo y Deshacer condicionado en la API

**Files:** Create `src/Wardrobe.Contracts/WearUndoSnapshot.cs`, `src/Wardrobe.Api/Application/SyncApplicationService.WearUndo.cs`, `src/Wardrobe.Api/Application/SyncWriteContentionException.cs`, `tests/Wardrobe.Api.Tests/WearUndoSyncTests.cs`. Modify `SyncContracts.cs`, `SyncApplicationService.cs`, `GarmentSyncValidation.cs`, `src/Wardrobe.Api/Endpoints/ApiEndpointSupport.cs`, `src/Wardrobe.Api/Program.cs`, `tests/Wardrobe.Contracts.Tests/SyncContractTests.cs`. Reuse `tests/Wardrobe.Api.Tests/Fakes/GarmentSyncHarness.cs` y fixtures existentes.

**Interfaces:** Produce `public sealed record WearUndoSnapshot(string ItemId, DateOnly Date, Guid OriginalOperationId)` y enum UndoWear=3. Produce `GarmentSyncValidation.ValidateWearUndoIdentity(SyncOperation operation, WearUndoSnapshot undo): void`; parcial privado `ApplyWearUndoAsync(Guid ownerId, Guid deviceId, SyncOperation operation, CancellationToken ct): Task<SyncOperationReceipt>`. `PushAsync`/`PullAsync` conservan sus firmas.

- [ ] Escribir `WearUndoSyncTests`: alta aceptada → undo aplicado; replay mismo ID sin segunda revisión; B elimina/recrea y A deshace con timestamp posterior → `Rejected/undo_target_changed`; alta rechazada → `Rejected/undo_source_not_accepted`; fuente inexistente/de otro propietario/otra entidad o identidad inválida; prenda lavada/eliminada después del alta no impide deshacer un uso propio todavía vigente; lote con una pieza cambiada preserva esa pieza. Añadir caso Upsert → UndoWear → Upsert de la misma entidad dentro del mismo push para detectar estado tracked obsoleto.

Test central antes de crear el enum/tipo (payload anónimo y `(SyncOperationKind)3` permiten RED de comportamiento sin error de compilación):

```csharp
var first = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([source]), default));
var undone = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([undo]), default));
Assert.Equal(SyncApplyStatus.Applied, undone.Status);
Assert.True(h.Db.EntityStates.Single(e => e.EntityKind == SyncEntityKind.Wear).IsDeleted);
Assert.Equal(SyncOperationKind.Delete, (await h.Service.PullAsync(h.OwnerId, first.ServerRevision, default)).Changes.Single().Kind);
```

`source` es Upsert de W001|2026-10-06 después de sembrar su prenda; `undo` usa kind=3 y `{ itemId="W001", date="2026-10-06", originalOperationId=source.OperationId }`. Todos los IDs y fechas esperados se derivan de esa fixture, no de la lógica productiva.

- [ ] Ejecutar `dotnet test tests/Wardrobe.Api.Tests -c Release --filter FullyQualifiedName~WearUndoSyncTests --logger trx --results-directory artifacts/safe-outfit-wear/task1-red`. Esperado: falla el caso aplicado porque la API actual devuelve `invalid_operation`; conservar evidencia RED.
- [ ] Implementar tipos/validación; convertir la clase existente a partial sin mover el flujo ordinario. Encauzar UndoWear después de validar identidad y antes de validación Wear ordinaria/LWW. Fuente: SyncOperations Applied, Upsert, mismo OwnerId/EntityId; revisión aceptada coherente; estado activo con Version y LastServerRevision exactamente de esa fuente. Usar UPDATE condicionado por OwnerId, EntityKind, EntityId, Version, LastServerRevision e IsDeleted=false dentro de la transacción serializable; cero filas produce rechazo, nunca LWW. Recargar la entidad tracked después del UPDATE antes de procesar la siguiente operación del lote. Guardar intención UndoWear en SyncOperations, pero revisión/payload efectivos Delete/WearSnapshot para pull. Códigos: `undo_source_not_accepted`, `undo_target_changed`, `invalid_payload`, `invalid_operation`; sin revelar datos de otro propietario.
- [ ] Añadir `SyncWriteContentionException` y respuesta HTTP 503 `sync_write_contention`. Clasificar únicamente fallos reconocidos de concurrencia, incluidos PostgreSQL 40001/40P01 y colisión del PK de SyncRevisions; no ocultar otras violaciones de unicidad como contención. Rollback del intento completo antes de devolver error, sin recibos de éxito. Sin reintento automático del servicio en esta tarea: el cliente conserva la cola y reintenta explícitamente los mismos IDs desde nueva petición/contexto. Mantener idempotencia existente.
- [ ] En `/health`, conservar `status="ok"` y añadir `wearUndoProtocol=1` como marcador público de capacidad, sin datos privados. Añadir tests de serialización con valores 0/1/2/3 y OriginalOperationId intacto; payload pull deserializable como WearSnapshot antiguo.
- [ ] Ejecutar todos los tests API y contratos: `dotnet test tests/Wardrobe.Api.Tests -c Release` y `dotnet test tests/Wardrobe.Contracts.Tests -c Release`. Esperado: cero fallos; guardar resultados. Commit únicamente archivos de esta tarea: `feat: guard wear undo by accepted source operation`.

### Task 2: Concurrencia PostgreSQL real y gate CI

**Files:** Create `tests/Wardrobe.Postgres.Tests/Wardrobe.Postgres.Tests.csproj`, `PostgresUndoFixture.cs`, `WearUndoConcurrencyTests.cs`, `.github/workflows/verify-wear-undo-postgres.yml`. No añadir ese proyecto a Wardrobe.sln: se ejecuta explícitamente y falla si falta su entorno, no queda omitido silenciosamente en suites locales. Reuse API/contratos y dependencias existentes.

**Interfaces:** Fixture `CreateAsync(): Task<PostgresUndoFixture>`, `CreateContext(): WardrobeDbContext`, `CreateService(WardrobeDbContext db): SyncApplicationService`, propiedades `OwnerId`, `DeviceA`, `DeviceB`; cleanup IAsyncDisposable. Consume `WARDROBE_TEST_POSTGRES` solo para PostgreSQL loopback desechable. Produce TRX de pruebas reales y job `verify-wear-undo-postgres`.

- [ ] Escribir tests `ConcurrentRemoteRecreateCannotBeOverwrittenByStaleUndo`, `AbortedPushReturnsNoSuccessfulReceiptOrPartialRevision`, `SameUndoReplayedAfterLostResponseHasOneEffect` y `TwoDifferentUndosForSameSourceDoNotDeleteLaterWear`. Usar conexiones/contextos independientes y un DbCommandInterceptor de prueba que pause justo antes del UPDATE condicionado. B confirma su cambio mientras A está detenido; al soltar A, aceptar rechazo condicionado o contención transitoria, nunca borrado del uso de B. Reintentar A con los mismos IDs desde contexto nuevo y comprobar rechazo estable. No añadir hooks exclusivos de pruebas a clases productivas.

Assertions independientes del resultado del servicio, después de que B confirme su alta literal en versión 3:

```csharp
await Assert.ThrowsAsync<SyncWriteContentionException>(() => pausedUndo);
await using var check = fixture.CreateContext();
var current = await check.EntityStates.SingleAsync(e => e.EntityKind == SyncEntityKind.Wear && e.EntityId == "W001|2026-10-06");
Assert.False(current.IsDeleted);
Assert.Equal(3, current.Version);
Assert.False(await check.SyncOperations.AnyAsync(o => o.OperationId == undo.OperationId));
```

`pausedUndo` es la Task de A soltada después del commit de B; la pausa no puede mantener un row lock que impida completar B. El replay fresco debe devolver `Rejected/undo_target_changed`, manteniendo esa versión 3.
- [ ] Crear el proyecto net10.0 con Microsoft.NET.Test.Sdk 17.14.1, xUnit 2.9.3 y runner 3.1.4, referencias a API/Contracts; Npgsql/EF proceden de la referencia existente. Fixture valida host localhost/127.0.0.1/::1, crea y elimina solo su base `wardrobe_undo_test_<Guid:N>` con identificador validado/citado; EnsureCreated únicamente allí. Rechazar conexiones externas antes de cualquier CREATE/DROP. No imprimir connection strings ni usar variables/secrets de producción.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Postgres.Tests -c Release --logger trx --results-directory artifacts/safe-outfit-wear/postgres` contra PostgreSQL desechable. Si no hay daemon local, no instalar/iniciar software ni contar éxito: ejecutar el job CI de la rama cuando David autorice subirla para verificación. La ejecución queda pendiente hasta obtener evidencia real. Probar RED reproduciendo la variante Delete ordinaria anterior en fixture controlada y después GREEN con UndoWear condicionado.
- [ ] Job ubuntu-latest con setup-dotnet 10.0.x y servicio PostgreSQL oficial fijado a `postgres:17@sha256:ae69c452f483507a6b99fb654cf93aad7fe156ffd2c56247707eef4e36d3c12b` (manifest comprobado en Docker Hub el 2026-10-06); puerto 5432, usuario/password/base solo sintéticos y health pg_isready. No packages/dependencias de Supabase adicionales. Eventos pull_request/main, push en main **y design/layered-outfits-showcase**, y workflow_dispatch; contents:read, timeout 15 min, TRX always. El push de la rama aislada permite verificar el workflow nuevo antes de fusionarlo, sin depender de un dispatch aún no registrado en main. Verificar que el digest sigue disponible antes de usarlo; no sustituirlo silenciosamente por un tag flotante.
- [ ] Confirmar tests PostgreSQL ejecutados, sin skips, rollback íntegro y copia de TRX. Commit archivos de pruebas/CI: `test: verify wear undo against concurrent PostgreSQL writers`. No push ni cambio de protección de rama implícito.

### Task 3: Outbox, proyección y revisión seguras sin conexión

**Files:** Create `src/Wardrobe.Web/Offline/WearOperationPayload.cs`, `tests/Wardrobe.Web.Tests/WearUndoOfflineTests.cs`. Modify `LocalWardrobeState.cs`, `PwaWardrobeState.OutfitWear.cs`, `PwaWardrobeState.Reviews.cs`, `PwaWardrobeState.cs`, `src/Wardrobe.Web/Sync/WebSyncClient.cs`, `OutfitWearTests.cs`, `WebSyncClientTests.cs`, `LocalChangeReviewTests.cs`. No cambiar esquema IndexedDB.

**Interfaces:** `WearOperationPayload.Read(SyncOperationKind kind, string entityId, string payloadJson, long version): WearSnapshot` proyecta UndoWear como tombstone y valida su referencia; el wire sigue siendo WearUndoSnapshot. Sustituir `OutfitWearChange` por `(string ItemId, Guid OperationId, Guid UndoOperationId)`; mantener `OutfitWearResult(Guid DeviceId, DateOnly Date, IReadOnlyList<OutfitWearChange> Changes, int AlreadyRecorded)`. Conservar `RecordOutfitWearTodayAsync` y `UndoOutfitWearAsync` con firmas actuales. Produce `WebSyncResult(SyncStatus Status, IReadOnlyList<SyncOperationReceipt> Receipts)` y `WebSyncClient.SynchronizeWithReceiptsAsync(CancellationToken): Task<WebSyncResult>`; `SynchronizeAsync` conserva API anterior. Produce evento `PwaWardrobeState.Changed` y `GetOutfitWearUndoStatus(OutfitWearResult): OutfitWearUndoStatus`; tipos `WearUndoPhase { Pending, Confirmed, NeedsReview, Unknown }` y `OutfitWearUndoStatus(WearUndoPhase Phase, int ConfirmedCount, IReadOnlyList<string> PreservedItemIds)` para tarea 4.

- [ ] Escribir casos de state/outbox: altas y undos antes de red, replay con mismos UndoOperationId, dos outfits/prenda compartida, uso individual anterior conservado, reloj retrocedido/medianoche, fallos/CAS/cancelación sin proyección parcial. Verificar que todos los undos usan kind=3, referencia exacta y fechas originales, nunca Kind.Delete. Caso rechazo alta → descartar revisión → undo: no inferir propiedad por versión; conservar fuente y dejar decidir al servidor. Pruebas de rechazo de API antigua y de reenvío/descartado sin cambio de intención; dos pestañas CAS sin doble uso.

Caso mínimo: fixture con W001 ya usada y W002 añadida por la acción; tras llamar a UndoOutfitWearAsync:

```csharp
var undo = Assert.Single((await store.ReadAsync(default)).Outbox.Where(o => o.Kind == SyncOperationKind.UndoWear));
var payload = JsonSerializer.Deserialize<WearUndoSnapshot>(undo.PayloadJson)!;
Assert.Equal("W002", payload.ItemId);
Assert.Equal(new DateOnly(2026, 10, 6), payload.Date);
Assert.Equal(originalW002OperationId, payload.OriginalOperationId);
Assert.Equal("W001", Assert.Single((await store.ReadAsync(default)).WearHistory).ItemId);
```

`originalW002OperationId` es el ID literal de la operación Upsert sembrada/capturada como entrada a Undo, no una versión calculada.
- [ ] Ejecutar tests dirigidos antes del cambio. Esperado RED contra la candidata, que usa Delete y versión estimada. Conservar las validaciones de alta existentes y reemplazar assertions que esperaban borrados ordinarios por la intención aprobada.
- [ ] Emitir un UndoOperationId por uso nuevo al capturar la acción, estable entre reintentos y doble llamada. Quitar ExpectedSynchronizedVersion/inferencias. Guardar todas las solicitudes y bases en un CAS; mantener alta pendiente delante del undo por orden temporal monotónico por entidad. Evitar duplicar solicitudes cuyo ID esté en outbox/review o haya sido observado como recibido; no ocultar un uso remoto posterior al repetir una solicitud aceptada.
- [ ] Integrar decodificador en proyección/revisión/ausencia autoritativa. Rechazo siempre conserva/restaura estado remoto. En `ResendReviewAsync`, UndoWear conserva OriginalOperationId y kind=3 con nuevo ID de solicitud solo ante reenvío explícito; disponibilidad actual no impide una eliminación segura. No usar reglas de validación de alta para esta rama ni fallback Delete.
- [ ] Devolver receipts al Pwa state únicamente tras aplicar duraderamente el resultado local. Confirmed exige recibo positivo de los UndoOperationId observados y ausencia del uso correspondiente en la copia autoritativa; ausencia de outbox/review por sí sola no acredita éxito. Revisiones/reaparición remota producen NeedsReview/PreservedItemIds; operaciones pendientes producen Pending; cambio de dispositivo/logout o evidencia insuficiente produce Unknown. Recibos observados son transitorios, no un nuevo historial. Notificar Changed al actualizar estado, limpiar evidencia al cambiar identidad; conservar cola cuando push/pull/almacenamiento falla.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests -c Release --filter 'FullyQualifiedName~WearUndoOfflineTests|FullyQualifiedName~OutfitWearTests|FullyQualifiedName~GarmentWearTests|FullyQualifiedName~WebSyncClientTests|FullyQualifiedName~LocalChangeReviewTests'`. Esperado: cero fallos y no regresión individual. Commit archivos de tarea y candidata state/tests propios: `feat: queue source-bound wear undo without unsafe fallback`.

### Task 4: Confirmación visual, bloqueo y resultados honestos

**Files:** Modify componentes/editor/modal/Hoy/Outfits/CSS propios ya staged; `GarmentChangeReview.razor`, `tests/Wardrobe.Web.Tests/PublishedOutfitWearTests.cs`. Create `tests/Wardrobe.Web.Tests/PublishedWearUndoInteractionTests.cs`. Reuse tareas 1/3 y PublishedPwaHost; helper de demora IndexedDB solo en tests.

**Interfaces:** Consume `OutfitWearResult`, `GetOutfitWearUndoStatus`, Changed y firmas tarea 3. Mantener AllowWearToday, OnWearChanged y OnBusyChanged existentes. `OutfitWearAction` posee resultado/IDs capturados; evento de sincronización solicita render mediante InvokeAsync y se desuscribe al Dispose.

- [ ] Escribir tests browser RED con escritura retrasada: marcar piezas, Confirmar y tratar de elegir/quitar/variar/guardar/cerrar. Todos esos controles/handlers deben estar bloqueados; tras liberar la escritura sigue visible su resultado y Undo. Forzar actualización de parámetros de fondo y logout para comprobar que no se descarta un resultado persistido ni se muestra en una identidad distinta. Capturar el defecto de generación y controles aún activos de la candidata antes de corregirlo.

```csharp
await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Cambiar pantalón", Exact = true })).ToBeDisabledAsync();
await Assertions.Expect(dialog.Locator("[data-change-selected]")).ToBeDisabledAsync();
await releaseWrite(); // Func<Task> de la fixture, solo test; libera la promesa de trySaveSnapshot.
await Assertions.Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Deshacer uso del outfit", Exact = true })).ToBeVisibleAsync();
```

La fixture abre Hoy con pantalón presente y al menos una pieza marcada para variar antes de confirmar; la demora se instala en el módulo JS real de almacenamiento de prueba, no en clases productivas.
- [ ] Añadir pruebas de casillas con nombre/modelo + ID y teclado/Escape; Cancel no escribe y devuelve foco. Estados: solicitud pendiente offline no afirma confirmación remota; recibo positivo confirma; tres piezas con un rechazo muestran las protegidas sin decir éxito completo. En revisión distinguir «Deshacer protegido»/«Volver a solicitar Deshacer» de registro ordinario y conservar la referencia original.
- [ ] Usar una única condición Busy = guardado de outfit o operación de uso para atributos disabled **y handlers** de elegir/quitar/variar/modo/ocasión/guardar/salir. Congelar contexto de confirmación; diferir cambios de parámetros mientras está ocupado y conservar el resultado de una escritura ya confirmada localmente. No usar generation mismatch para descartarlo silenciosamente. Después se puede adoptar el contexto nuevo dejando identificable el resultado anterior y su Undo original.
- [ ] Sustituir mensaje final prematuro por «Solicitud de Deshacer guardada. Pendiente de sincronización». Confirmed: «Uso del outfit deshecho y sincronizado»; NeedsReview: listar prendas conservadas; Unknown: «No se pudo confirmar Deshacer; revisa la sincronización». No pedir red para registrar/encolar offline. Corregir singular/plural y nombre accesible de casillas; fotos solo studio. Mostrar referencias comprensibles, sin IDs de operaciones internos.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests -c Release --filter 'FullyQualifiedName~PublishedWearUndoInteractionTests|FullyQualifiedName~OutfitWear|FullyQualifiedName~InformationAndOutfitTabs|FullyQualifiedName~HoyIdeasOpenExactEditor'`. Verificar screenshots 320x640, 390x844, 1280x900 y texto 200%, sin overflow, errores de consola ni foco perdido. Usar Playwright del proyecto si agent-browser sigue ausente; no instalarlo automáticamente. Commit exactamente archivos UI/test propios: `feat: present safe outfit wear confirmation and undo status`.

### Task 5: Recorrido completo y orden seguro de publicación

**Files:** Create `tests/Wardrobe.Web.Tests/PublishedWearUndoSyncTests.cs`, `deploy/vercel/wait-for-api.mjs`, `deploy/vercel/wait-for-api.test.mjs`. Modify `.github/workflows/vercel-deploy.yml`, `deploy/vercel/README.md`. Informe final en `artifacts/safe-outfit-wear/final-review.md` (ignorado), no plan nuevo.

**Interfaces:** Export `waitForWearUndoApi(apiOrigin, { fetchImpl, sleepImpl, maxAttempts, delayMs, requestTimeoutMs }): Promise<void>`; valores CLI 60 intentos, 10000 ms de demora y 10000 ms timeout/petición. Solo HTTPS origin validado como en createBuildOutputConfig. Leer `/health`, status ok y wearUndoProtocol===1; sin cookies/auth/referrer ni datos del armario. Polling únicamente en el proceso CI, no bloquear la comunicación del agente durante minutos.

- [ ] Escribir end-to-end publicado con API real sintética: offline alta/undo/recarga/reconexión; mismo ID tras respuesta perdida; B recrea uso y A pulsa undo con copia vieja; rechazo/descarte/undo antiguo; tres prendas y una protegida; API antigua rechaza kind3, conserva estado y no recibe Delete alternativo. Assert estado servidor y copia local, no solo texto visible.

En la fixture de dos dispositivos, confirmar B en W001 y reconectar A: el pull final debe contener W001 activo y la revisión local del Undo rechazado con `undo_target_changed`. Para el gate, prueba mínima sin red:

```javascript
await assert.rejects(waitForWearUndoApi('https://api.example.test', {
  fetchImpl: async () => new Response('{"status":"ok"}', { status: 200 }),
  sleepImpl: async () => {}, maxAttempts: 2, delayMs: 0, requestTimeoutMs: 1000
}));
```

Otra prueba suministra `{"status":"ok","wearUndoProtocol":1}` y espera resolución, no rechazo. La CLI exige ese mismo marcador antes de cualquier deploy.
- [ ] Ejecutar RED contra el camino inseguro anterior o fixture de protocolo antiguo; después GREEN con tareas 1–4, sin sustituir la API real por mocks en los casos de sincronización. Añadir tests Node del gate: marcador ausente/HTTP error/timeout impiden publicar; marcador=1 permite; origen inválido se rechaza; máximo agotado da exit no cero. Tests usan fetch/sleep controlados, no espera real.
- [ ] Integrar gate antes de Link/Deploy en workflow Vercel. Servir capacidad no es prueba suficiente por sí sola: gate solo ordena releases que ya pasaron tests/revisión. Rechazo/timeout conserva despliegue frontend anterior; no eludir gate ni cambiar tokens/proyectos/dominos. Documentar necesidad de backend Render listo antes de frontend y rollback seguro. No ejecutar publicación en esta tarea.
- [ ] Ejecutar build Release y suite completa actuales: `dotnet build Wardrobe.sln -c Release -m:1`; `dotnet test Wardrobe.sln -c Release --no-build --logger trx --results-directory artifacts/safe-outfit-wear/final -- RunConfiguration.TestSessionTimeout=2700000`. Ejecutar proyecto PostgreSQL explícito (tarea 2), `node --test deploy/vercel/build.test.mjs deploy/vercel/wait-for-api.test.mjs`, today-browser tests, tres node --check y smoke nativo estándar `--style-check` solo sintético. Parsear TRX; resultado PG obligatorio, sin presentar omisión como éxito. No repetir una suite ya idéntica e íntegra solo por cercanía del presupuesto.
- [ ] Revisión final independiente del conjunto contra esta spec y tres Important/Minor anteriores; corregir cada hallazgo probado con RED→GREEN y verificar matriz después de cambios. El cierre de una nueva revisión no autoriza más agentes ni publicación. Registrar también asuntos que el revisor dejó fuera y límites de prueba (iPhone/lector de pantalla físico, producción privada).
- [ ] Comprobar ausencia de cambios ajenos staged, documentación consistente y commits propios. Commit tests/gate/docs de tarea: `test: verify safe wear undo flow and gate frontend publication`. Entregar SHA, resultados reales y limitaciones; solicitar autorización de integración/publicación si sigue faltando. Mantener worktree/rama con trabajo nativo ajeno: no archivar/eliminar.

## Handoff y puertas

Autorrevisión: cobertura de spec y cinco Review Focus distribuida en tareas 1–5; firmas productoras/consumidoras consistentes; pasos con pruebas/valores concretos. No hay migración, dependencia del producto, instalación local ni permiso de publicación implícitos. Los bloques de código son assertions de pruebas, no cuerpos productivos.

Recomiendo ejecución **nativa**: cinco tareas dependientes comparten contratos y fixtures; un único implementador evita cruces, con una revisión independiente final y pruebas PostgreSQL obligatorias. Alternativa: subagentes por tarea con revisor después de cada una, más coste de contexto.

La aprobación de este plan y método permite ejecutar tareas y pruebas locales. Subir rama para CI si no hay PostgreSQL local exige confirmación explícita, sin crear PR ni desplegar por esa subida. Fusionar/publicar exige autorización aparte y evidencia de API/gate. No existe autorización nueva para secretos, RLS, credenciales, instalación de software o mutaciones de la base privada.
