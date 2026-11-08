# Descubrir tu estilo: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Ejecución nativa preservada de la conversación, con revisión independiente antes de entregar. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Valorar conjuntos con tarjetas y mejorar las propuestas futuras mediante preferencias reconstruibles y sincronización segura.

**Architecture:** Extensión aditiva de operaciones de preferencias para dependencias seguras; perfil puro derivado del catálogo efectivo; servicio web de sesión y página táctil. No almacenar contadores en prendas ni generar usos/outfits al valorar.

**Tech Stack:** .NET 10, Blazor WASM, C#, IndexedDB, EF Core, SQLite/PostgreSQL, xUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-11-08-discover-outfit-preferences-design.md`, aprobada por el usuario el 08-11-2026.

## Global Constraints

- `RecommendationProtocol >= 2` para las escrituras de Descubrir; protocolo 1 sigue siendo compatible con la API.
- Un voto por firma; descarte genérico penaliza únicamente la combinación exacta.
- Los gestos no registran uso ni lavado; Saltar no escribe preferencias.
- Las garantías de disponibilidad, clima, armonía y prendas fijadas siguen teniendo precedencia.
- Cambios únicamente en copia aislada; no commit/publicación de esta función sin confirmación.
- Sin datos de producción en pruebas. No cambiar workflows ni sus disparadores.

## Review Focus

- Voto rechazado seguido de inversa con versión coincidente: la reacción ganadora debe sobrevivir.
- Capacidad desconocida/offline o servidor antiguo: no votar inseguramente ni bloquear otras entidades.
- Cambio de propietario durante gesto/escritura/carga: cancelar y aislar datos.
- Perfil dominado por un único calzado o por conjuntos con más capas: normalizar y exigir evidencia independiente.
- Sin fotos, búsqueda agotada o datos incompletos: salida clara sin votos ni bucles implícitos.

## Task 1: Operaciones condicionales y compatibilidad

**Files:** Contracts/SyncContracts.cs; Api/Application/SyncApplicationService(.OutfitPreferences).cs; Api capability endpoint; tests Wardrobe.Api.Tests y Wardrobe.Postgres.Tests/OutfitPreferencePostgresTests.cs.

**Interfaces finales (ver decisión en el informe de verificación):** el payload `OutfitPreferenceSnapshot` de la operación añade `int PreferenceProtocol { get; init; }` y `Guid? PreviousPreferenceOperationId { get; init; }`. El segundo campo referencia la última escritura aplicada que debe seguir vigente. `PreferenceProtocol=2` exige anuncio y petición >=2; 0 conserva clientes actuales. El payload canónico de preferencia no cambia.

- [x] Añadir pruebas de rechazo de dependencia fallida/ajena/otra firma, replay idempotente y secuencia voto+deshacer con un ganador concurrente.
- [x] Ejecutar selección y comprobar RED antes del código.
- [x] Validar operación previa aplicada y su revisión igual a la revisión actual de esa firma dentro de la transacción serializable; aceptar petición de protocolo 1 o 2. Guardar metadatos de dependencia dentro del JSON del payload de la operación si es necesario para comprobar replay, nunca inferirlos del estado posterior.
- [x] Anunciar capacidad 2 y conservar atributos/semántica del protocolo 1. Cualquier comparación de protocolo de atributos que actualmente use ==1 debe contemplar >=1.
- [x] Verificar API y PostgreSQL temporal si está disponible; documentar limitación real de entorno si no lo está.

## Task 2: Estado web offline y Deshacer

**Files:** Web/State/PwaWardrobeState.OutfitPreferences.cs; Web/Offline/LocalWardrobeState(.OutfitPreferences).cs; Web/Sync/WebSyncClient.cs; Web.Tests/DiscoverPreferenceSyncTests.cs.

**Interfaces:** `Task<PreferenceEditReceipt?> SetDiscoverPreferenceAsync(IReadOnlyList<string>, OutfitPreferenceValue?, CancellationToken)` y `Task UndoDiscoverPreferenceAsync(PreferenceEditReceipt, CancellationToken)`; recibo incluye firma, dispositivo, operación y reacción anterior. `LocalWardrobeState.RecommendationProtocol` guarda capacidad comprobada para ese dispositivo, nunca transferida tras cambio de identidad.

- [x] Pruebas RED de capacidad desconocida, guardado doble, fracaso de escritura, conflicto local, deshacer dependiente, rollback por rechazo y compatibilidad sin bloqueo de prendas.
- [x] Añadir flujo CAS que encadena escrituras pendientes de la misma firma, sin cambiar el setter antiguo usado por consumidores de protocolo 1. Restaurar únicamente si el voto esperado sigue vigente localmente; el servidor valida además la dependencia remota.
- [x] Proyectar rechazo de dependencias como revisión, retirando descendientes inválidos; filtrar preferencias incompatibles de push sin bloquear cambios compatibles. Conservar IDs en reintento.
- [x] Guardar capacidad en el snapshot con CAS y comprobar identidad. Mostrar CompatibilityRequired si quedan operaciones retenidas.
- [x] Ejecutar la selección de estado/offline y confirmar GREEN.

## Task 3: Afinidad compartida y recomendaciones

**Files:** Domain/OutfitTasteProfile.cs; Domain/RecommendationSearch.cs; Today/TodayOutfitService.cs; Domain.Tests/OutfitTasteProfileTests.cs; Web.Tests pruebas de propuestas.

**Interfaces:** `OutfitTasteProfile.Build(IReadOnlyCollection<ClothingItem>, IReadOnlyList<OutfitPreference>)`; `int ExactRank(IReadOnlyCollection<string>)` y `double Affinity(IReadOnlyCollection<string>)`. Se construye una vez por búsqueda/lote, no por nodo. Preferencias exactas rankean Like=0, neutro=1, Dislike=2.

- [x] Pruebas RED de identidad deduplicada, descarte sin penalización indirecta, tres apoyos distintos para prenda, normalización por parejas/capas, eliminación de votos y prendas borradas.
- [x] Construir sumas positivas normalizadas, suavizado y topes explícitos; aplicar afinidad solo después de calidad/estilo y preferencia exacta, antes de desempates de historial, manteniendo rotación/diversidad.
- [x] Integrar el perfil en `RecommendationSearch` y `TodayOutfitService`; compositor y cuatro días consumen esas rutas existentes.
- [x] Ejecutar pruebas compartidas y regresiones de prendas fijadas/armonía/tiempo/diversidad.

## Task 4: Mazo de descubrimiento

**Files:** Web/Discover/DiscoverSession.cs; Web/Discover/DiscoverDeckBuilder.cs; Web.Tests/DiscoverSessionTests.cs.

**Interfaces:** tarjeta inmutable con `Key`, `ItemIds`, `Origin`, `Occasion`; sesión mantiene mostradas/saltadas y recibo de último voto. Constructor `BuildAsync(LocalWardrobeState, OutfitOccasion, IReadOnlySet<string>, CancellationToken)` usa fuentes WearLooks/Outfits/búsqueda; no reconstruye looks desde usos individuales.

- [x] Pruebas RED de deduplicación entre fuentes, consulta sin mutaciones, descartes incompatibles, fuentes vacías, agotamiento y cambio de identidad.
- [x] Generar lote acotado y cancelable, normalizando disponibilidad solo para exploración en copias; filtrar completos y Compatible. Excluir valoraciones del mazo normal y ofrecer revisión explícita.
- [x] Alternar diversidad y novedad cada cuatro turnos cuando existan opciones; no generar en cada frame ni en cada render.
- [x] Ejecutar pruebas de sesión y verificar invariantes de ausencia de escrituras.

## Task 5: Página móvil y gestos

**Files:** Web/Pages/Descubrir.razor(.cs/.css/.js); interop tipado; Components/TodayDashboard.razor; Program.cs si hay servicios; Web.Tests pruebas publicadas.

**Interfaces:** `/descubrir`, acceso «Descubrir tu estilo». Acciones «Me gusta», «No me gusta», «Saltar», «Deshacer» y «Revisar valoraciones». Callback JS público de decisión que termina en el mismo handler que los botones.

- [x] Pruebas RED publicadas de botones/voto, gesto cancelado/vertical, persistencia offline y capacidad, puntuación oculta antes de votar y revisión.
- [x] Tarjeta con composición real mediante StudioPhoto/PhotoBatch, skeleton estable y precarga de una tarjeta. Botones accesibles, teclado, touch-action pan-y y reduced motion.
- [x] Guardado previo a avanzar, bloqueo de dobles pulsaciones, conservación al fallar, cancelación por identidad/catálogo. La navegación inferior conserva su gesto propio.
- [x] Ejecutar Playwright 390x844, comprobar sin overflow y guardar capturas y mediciones reales.

## Task 6: Revisión y entrega

- [x] Revisión independiente de la rama sobre dependencias/propietario, rutas de aprendizaje y gestos.
- [x] Resolver hallazgos y ejecutar solo regresiones justificadas por cambios.
- [x] Compilar Web/API/App, Node empaquetado y pruebas afectadas. No afirmar iPhone/Safari ni PostgreSQL si no se ejecutaron.
- [x] Documentar resultados y capturas; pedir confirmación de commit, fusión y publicación cuando la implementación esté verificable.

## Pendiente de cierre

- [x] Repetir las dos comprobaciones CLI con Mi Ropero cerrada; después pasó dominio completo 550/550.
- [x] Continuación de la entrega solicitada por el usuario con «hazlo»; verificar despliegue antes de declarar finalizado.

Resultados y decisiones: [informe de verificación](2026-11-08-discover-verification.md).
