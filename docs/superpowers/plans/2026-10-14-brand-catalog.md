# Catálogo de marcas — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking. Método preservado: ejecución nativa en esta sesión.

**Goal:** Seleccionar marcas únicas con autocompletado en web y escritorio, conservando inventario y sincronización offline.

**Architecture:** Reglas puras compartidas en Domain, contratos aditivos y catálogo privado sincronizado por propietario. Conservar Brand como respaldo para clientes antiguos y añadir BrandId; migración revisable e idempotente, sin asignaciones automáticas por similitud.

**Tech Stack:** .NET 10, C#, Blazor WebAssembly, WPF, SQLite, IndexedDB, EF Core/PostgreSQL, xUnit/VSTest y Playwright. Sin dependencias nuevas.

**Spec:** `docs/superpowers/specs/2026-10-14-brand-catalog-design.md`

## Global Constraints

- Marca sigue siendo opcional; no convertir una búsqueda sin resolver en texto libre guardado.
- Catálogo inicial: Zara, Massimo Dutti, Scalpers, El Ganso, Nike, Adidas, Dockers e iets frans.
- Alias explícito: Scalpers Co. → Scalpers. No quitar sufijos ni palabras arbitrariamente.
- Resultados exactos, prefijos, parciales; uso previo y nombre desempatan; máximo seis resultados.
- Sugerencias tipográficas requieren confirmación. Objetivos táctiles de 44 px.
- Conservar Brand y añadir BrandId opcional; no renumerar discriminantes de sincronización.
- No cambiar fotos, usos, outfits, disponibilidad, lavado ni precios durante la migración.
- No borrar IndexedDB, reemparejar ni reinstalar para conservar el armario.
- Antes de migrar datos reales: copia recuperable e informe; ambiguos quedan sin fusionar.
- Foto adaptable de Información ya implementada en `eff6d14`; conservarla y sus regresiones.

## Review Focus

- Marca con búsqueda vacía, espacios o solo puntuación: no crear entradas vacías (tarea 1).
- Un cliente viejo guarda una talla con BrandId omitido: preservar marca; quitarla explícitamente en cliente nuevo sí funciona (tarea 2).
- Dos dispositivos crean la misma marca offline: converger sin perder prendas ni atascar la cola (tareas 3 y 4).
- Actualizar con cursor ya avanzado: descargar marcas sin saltarse cambios de prendas (tarea 4).
- Renombrar mientras otra pestaña edita una prenda: mostrar el nuevo nombre sin sobrescribir la talla pendiente (tareas 5 y 7).

## Task 1: Reglas y catálogo inicial

**Files:** Crear `src/Wardrobe.Domain/Brands/BrandDefinition.cs`, `BrandCatalog.cs`, `BrandSearch.cs`; prueba `tests/Wardrobe.Domain.Tests/BrandCatalogTests.cs`.

**Interfaces:** `BrandDefinition(Guid Id, string DisplayName, IReadOnlyList<string> Aliases)`; `BrandCatalog.NormalizeKey(string? value): string`; `BrandCatalog.Seeds: IReadOnlyList<BrandDefinition>`; `BrandCatalog.ResolveExact(string? value, IReadOnlyList<BrandDefinition> brands): BrandDefinition?`; `BrandSearch.Find(string query, IReadOnlyList<BrandDefinition> brands, IReadOnlyDictionary<Guid,int> usage): IReadOnlyList<BrandDefinition>`; `BrandSearch.Suggest(string query, IReadOnlyList<BrandDefinition> brands): IReadOnlyList<BrandDefinition>`.

- [ ] Escribir `BrandCatalogTests`: `Assert.Equal("scalpers", NormalizeKey(" SCALPERS. "));` y alias explícito devuelve la misma identidad que Scalpers; sin marca y solo puntuación no resuelven nada. Fijar GUID literales de semillas, no generar GUID al iniciar.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~BrandCatalogTests"`; confirmar fallo por comportamiento ausente.
- [ ] Implementar normalización Unicode FormKC, comparación invariant, conservar letras/dígitos. No transliterar ni eliminar sufijos. Orden por exactitud (0/1/2), uso descendente, nombre ordinal ignorando caso; `Take(6)`.
- [ ] Probar `Scaplers` como sugerencia no exacta. Distancia Damerau-Levenshtein: mínimo cuatro caracteres, máximo una edición para 4–7 y dos para 8 o más; ordenar por distancia y devolver máximo tres. No sugerir si ya existe exacta.
- [ ] Añadir prueba de dos nombres distintos que comparten prefijo, y de alias usados en búsqueda; ejecutar el mismo filtro y confirmar todos pasan.
- [ ] Commit `feat: add shared brand catalog and search rules`.

## Task 2: Contratos aditivos y capacidad

**Files:** Crear `src/Wardrobe.Contracts/BrandContracts.cs`; modificar `CatalogContracts.cs`, `SyncContracts.cs`, `LaundryContracts.cs`, `src/Wardrobe.Domain/ClothingItem.cs`, `src/Wardrobe.Persistence/Sync/CatalogSnapshotMapper.cs`, `src/Wardrobe.Web/State/WebCatalogMapper.cs`; prueba `tests/Wardrobe.Contracts.Tests/BrandContractTests.cs`.

**Interfaces:** `BrandSnapshot(Guid Id, string DisplayName, string NormalizedKey, IReadOnlyList<string> Aliases, long Version, Guid? MergedIntoId = null)`; `BrandCatalogSnapshot(long Revision, IReadOnlyList<BrandSnapshot> Brands)`; `BrandWriteSnapshot(BrandSnapshot Brand, Guid? MergeTargetId = null)`; `BrandSelectionSnapshot(Guid? BrandId, string? DisplayName)`.

- [ ] Escribir tests de serialización antigua, referencia nueva, null explícito y campos omitidos; comprobar `BrandId` nuevo y `BrandSelectionProtocol` ausente no se confunden.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj -c Release --filter "FullyQualifiedName~BrandContractTests"`, observar fallo.
- [ ] Añadir a GarmentSnapshot parámetros finales `Guid? BrandId = null, int BrandSelectionProtocol = 0`; al modelo ClothingItem añadir BrandId opcional. Protocolo 1 significa selección explícita, incluido null; protocolo 0 significa payload antiguo. Mapear sin perder campos existentes.
- [ ] Añadir `SyncEntityKind.Brand = 5`, propiedad init `BrandCatalogProtocol` default 0 en SyncCapabilities y SyncPushRequest. Extender SyncOperationReceipt con `BrandSelectionSnapshot? BrandResolution = null` al final; contratos antiguos siguen deserializando.
- [ ] Ejecutar filtro más `FullyQualifiedName~SyncContractTests`; verificar discriminantes existentes y round-trip.
- [ ] Commit `feat: introduce compatible brand reference contracts`.

## Task 3: Servidor, unicidad y migración cloud

**Files:** Crear `src/Wardrobe.Api/Application/BrandCatalogService.cs`, `BrandMigrationService.cs`, `SyncApplicationService.Brands.cs`, `Endpoints/BrandEndpoints.cs`; modificar `Storage/Entities.cs`, `Storage/WardrobeDbContext.cs`, `Application/SyncApplicationService.cs`, `Endpoints/SyncEndpoints.cs`, `Program.cs`; añadir migración EF `AddBrandCatalog` y actualizar snapshot. Pruebas `tests/Wardrobe.Api.Tests/BrandSyncTests.cs` y `tests/Wardrobe.Postgres.Tests/BrandConcurrencyTests.cs`.

**Interfaces:** `BrandCatalogService.GetAsync(Guid ownerId, CancellationToken ct): Task<BrandCatalogSnapshot>`; `ResolveAsync(Guid ownerId, BrandSelectionSnapshot selection, CancellationToken ct): Task<BrandSelectionSnapshot>`; `BrandMigrationService.PreviewAsync(Guid ownerId, CancellationToken ct): Task<BrandMigrationReport>` y `ApplyAsync(Guid ownerId, Guid reportId, CancellationToken ct): Task<BrandMigrationReport>`. Definir informe en Contracts con Id, revisión origen, entradas (prenda, texto original, destino, resolución segura/pendiente) y ruta/identificador de respaldo.

- [ ] Escribir tests: alias exacto reutiliza, marca de otro propietario rechazada, clear explícito funciona, cliente antiguo editando talla conserva referencia. Test PostgreSQL: dos transacciones de creación devuelven un único destino canónico y ambas prendas sobreviven.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj -c Release --filter "FullyQualifiedName~BrandSyncTests"`; observar fallo antes de implementar.
- [ ] Añadir tablas Brands y BrandKeys: clave `(OwnerId, NormalizedKey)` única para nombres y alias; redirecciones no borradas. Crear semilla por propietario con GUID de tarea 1. Aplicar escrituras en transacción con operaciones y revisiones existentes; conflictos de escritura recuperables, no éxito parcial.
- [ ] Endpoint autenticado `GET /api/brands` y operaciones de marca en push protocolo 1. Pull `brandCatalogProtocol=1` incluye Brand; pull antiguo los filtra pero avanza el cursor global. Sin renumerar ni reinterpretar tipos previos.
- [ ] Normalizar payloads de prenda: validar propietario, resolver alias, conservar referencia con protocolo 0 si nombre no cambió y borrar solo por protocolo 1 explícito. Fusiones rechazan ciclos; actualizar nombres de compatibilidad con eventos/versiones, nunca modificar otros metadatos silenciosamente.
- [ ] Migración cloud solo por comando explícito autenticado: preview genera informe, apply exige revisión origen vigente y respaldo verificable. Idempotente; textos ambiguos no se fusionan. No ejecutar contra producción durante desarrollo.
- [ ] Ejecutar tests API y PostgreSQL con fixture temporal existente; si falta servidor temporal, documentar prueba pendiente y no afirmar concurrencia verificada.
- [ ] Commit `feat: add owner scoped brand synchronization and migration`.

## Task 4: Catálogo offline web y escritorio

**Files:** Crear `src/Wardrobe.Persistence/WardrobeStore.Brands.cs`, `src/Wardrobe.Web/Offline/LocalWardrobeState.Brands.cs`; modificar `WardrobeStore.cs`, `Sync/LocalSyncJournal.cs`, `src/Wardrobe.Web/Offline/LocalWardrobeState.cs`, `IndexedDbWardrobeStore.cs`, `src/Wardrobe.Web/Sync/IWardrobeApiClient.cs`, `HttpWardrobeApiClient.cs`, `WebSyncClient.cs`, `src/Wardrobe.DesktopSync/ICloudWardrobeClient.cs`, `CloudWardrobeClient.cs`, `DesktopSyncCoordinator.cs`, `RemoteChangeApplier.cs`. Reutilizar BrandMigrationReport de Contracts (tarea 3), sin crear un segundo tipo. Pruebas `tests/Wardrobe.Domain.Tests/DesktopBrandSyncTests.cs`, `tests/Wardrobe.Web.Tests/BrandOfflineSyncTests.cs`.

**Interfaces:** Añadir `GetBrandsAsync(CancellationToken ct): Task<BrandCatalogSnapshot>` a ambos clientes, con fallback de capacidad para servidor antiguo. `WardrobeStore.GetBrands(): IReadOnlyList<BrandSnapshot>`; `PrepareBrandMigration(): BrandMigrationReport`; `ApplyBrandMigration(Guid reportId): BrandMigrationReport`. LocalWardrobeState incorpora Brands por Guid, BrandCatalogRevision y BrandCatalogInitialized.

- [ ] Tests: estado JSON antiguo recibe colecciones vacías, catálogo completo se carga con cursor no cero sin alterar ese cursor, error de carga conserva outbox, cancelación no crea marca, recibo canónico remapea referencia y payloads pendientes.
- [ ] Ejecutar filtros `DesktopBrandSyncTests` y `BrandOfflineSyncTests` en sus proyectos antes de implementar, comprobar fallo.
- [ ] SQLite: columnas/tablas aditivas, backup con API BackupDatabase en copia validada y fuera de migración transaccional; informe persistido e idempotencia. IndexedDB usa snapshot CAS existente; guardar marca/prenda y operaciones dependientes atómicamente.
- [ ] Descargar catálogo completo antes del primer pull protocolo 1 sin avanzar cursor de prendas. Aplicar snapshots por versión, resolver redirecciones y conservar fallback Brand cuando falte entrada. BrandResolution actualiza referencias y operaciones dependientes mediante CAS/transacción sin perder operation ids.
- [ ] Servidor sin capacidad: mantener cambios guardados localmente y mostrar compatibilidad pendiente; no enviar operaciones Brand que no entiende.
- [ ] Repetir tests con nombre ambiguo, prenda eliminada y outbox previo; comprobar fotografías, historial, outfits y lavado intactos. Confirmar backup se puede abrir y conserva el estado anterior.
- [ ] Commit `feat: persist and reconcile brands across offline clients`.

## Task 5: Autocompletado web y gestión de marcas

**Files:** Crear `src/Wardrobe.Web/Components/BrandPicker.razor`, `BrandManagement.razor`, `State/BrandSelectionSession.cs`, `State/PwaWardrobeState.Brands.cs`; modificar `GarmentMetadataEditor.razor`, `State/GarmentEditorSession.cs`, `GarmentEditValues.cs`, `State/PwaWardrobeState.Garments.cs`, `Pages/Ajustes.razor`, `wwwroot/css/app.css`, `State/WebCatalogMapper.cs`, `Components/GarmentInformation.razor`, `Components/GarmentCompletionSummary.razor`, `Components/WardrobeUsageStatistics.razor`. Pruebas `tests/Wardrobe.Web.Tests/BrandSelectionTests.cs` y `PublishedBrandPickerTests.cs`.

**Interfaces:** `BrandSelectionSession.Open(GarmentSnapshot garment, IReadOnlyList<BrandSnapshot> brands): BrandSelectionSession`; propiedades `string SearchText`, `BrandSelectionSnapshot? Selected`, `bool HasUnresolvedSearch`; `Select(BrandSnapshot brand): void`, `Clear(): void`, `ConfirmNew(string displayName): void`; `Capture(): BrandSelectionSnapshot`. BrandPicker recibe sesión, catálogo, uso y EventCallback OnChanged; nunca muta datos persistidos. ConfirmNew prepara una identidad local, no la persiste.

- [ ] Escribir pruebas: sca muestra Scalpers, Scaplers solo sugiere, enter selecciona, Escape cierra, búsqueda sin resolver impide guardar, confirmar nueva se persiste al guardar, cancelar no crea marca. Usar test real navegador y IndexedDB, no solo mocks del selector.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --filter "FullyQualifiedName~BrandSelectionTests|FullyQualifiedName~PublishedBrandPickerTests"`, observar fallo.
- [ ] Sustituir input libre por combobox compacto (máximo seis resultados, 44 px). Mostrar opción sin marca y confirmación expresa antes de crear una posible variante. Reutilizar la sesión de descarte existente para nueva marca/búsqueda pendiente.
- [ ] Guardar marca y prenda en una única CAS; operaciones Brand primero. Crear `State/BrandDisplayResolver.cs` con `Resolve(GarmentSnapshot garment, IReadOnlyDictionary<Guid,BrandSnapshot> brands): GarmentSnapshot`, proyección para presentación que conserva BrandId y usa fallback si falta marca. Aplicar a las vistas de catálogo, detalle, fotos, outfits y estadísticas, no al Source de edición ni a comparaciones CAS. Contar marcas canónicas en estadísticas; talla y demás campos permanecen como antes.
- [ ] Gestión en Ajustes: lista de marcas usadas, renombrar/fusionar con destino y prendas afectadas, confirmación explícita, revisión de ambiguos. Renombrar conserva una sesión de prenda abierta; test de dos pestañas con talla pendiente.
- [ ] Repetir filtros y las regresiones existentes de edición, foto adaptable, error de almacenamiento y descarte.
- [ ] Commit `feat: add searchable canonical brands to web garment editing`.

## Task 6: Selector WPF y migración local revisable

**Files:** Crear `src/Wardrobe.App/Controls/BrandPicker.xaml`, `BrandPicker.xaml.cs`, `MainWindow.Brands.cs`; modificar `MainWindow.xaml`, `MainWindow.Editing.cs`, `GarmentSaveService.cs`, `MainWindow.Features.cs`; crear `tests/Wardrobe.Domain.Tests/DesktopBrandEditingTests.cs` y `tests/Wardrobe.App.Smoke/BrandChecks.cs`.

**Interfaces:** Control expone SelectedBrandId, SearchText, HasUnresolvedSearch y evento RoutedEvent BrandSelectionChanged. Consume reglas tarea 1 y persistencia tarea 4; GarmentSaveService guarda selección explícita en la transacción de marca/prenda.

- [ ] Tests para crear, seleccionar, limpiar y cancelar; guardar talla conserva marca actual; migración repetida no duplica. Smoke de teclado/foco en selector integrado.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --filter "FullyQualifiedName~DesktopBrandEditingTests"`, observar fallo.
- [ ] Sustituir BrandBox por el control; cambiar captura/relleno/borrador para guardar referencia. Búsqueda en memoria, sin I/O por pulsación y sin enumerar todas las fotos. Mismo orden, alias y sugerencias que web.
- [ ] Mostrar informe de migración y permitir aplicar seguros después del backup; ambiguos requieren selección. Ajustes permiten gestión equivalente de marcas. No cerrar la app ni reemplazar ejecutable si hay edición abierta.
- [ ] Ejecutar filtro, compilar WPF y smoke mediante la entrada actual del proyecto (inspeccionar runner antes de añadir BrandChecks). No cambiar filtros/versiones del resto de smoke.
- [ ] Commit `feat: add brand catalog selection and review to desktop`.

## Task 7: Verificación integral y entrega por fases

**Files:** Crear `docs/brand-catalog-upgrade.md`; extender los tests de tareas 3–6 y `tests/Wardrobe.Web.Tests/PublishedGarmentEditingTests.cs` si se descubre una regresión real.

- [ ] Test end-to-end: dos clientes parten de la misma copia, crean alias/nombre equivalentes offline, sincronizan y obtienen una marca canónica; ambas prendas, fotos y outfits permanecen. Renombrar se refleja en estadísticas y una edición de talla pendiente no se pierde.
- [ ] Ejecutar suites completas de Contracts, Domain, Api y Web; registrar nombres de cualquier fallo previo, sin ocultarlo ni mezclarlo con éxito. Ejecutar concurrencia PostgreSQL con base temporal, nunca productiva; test smoke WPF y build Release de ambas apps.
- [ ] Revisar diff completo: autorización por propietario, backup recuperable, cursores, CAS, versiones, redirecciones, clientes antiguos, accesibilidad móvil y transiciones de foto. No afirmar revisión independiente si no se dispone de revisor.
- [ ] Documentar actualización: servidor compatible primero, web después, escritorio cerrado y actualizado al final; rollback de UI conserva columnas/tablas y datos. Copia cloud verificada antes de apply real; preview y conteos de marcas seguros/ambiguos antes de confirmar fusiones.
- [ ] Commit y presentar resultados reales. Fusionar/publicar solo con autorización vigente; comprobar SHA de main y despliegue READY antes de decir publicado. No ejecutar fusiones ambiguas sin elección del usuario.

## Estado y revisión

Plan preparado para revisión. No se ha ejecutado ninguna migración ni cambiado el catálogo real. La rama contiene la foto adaptable verificada y los documentos de diseño/plan. Tras aprobación del plan, continuar de forma nativa con tarea 1.
