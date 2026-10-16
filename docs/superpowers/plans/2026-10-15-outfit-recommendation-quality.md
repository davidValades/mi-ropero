# Outfit Recommendation Quality Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Mejorar las seis áreas aprobadas sin IA: coherencia, variedad, rotación, calzado, preferencias y explicaciones.

**Architecture:** Ampliar el dominio compartido con evaluación tipada y búsqueda contextual; Hoy selecciona un grupo diverso sobre candidatas válidas. Añadir atributos opcionales y preferencias versionadas al almacenamiento/sync existente. Web y escritorio consumen el mismo motor; los clientes antiguos conservan su funcionamiento.

**Tech Stack:** .NET 10, C#, Blazor WebAssembly, WPF, EF Core, SQLite/PostgreSQL, IndexedDB, xUnit y Playwright existentes. Sin dependencias ni servicios nuevos.

**Spec:** `docs/superpowers/specs/2026-10-15-outfit-recommendation-quality-design.md` — aprobada por el usuario.

## Global Constraints

- Sin IA ni servicios nuevos. Prioridad de experiencia: web móvil; reglas y evaluación compartidas con escritorio, sin duplicar motores.
- Mantener la disponibilidad efectiva y la política selectiva de lavado actual.
- Otra combinación cambia solamente las partes seleccionadas y conserva Fácil, Tonal o Contraste.
- No reparar ni cambiar un outfit guardado sin intervención del usuario.
- Datos desconocidos no equivalen a incompatibilidad ni a una valoración positiva.
- Precio y marca no aumentan la calidad de una combinación.
- No modificar el inventario para rellenar atributos desconocidos sin confirmación.
- No publicar ni fusionar sin autorización. Los commits también requieren confirmación del usuario; no aplicar automáticamente la recomendación de commits frecuentes de la guía.
- No modificar los disparadores de GitHub Actions ni ejecutar por defecto la suite pesada de Windows. Pruebas PostgreSQL en base temporal, nunca producción.
- Trabajar en la copia aislada existente, conservando archivos ajenos y artefactos. No cambiar la instalación del escritorio ni cerrar la app durante desarrollo.

## Review Focus

1. Cliente antiguo edita una prenda: debe conservar atributos nuevos; prueba en tarea 2.
2. Cliente actualizado cuyo cursor ya saltó preferencias: debe recuperarlas sin saltarse cambios del catálogo; tarea 3.
3. Inventario con un solo zapato compatible: repetirlo no debe producir looks peores ni impedir todas las ideas; tarea 6.
4. Cambio rápido de prenda/ocasión durante búsqueda: un resultado antiguo no debe reemplazar el actual; tarea 7.
5. Sin historial, sin tiempo y sin gustos: debe seguir ofreciendo propuestas honestas, sin inventar información; tareas 4–6.

## Estructura y dependencias

Orden: 1 → 2 → 3 → 4 → 5 → 6 → 7 → 8. Cada tarea tiene ciclo rojo/verde y revisión propia. Los nombres nuevos siguientes son interfaces propuestas, no código ya existente. Mantener los archivos actuales salvo las extensiones enumeradas; extraer parciales por responsabilidad en lugar de ampliar indiscriminadamente los archivos grandes.

### Task 1: Atributos y evaluación conjunta en el dominio

**Files:** Crear `src/Wardrobe.Domain/OutfitStyleAttributes.cs`, `OutfitQualityEvaluation.cs`, `OutfitQualityEvaluator.cs`; modificar `ClothingItem.cs`, `OutfitStyleRules.cs`; crear `tests/Wardrobe.Domain.Tests/OutfitQualityEvaluatorTests.cs`.

**Interfaces:**
- `FootwearProfile`: Unknown=0, Training, Urban, Minimalist, DressShoe, Loafer, Boot, Sandal.
- `GarmentPattern`: Unknown=0, Solid, Stripes, Checks, Print, Other. `PatternPresence`: Unknown=0, Subtle, Bold. `GarmentFitProfile`: Unknown=0, Fitted, Regular, Relaxed, Oversized.
- `OutfitStyleAttributes(FootwearProfile Footwear, GarmentPattern Pattern, PatternPresence PatternPresence, GarmentFitProfile Fit)`, con `Unknown` estático. `ClothingItem.StyleAttributes` con ese valor inicial.
- `OutfitQualityContext(OutfitOccasion Occasion, PaletteIntent? Intent, string? ReferenceId)`.
- `RecommendationTier`: Compatible, NeedsReview, Incompatible. `RecommendationReason(string Code, IReadOnlyList<string> ItemIds, string Text)`.
- `OutfitQualityEvaluation(RecommendationTier Tier, IReadOnlyList<RecommendationReason> Reasons, IReadOnlyList<string> UnevaluatedDimensions)`.
- `OutfitQualityEvaluator.Evaluate(IReadOnlyCollection<ClothingItem> items, OutfitQualityContext context)` devuelve `OutfitQualityEvaluation`. No contiene meteorología ni referencia a Wardrobe.Today.

- [ ] Escribir `MinimalistFootwearFitsSmartCasualWithoutBrandInference`, `TrainingFootwearDoesNotWinSmartOccasion`, `UnknownAttributesRemainUnevaluated`, `BoldPatternsProduceAdviceNotManualSaveBan`, `ColorIntentIsNotOverriddenByStyleAdvice`, `SameAttributesProduceSameEvidenceRegardlessOfIds`.
  Aserciones: minimalista + chino SmartCasual compatible; entrenamiento no supera esa alternativa; Unknown incluye la dimensión sin evaluar; dos estampados marcados generan razón `pattern.competing`; marca/precio distintos no cambian evaluación; los modos respetan la tabla compartida actual. Las pruebas construyen prendas explícitamente, no deducen lo esperado con el evaluador.

  Aserciones representativas de las dos primeras particiones de datos:
  ```csharp
  Assert.Equal(RecommendationTier.Compatible, evaluation.Tier);
  Assert.Contains(unknownEvaluation.UnevaluatedDimensions, d => d == "pattern");
  Assert.Contains(patternEvaluation.Reasons, r => r.Code == "pattern.competing");
  ```
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --filter FullyQualifiedName~OutfitQualityEvaluatorTests`; observar fallos por ausencia de comportamiento.
- [ ] Implementar evaluación conjunta de estilo, color, base/capa y atributos conocidos. Prioridad: reglas existentes de elegibilidad/ocasión, armonía elegida y consejos suaves. Para material, usar solo composición explícita reconocida para describir textura; no convertirla en temperatura. No inferir corte desde marca/modelo.
- [ ] Repetir pruebas nuevas y existentes `OutfitProposalSearchTests`, `OutfitComposerTests`, `StyleReviewTests`. Revisar el diff con un revisor independiente.
- [ ] Registrar archivos y evidencia; no hacer commit sin autorización.

### Task 2: Persistir y sincronizar atributos sin romper clientes anteriores

**Files:** Modificar `src/Wardrobe.Contracts/CatalogContracts.cs`, `SyncContracts.cs`, `src/Wardrobe.Api/Application/SyncApplicationService.cs`, `GarmentStylePayload.cs`, `src/Wardrobe.Persistence/WardrobeStore.cs`, `src/Wardrobe.Persistence/Sync/CatalogSnapshotMapper.cs`, `src/Wardrobe.Web/State/WebCatalogMapper.cs`; crear parciales `WardrobeStore.StyleAttributes.cs` y `SyncApplicationService.StyleAttributes.cs`. Pruebas: `tests/Wardrobe.Contracts.Tests/RecommendationContractsTests.cs`, `tests/Wardrobe.Api.Tests/RecommendationAttributesSyncTests.cs`, `tests/Wardrobe.Domain.Tests/StyleAttributesStoreTests.cs`.

**Interfaces:** Añadir al final de `GarmentSnapshot` `OutfitStyleAttributes? StyleAttributes = null`; `SyncPushRequest.RecommendationProtocol { get; init; }`, valor inicial 0. Health/capabilities anuncian `recommendationProtocol=1`. Leer null como Unknown en el dominio, sin perder el texto Materials/Fit original.

- [ ] Pruebas RED de JSON anterior sin campo → Unknown; round-trip completo; enum inválido rechazado; writer protocolo 0 modifica talla sin borrar atributos; writer 1 puede limpiar un atributo a Unknown; migración SQLite repetible conserva fotos, usos y marcas.
  Nombres: `LegacyJsonReadsUnknownAttributes`, `LegacyMetadataEditPreservesCanonicalAttributes`, `ExplicitClearSetsUnknown`, `RepeatedLocalMigrationPreservesCatalog`. Pin del caso writer antiguo: `Assert.Equal(FootwearProfile.Minimalist, persisted.StyleAttributes.Footwear); Assert.Equal("41", persisted.Size);`.
- [ ] Ejecutar los tres proyectos de pruebas filtrados por sus nuevas clases y confirmar RED.
- [ ] Extender payload/columnas o JSON existente conservando patrones de cada store. En el servidor, protocolo 0 preserva atributos canónicos al aplicar metadata antigua; protocolo 1 expresa la edición explícita. Conflictos usan la versión actual, nunca el reloj local.
- [ ] Round-trip web → API → escritorio y vuelta mediante fixtures; repetir `GarmentMetadataSyncTests` y pruebas del catálogo. No leer ni migrar el inventario real.
- [ ] Revisión independiente y registro de evidencia antes de continuar.

### Task 3: Preferencias versionadas y sincronización privada

**Files:** Crear `src/Wardrobe.Domain/OutfitPreference.cs`, `src/Wardrobe.Contracts/OutfitPreferenceContracts.cs`, `src/Wardrobe.Api/Application/SyncApplicationService.OutfitPreferences.cs`, `src/Wardrobe.Api/Endpoints/OutfitPreferenceEndpoints.cs`, `src/Wardrobe.Api/Storage/OutfitPreferenceEntity.cs`, `src/Wardrobe.Persistence/WardrobeStore.OutfitPreferences.cs`; modificar `SyncContracts.cs`, `WardrobeDbContext.cs`, `Program.cs`, `SyncEndpoints.cs`, clientes HTTP, coordinadores y appliers existentes. Crear migración EF y pruebas `OutfitPreferenceSyncTests` en API, `OutfitPreferencePostgresTests` en PostgreSQL y `OutfitPreferenceStoreTests` en dominio.

**Interfaces:**
- `OutfitPreferenceValue`: Like=1, Dislike=2. `OutfitPreference(string Key, IReadOnlyList<string> ItemIds, OutfitPreferenceValue Value)` en dominio.
- `OutfitPreferenceKey.Create(IReadOnlyCollection<string> ids)`: IDs únicos ordenados ordinalmente, codificación con prefijos de longitud y SHA256. Rechazar vacío; `['a|b','c']` no equivale a `['a','b|c']`.
- `OutfitPreferenceSnapshot(string Key, IReadOnlyList<string> ItemIds, OutfitPreferenceValue? Value, bool IsDeleted, long Version)`; `OutfitPreferenceCatalogSnapshot(long Revision, IReadOnlyList<OutfitPreferenceSnapshot> Preferences)`.
- Añadir `SyncEntityKind.OutfitPreference=6`; no renumerar valores existentes. Upsert/Delete usan `SyncOperation` y `BaseVersion` existentes.
- Tabla con clave `(OwnerId, Key)`, payload y versión. No reutilizar la identidad global de otra entidad para claves que pueden coincidir entre propietarios.
- `GET /api/outfit-preferences` autenticado devuelve catálogo completo del propietario, incluidos tombstones, consistente con su revisión. Aplicar con versiones sin adelantar el cursor general del catálogo.
- Extender pull con `recommendationProtocol`: filtrar tipo 6 para protocolo 0, conservando el cursor de revisiones como ya hace Brand. Cliente nuevo hace bootstrap una vez antes de pull; así recupera reacciones que un cliente antiguo saltó. No marcar bootstrap completo antes del guardado local atómico.

- [ ] RED: firma independiente del orden, colisiones de separadores, dos propietarios con los mismos IDs, replay de OperationId, quitar/reintentar, cambio concurrente con BaseVersion obsoleta, preferencias de prendas retiradas/borradas y bootstrap tras cursor avanzado.
  Nombres: `PreferenceKeyIgnoresOrderButNotBoundaries`, `SameGarmentIdsRemainOwnerScoped`, `ReplayDoesNotResurrectRemovedPreference`, `StaleReactionRequiresConflictReview`, `UpgradeBootstrapRecoversSkippedPreferences`. Pin de identidad: `Assert.Equal(OutfitPreferenceKey.Create(["a","b"]), OutfitPreferenceKey.Create(["b","a"])); Assert.NotEqual(OutfitPreferenceKey.Create(["a|b","c"]), OutfitPreferenceKey.Create(["a","b|c"]));`.
- [ ] Ejecutar filtros `FullyQualifiedName~OutfitPreference` en contratos/API/dominio. Para concurrencia real, usar el arnés existente de `tests/Wardrobe.Postgres.Tests` con base temporal y su configuración documentada; nunca sustituirlo por producción ni inventar credenciales.
- [ ] Implementar servicio específico con propietario obtenido de la sesión, validación de pertenencia de las prendas al crear/reaccionar y lectura histórica segura tras borrado. Operaciones obsoletas se rechazan para revisión; no gana automáticamente el último reloj de cliente.
- [ ] Añadir bootstrap/capability a los clientes sin alterar las operaciones de lavado, marcas o fotos. API anterior → CompatibilityRequired; no eliminar outbox ni bloquear la consulta offline de recomendaciones.
- [ ] Verificar compatibilidad en ambos sentidos, concurrencia PostgreSQL y migración en bases temporales. Revisar esquema/aislamiento independientemente; registrar evidencia.

### Task 4: Estado offline y contexto compartido de preferencias/historial

**Files:** Crear `src/Wardrobe.Web/Offline/LocalWardrobeState.OutfitPreferences.cs`, `src/Wardrobe.Web/State/PwaWardrobeState.OutfitPreferences.cs`; modificar `LocalWardrobeState.cs`, `WebSyncClient.cs`, `IndexedDbWardrobeStore.cs`, `src/Wardrobe.DesktopSync/DesktopSyncCoordinator.cs`, `RemoteChangeApplier.cs`, `src/Wardrobe.Today/TodayCatalogInput.cs`, adaptadores web/escritorio Today. Pruebas `tests/Wardrobe.Web.Tests/OutfitPreferenceOfflineTests.cs` y extensión de `OutfitPreferenceStoreTests`.

**Interfaces:** `LocalWardrobeState.OutfitPreferences` diccionario Key→snapshot, `OutfitPreferencesInitialized` boolean; guardar ambas propiedades con el CAS/transacción del catálogo actual. `PwaWardrobeState.SetOutfitPreferenceAsync(IReadOnlyList<string> itemIds, OutfitPreferenceValue? value, CancellationToken ct)` añade una operación al outbox; null quita la reacción. `TodayCatalogInput.Preferences` lista de preferencias activas, inicialmente vacía. Dominio recibe contexto `RecommendationContext(DateOnly Day, DateTimeOffset Now, IReadOnlyList<WearEntry> History, IReadOnlyList<OutfitPreference> Preferences)`.

- [ ] RED: reaccionar sin guardar outfit no cambia Outfits/WearHistory/Laundry; quitar y cambiar offline; dos pestañas con CAS; fallo de guardado no muestra éxito; sign-out borra proyección privada; API incompatible conserva pendientes; bootstrap superpuesto no pisa ediciones locales pendientes.
  Nombres: `ReactingToDraftDoesNotSaveOrWearIt`, `ConcurrentLocalReactionPreservesOutbox`, `SignOutClearsPrivatePreferences`, `UnsupportedServerRetainsPendingReaction`. Sobre catálogo inicial vacío de outfits/usos: `Assert.Empty(after.Outfits); Assert.Empty(after.WearHistory); Assert.Single(after.Outbox);` y comparación del estado de lavado inicial con el final.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --filter FullyQualifiedName~OutfitPreferenceOfflineTests` y confirmar RED.
- [ ] Implementar copias inmutables, tombstones, merge por versión y outbox idempotente. Incorporar gustos al fingerprint/cache de Hoy y del editor; cambiar propietario invalida caches. No interpretar «otra combinación» como rechazo.
- [ ] Verificar contexto idéntico desde adaptadores web/escritorio y ausencia de usos ficticios; pruebas verdes y revisión independiente.

### Task 5: Búsqueda contextual, rotación y evaluación coherente

**Files:** Crear `src/Wardrobe.Domain/RecommendationSearch.cs`; modificar `OutfitProposalSearch.cs`, `OutfitComposer.cs`, `StyledOutfitEngine.cs`; extender `src/Wardrobe.Today/OutfitFeedbackService.cs`. Crear `tests/Wardrobe.Domain.Tests/RecommendationSearchTests.cs` y extender pruebas existentes de variaciones.

**Interfaces:** `RecommendationSearchRequest(ClothingItem Anchor, IReadOnlyCollection<ClothingItem> Wardrobe, OutfitQualityContext Quality, RecommendationContext Context, IReadOnlyCollection<string> FixedIds, IReadOnlyCollection<OutfitSlot> ProtectedEmptySlots, IReadOnlySet<string> ShownSignatures, bool IncludeOuterwear, bool IncludeMidLayer)`; `RecommendationSearchOptions(int MaxVisitedNodes=50000, int YieldEveryNodes=256)`; `RecommendationSearchResult(IReadOnlyList<OutfitSearchResult> Candidates, bool IsExhausted, bool IsPartial)`.

`RecommendationSearch.FindAsync(RecommendationSearchRequest request, RecommendationSearchOptions options, CancellationToken ct)` devuelve Task de resultado. Añadir evaluación tipada a OutfitSearchResult como propiedad opcional para preservar constructores anteriores. El presupuesto es operativo, no una nota de calidad; alcanzar el límite devuelve IsPartial, no «no existen combinaciones». Ceder con Task.Yield cada intervalo y comprobar cancelación; no bloquear UI ni mover WPF/Blazor a hilos arbitrarios.

- [ ] RED: una candidata válida después de la base 12 se encuentra; IDs distintos con mismo estilo/color pueden rotar; historial reciente desempata sin mandar sobre compatibilidad; sin historial conserva resultado útil; preferencias no desbloquean lavado; modo y prendas fijadas inmutables; estados opcionales vacíos protegidos; cancelación; presupuesto devuelve parcial explícito; recorrido agotado no finge una nueva propuesta.
  Nombres: `ValidThirteenthBaseRemainsReachable`, `EquivalentGarmentsRotateBeforeRepeating`, `PreferenceCannotOverrideLaundry`, `BudgetExhaustionIsNotNoMatches`, `VariationPreservesLocksAndMode`. Para fixture con base válida `G013`: `Assert.Contains(result.Candidates, p => p.Outfit.Items.Any(i => i.Id == "G013"));` Para presupuesto cortado: `Assert.True(result.IsPartial); Assert.False(result.IsExhausted);`.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --filter FullyQualifiedName~RecommendationSearchTests` y confirmar RED.
- [ ] Implementar búsqueda/poda compartida y expansión por IDs reales. No eliminar una prenda equivalente que pueda cambiar la preferencia del outfit completo. Orden lexicográfico: validez, tier de coherencia/armonía, preferencia de conjunto, menor uso reciente, novedad de sesión y firma estable. Para recomendaciones iniciales conservar preferencia de base bajo jersey y camiseta bajo sudadera actuales.
- [ ] Variación compara firmas completas y mantiene un registro de sesión; agota alternativas antes de repetir, sin guardar ese registro como uso. Cambiar contexto invalida el registro y no los bloqueos del usuario.
- [ ] Feedback invoca el evaluador compartido; añade meteorología desde Wardrobe.Today, sin introducir una referencia circular hacia Today desde Domain. Repetir pruebas de composer/búsqueda y feedback; revisión independiente del algoritmo y poda.

### Task 6: Selección diversa y contextual de hasta tres ideas para Hoy

**Files:** Crear `src/Wardrobe.Today/TodayProposalSelector.cs`; modificar `TodayOutfitService.cs`, `TodayOutfitProposal.cs`, adaptadores web/escritorio. Pruebas `tests/Wardrobe.Web.Tests/TodayProposalDiversityTests.cs`, `TodayOutfitRotationTests.cs`, `TodayOutfitServiceTests.cs`.

**Interfaces:** `TodayProposalSelector.Select(IReadOnlyList<TodayOutfitProposal> proposals, IReadOnlyDictionary<string,ClothingItem> garments, int maximum=3)` devuelve lista. Añadir a la propuesta evaluación y razones compartidas. `TodayOutfitService.GenerateAsync(TodayCatalogInput catalog, TodayClimateContext climate, DateOnly day, OutfitOccasion occasion, DateTimeOffset now, CancellationToken ct)` usa la búsqueda de tarea 5. Mantener compatibilidad de firmas públicas anteriores mientras se migran consumidores; ninguna ruta de UI conservará el motor antiguo como alternativa silenciosa.

- [ ] RED: tres ideas no se diferencian solo por abrigo; evita compartir pantalón/calzado si hay alternativas del mismo tier; un solo calzado compatible permite repetirlo con razón; menos de tres looks compatibles no inventa otros; preferencia no vence clima claramente inadecuado; cambiar hora de expiración de lavado cambia disponibilidad; datos de clima ausentes/caducados no se presentan como actuales.
  Nombres: `IdeasDoNotDifferOnlyByCoat`, `AvailableBottomsAndShoesAreDiversified`, `OnlyCompatibleShoeMayRepeatWithReason`, `MissingWeatherDoesNotClaimWeatherAdjustment`. En fixture de tres conjuntos compatibles con tres pantalones y tres calzados: `Assert.Equal(3, selected.Count); Assert.Equal(3, selected.Select(p => BottomId(p)).Distinct().Count()); Assert.Equal(3, selected.Select(p => ShoeId(p)).Distinct().Count());`. BottomId/ShoeId son helpers de pruebas que leen roles, no llaman al selector.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --filter FullyQualifiedName~TodayProposalDiversityTests` y observar RED.
- [ ] Seleccionar determinísticamente: mejor tier primero; añadir la candidata del mismo tier con menor solapamiento ponderado por roles (pantalón/calzado primero, base/capa intermedia después, abrigo al final); desempatar por preferencias/recencia y firma. No repetir core; no cruzar a un tier peor solo para completar tres tarjetas. Identificar roles repetidos inevitables en razones, sin afirmar diversidad inexistente.
- [ ] Comprobar integración con outfits guardados: evaluar, no modificar ni reparar automáticamente. Pruebas de diversidad y rotación verdes; revisión independiente.

### Task 7: UI breve, edición opcional y explicaciones sin falsa precisión

**Files:** Crear `src/Wardrobe.Web/Components/OutfitPreferenceActions.razor`; modificar `TodayOutfitCard.razor`, `TodayOutfitModal.razor`, `GarmentOutfitPanel.razor`, `OutfitEditor.razor`, `OutfitFeedbackCard.razor`, `GarmentMetadataEditor.razor`, `State/OutfitEditorSession.cs`, `State/GarmentEditorSession.cs` y CSS. Escritorio: ampliar `MainWindow.Editing.cs`, `MainWindow.Palette.cs`, `TodayView.xaml(.cs)`, `WardrobeDashboard.Builder.cs`; extraer controles parciales si hace falta, sin rediseñar navegación ajena.

**Interfaces:** `OutfitPreferenceActions` recibe `[Parameter] IReadOnlyList<string> ItemIds`, `OutfitPreferenceValue? Value`, `bool IsSaving` y `EventCallback<OutfitPreferenceValue?> OnChange`. Ningún componente escribe directamente en IndexedDB/API. Evaluación visual usa Tier/Reasons/UnevaluatedDimensions de tarea 1 y explicación contextual de Today; conservar temporalmente Score solo para compatibilidad interna, sin mostrar /100 ni barra en la UI nueva.

- [ ] RED de navegador: Me gusta y No me lo pondría funcionan sin guardar un outfit; quitar es reversible; doble toque en guardado pendiente no duplica operaciones; controles accesibles con teclado; máximo dos motivos con detalle plegable; atributos opcionales visibles solo donde proceden; sin datos muestra «Faltan datos para valorar».
- [ ] RED de concurrencia UI: cambiar prenda/ocasión mientras busca cancela la solicitud anterior; solo se aplica una respuesta cuyo fingerprint/revisión coincide. Dispose y sign-out cancelan trabajo y eliminan contenido privado.
  Nombres: `DraftReactionDoesNotRequireSavingOutfit`, `UnknownEvidenceShowsPartialLabel`, `SlowOldProposalCannotReplaceCurrentSelection`, `DoubleReactionPressCreatesOnePendingOperation`. Pin de doble pulsación sobre fixture sin outbox: `Assert.Single(state.Local.Outbox); Assert.Empty(state.Local.Outfits);`. En navegador comprobar el valor `aria-pressed` tras confirmar guardado local y la posibilidad de quitarlo.
- [ ] Implementar controles nativos ligeros y `aria-pressed` para reacciones, estado guardando/error/reintento y aviso de compatibilidad. Sin cuestionarios obligatorios. No añadir retraso artificial a los botones ni cambiar el glass/iconos ya publicados.
- [ ] Pruebas `PublishedRecommendationQualityTests`, `OutfitFeedbackPresentationTests`, sesiones de edición y smoke de escritorio `--recommendation-quality-check` nuevo. Verificar 320/390 px, texto 200%, teclado y reducir movimiento; misma evaluación compartida en ambos clientes. Revisión independiente de UX y datos.

### Task 8: Verificación integral, compatibilidad y entrega

**Files:** Pruebas de tareas anteriores; `tests/Wardrobe.Postgres.Tests/RecommendationCompatibilityTests.cs`; documentación de versión/capacidades existente. No cambiar workflows salvo petición nueva del usuario.

- [ ] Añadir prueba de ida y vuelta: cliente nuevo guarda atributos/reacción → antiguo edita metadata sin perderlos → nuevo obtiene bootstrap/pull conservando atributos, tombstones y versión. Pruebas de API owner-denial, concurrencia real y reintentos son obligatorias, no sustituibles por mocks.
  Nombre: `OldClientEditAndUpgradePreserveNewRecommendationData`; pin del registro final: `Assert.Equal(FootwearProfile.Minimalist, garment.StyleAttributes.Footwear); Assert.True(removedPreference.IsDeleted);` y ausencia de datos del propietario ajeno en el catálogo privado devuelto.
- [ ] Ejecutar suites Domain, Contracts, API y Web afectadas con el runner xUnit/VSTest existente. PostgreSQL temporal mediante su arnés documentado. Smoke nativo solo con catálogo sintético y app real sin cerrar de forma forzada. Registrar comandos, casos, fallos y limitaciones; no afirmar suite completa si solo se filtraron casos.
- [ ] Medir búsquedas con inventarios sintéticos representativos, opciones operativas explícitas y cancelación. Confirmar que presupuesto agotado se distingue de ausencia de outfits. No usar inventario real para benchmarks ni modificarlo en pruebas.
- [ ] Revisión independiente final de toda la rama, además de las revisiones por tarea; resolver P1/P2 y reconciliar cada requisito de la especificación con una prueba o evidencia visual.
- [ ] Pedir autorización de commit/fusión/publicación. Orden de entrega autorizado: API/migraciones compatibles → comprobar health recommendationProtocol=1 → web → escritorio. Si falla la API, no habilitar escrituras nuevas; conservar consulta y pendientes. Respaldo/instalación del escritorio en carpeta de versión nueva, conservando directorio de trabajo y catálogo anteriores.
- [ ] Confirmar SHA de main remoto, workflow exitoso y alias Vercel READY de ese SHA; no declarar publicado por haber hecho push. Entregar resumen de las seis mejoras realmente activas y lo que quede pendiente.

## Estado del plan y revisión propia

Solo documentación, no implementación. Cobertura: variedad/rotación (5–6), calzado (1–2,7), conjunto (1,5–7), preferencias (3–4,7), explicaciones (1,5–7), compatibilidad/pruebas/publicación (2–4,8). No hay decisiones de producto pendientes para arrancar; queda la aprobación del plan y el método de ejecución. Los parámetros de búsqueda son límites operativos explícitos, no ponderaciones estéticas. Todos los tipos nuevos consumidos se definen en los bloques Interfaces anteriores.
