# Ideas de colores útiles para el armario Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Añadir a Hoy hasta dos ideas opcionales de prenda/color que aporten combinaciones demostradas con ropa propia, sin sugerir duplicados ni guardar prendas hipotéticas.

**Architecture:** Analizador de dominio puro e incremental, estado web cancelable y tarjetas/modal informativos. Usa estilo, paleta y búsqueda conjunta existentes; la pieza hipotética es interna y solo salen rol/color/IDs reales. Se ejecuta después del render principal de Hoy y no recibe previsión ni depende de la red.

**Tech Stack:** C#/.NET 10, Blazor WebAssembly 10.0.12, xUnit y Playwright existentes; sin dependencias, APIs de compras o cambios cloud nuevos.

**Spec:** `docs/superpowers/specs/2026-10-05-today-local-weather-design.md`, aprobada el 2026-10-05, §9 y criterios 11–13. Integra con `2026-10-05-today-weather-outfits.md` después de su tarea 6; analizador testeable independientemente.

**Execution:** Nativa ya elegida. Reutilizar copia aislada y preservar cambios ajenos. Esperar revisión de este plan; no fusionar/publicar con esta aprobación.

## Global Constraints

- Solo roles Base, Bottoms y Footwear en esta primera versión; no compras de capas/accesorios por el tiempo de hoy.
- Ejemplos: prendas no eliminadas, disponibles, no dañadas, rol/color principal conocidos y estilo revisado. `GarmentColor.For` mantiene colores legacy.
- Duplicados: todas las prendas no eliminadas, incluidas lavandería, reparación y retiradas; mismo rol/familia/estilo compatible. Datos pendientes suspenden la idea afectada, no justifican una compra.
- Preselección de como máximo seis candidatos; como máximo doce referencias reales diversas por candidato y tres modos: máximo 216 llamadas de búsqueda por evaluación.
- No recortar pools internos de OutfitProposalSearch; estilo y validez del modo antes que puntuación cromática.
- Al menos dos ejemplos completos y distintos por idea; mostrar como máximo dos ideas y tres ejemplos de cada una.
- Copia: “Podría encajar con estas prendas”; pieza marcada “Idea de compra · no está en tu armario”; vacío “No vemos un hueco claro con los datos actuales”. Sin cantidades exhaustivas, “necesitas” o “te falta”.
- Silueta y muestra de color para idea; fotos de estudio solo de prendas propias. Sin producto externo, marca/precio inventado, anuncios, afiliación, carrito, compra automática o IA.
- Ninguna entidad/OutfitSnapshot hipotéticos, Outbox, uso ni petición externa; ocultar solo durante sesión de Hoy y limpiar al cerrar sesión.
- Resultado obsoleto por ocasión/catalogo/sesión se descarta; revalidar IDs y versiones al abrir ejemplos; no alterar un editor abierto.
- Ceder al navegador entre búsquedas y comprobar cancelación; catálogo cargando o foto ausente no significa ropa inexistente.

## Review Focus

1. Prenda equivalente en lavandería/reparación/retirada o tono legacy distinto de la misma familia: no sugerir duplicado (tarea 1).
2. Color/estilo pendiente en un rol: suspender solo ideas afectadas y ofrecer revisar datos, no exigir completar todo (tarea 1).
3. Mismo conjunto devuelto por varios modos u orden de IDs: no contar dos ejemplos; una coincidencia aislada no prueba utilidad (tarea 1).
4. Cambiar ocasión/eliminar ropa/cerrar sesión mientras termina una evaluación: resultado antiguo no aparece ni habilita modal inválido (tareas 2–3).
5. Inventario de mil prendas y abrir ficha desde ejemplo: Hoy sigue interactivo, foco vuelve correctamente y ninguna pieza inventada puede guardarse (tareas 2–3).

---

### Task 1: Analizador puro y presupuesto de búsqueda

**Files:** Create `src/Wardrobe.Domain/WardrobeGapModels.cs`, `src/Wardrobe.Domain/WardrobeGapAnalyzer.cs`, `src/Wardrobe.Domain/WardrobeGapAnalysisJob.cs`; Test `tests/Wardrobe.Domain.Tests/WardrobeGapAnalyzerTests.cs`, `tests/Wardrobe.Domain.Tests/WardrobeGapBudgetTests.cs`.

**Interfaces:** Consume `ClothingItem`, `GarmentColor.For`, `ContextualPalette.For`, `OutfitStyleRules.Assess` y `OutfitProposalSearch.Find` existentes. Produce:

```csharp
GapExample(string AnchorId, IReadOnlyList<string> ItemIds, PaletteIntent Intent)
GapIdea(string Key, OutfitSlot Slot, ColorFamily Color, GarmentStyleProfile Style,
    OutfitOccasion Occasion, IReadOnlyList<GapExample> Examples)
GapAnalysisResult(IReadOnlyList<GapIdea> Ideas,
    IReadOnlyList<string> ReviewItemIds, int SearchesPerformed)
```

`WardrobeGapAnalyzer.Start(IReadOnlyCollection<ClothingItem> owned, OutfitOccasion occasion) : WardrobeGapAnalysisJob`; job expone `bool IsComplete`, `int SearchesPerformed`, `GapAnalysisResult? Result`, `Step(CancellationToken cancellationToken) : bool` (true al terminar). Cada Step procesa como máximo 64 parejas durante preselección o una llamada Find durante búsqueda. Start solo copia metadatos y prepara estado, no ejecuta toda la preselección; no conservar objetos mutables del catálogo. Result solo disponible al finalizar y solo contiene IDs reales; no devolver candidato como ClothingItem. Ya no eliminadas se filtra en caller (ClothingItem no tiene IsDeleted).

- [ ] **Step 1: Tests RED.** `OwnedEquivalentAcrossAvailabilitySuppressesIdea`: familia/rol/estilo compatible en Available/Laundry/Repair/Retired → ninguna idea de ese rol/color; cian con PrimaryColor=LightBlue y azul cielo legacy no se consideran dos compras. No cambiar el detector para adivinar un color legacy no reconocido. `UnknownPotentialEquivalentSuppressesOnlyAffectedRole`: Unknown color/style de parte de arriba → sin idea Base afectada, ReviewItemIds incluye esa pieza, otros roles sí pueden pasar. `RequiresTwoDistinctCompleteWitnesses`: cero/uno → sin idea, dos firmas válidas → idea; variante de modo/orden no suma firma. Fixture útil: dos Camisas Navy/Blue, un Chino Beige y Zapatos White, todos SmartCasual/Available/Good; `Assert.NotEmpty(result.Ideas)` evita un PASS vacuo sin análisis. `RejectsDressTrainingAndUnavailableOrDamagedWitnesses`: ningún ejemplo usa pieza inválida ni modo sin PaletteAvailable; contraste requiere modo real, no solo armonía aislada. `BudgetAndStableOrderAtOneThousandItems`: cada Step aumenta SearchesPerformed como máximo 1, preselección se divide en lotes <=64; `Assert.InRange(result.SearchesPerformed, 0, 216); Assert.InRange(result.Ideas.Count, 0, 2)`; cada idea tiene 2–3 ejemplos, repetir/permutar entrada da las mismas Keys/IDs; ningún ID hipotético sale. `NoMutationAndNoWeatherDependency`: catálogo antes/después idéntico, entrada no contiene clima y piezas sin foto no se excluyen por ello.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Domain.Tests --filter "FullyQualifiedName~WardrobeGapAnalyzerTests|FullyQualifiedName~WardrobeGapBudgetTests"` → RED por analizador ausente.
- [ ] **Step 3:** Implementar candidatos únicos (rol/familia/perfil) derivados de paleta de referencias conocidas y compatibles. Perfil ilustrativo compatible con ocasión; familias resueltas mediante reglas existentes. Excluir equivalentes propios de cualquier disponibilidad; una pieza de rol relevante con color/estilo pendiente que pudiera ser equivalente suspende la idea y añade su ID a revisión. Preseleccionar seis por cobertura de parejas admisibles (estilo/armonía), agrupando entradas equivalentes por rol/familia/perfil para no repetir comprobaciones; conservar los recuentos de piezas propias y procesar por lotes de Step. Desempate ordinal rol/familia/perfil; no ejecutar Find durante preselección fuera del contador. Para cada candidato, doce referencias diversas por familia/rol (excluir rol ya ocupado por hipotética) y Balanced/Related/Accent: candidato fijado junto a referencia real, búsqueda conjunta sobre **todo** pool elegible. El hipotético tiene ID reservado solo interno, sin foto/marca/precio/talla; categorías internas reconocidas Camiseta/Pantalón/Zapatos para Base/Bottoms/Footwear, sin prometer ese corte en UI ni deducir su estilo de la categoría; verificar no colisión con IDs reales. Revalidar IsComplete, estilo compatible sin RequiresReview, PaletteAvailable y candidato presente. Dedup por IDs reales ordenados + rol/familia hipotéticos, no modo. Rank: piezas propias distintas aprovechadas → ejemplos → facilidad de armonía → key estable; truncar presentación a dos ideas/tres ejemplos al final, no cortar prueba tras primer ejemplo.
- [ ] **Step 4:** Repetir tests → PASS y `dotnet test tests/Wardrobe.Domain.Tests --filter "FullyQualifiedName~OutfitProposal|FullyQualifiedName~Color|FullyQualifiedName~Styled"` → PASS. Caso donde la pieza compatible aparece después de la duodécima dentro del pool prueba que solo se limitan referencias, no candidatos internos.
- [ ] **Step 5:** Añadir las cinco rutas enumeradas y `git commit -m "feat: prove useful wardrobe color gaps with bounded local search"`.

### Task 2: Estado cancelable, tarjetas y modal sin guardado hipotético

**Files:** Create `src/Wardrobe.Web/Today/WardrobeGapState.cs`, `src/Wardrobe.Web/Components/WardrobeGapIdeas.razor`, `src/Wardrobe.Web/Components/GapIdeaCard.razor`, `src/Wardrobe.Web/Components/GapIdeaModal.razor`; Modify `src/Wardrobe.Web/Program.cs`, `src/Wardrobe.Web/wwwroot/css/app.css`; Test `tests/Wardrobe.Web.Tests/WardrobeGapStateTests.cs`, `tests/Wardrobe.Web.Tests/GapPresentationTests.cs`.

**Interfaces:** `WardrobeGapState(ILocalWardrobeStore local)` produce `GapAnalysisResult? Result`, `bool IsBusy`, `string? Error`, `event Action? Changed`; `AnalyzeAsync(LocalWardrobeState catalog, OutfitOccasion occasion, CancellationToken) : Task`; `Hide(string key) : void`; `IsHidden(string key) : bool`; `Reset() : void`; `ValidateExampleAsync(GapIdea idea, GapExample example, CancellationToken) : Task<bool>`; `Dispose() : void`. Revalida acceso/DeviceId e instantánea al publicar/abrir, no almacena ocultaciones en IndexedDB. `WardrobeGapIdeas` recibe `[Parameter] LocalWardrobeState Catalog`, `[Parameter] OutfitOccasion Occasion`, `[Parameter] EventCallback<string> OnOpenGarment`; GapIdeaModal recibe `[Parameter] GapIdea Idea`, `[Parameter] IReadOnlyDictionary<string,GarmentSnapshot> Garments`, `[Parameter] EventCallback<string> OnOpenGarment`, `[Parameter] EventCallback OnClosed`. No parámetro de OutfitEditor ni acción Guardar.

- [ ] **Step 1: Tests RED.** `OldGenerationCannotPublishAfterOccasionOrCatalogChange`: A empieza, B termina, A se descarta; logout durante Step elimina Result/ocultaciones. `ChangedOrDeletedWitnessRequiresReanalysis`: cambia versión/metadatos/availability después de render → ValidateExampleAsync=false, modal no presenta ejemplo válido. `YieldsBetweenSearchesAndCancels`: el test agenda navegación/cancelación entre Step y verifica que se atiende antes de consumir 216; no task síncrona de render que los encadene. `HiddenIdeasOnlyLiveInSession`: hide quita una, Reset/dispositivo distinto permite mostrarla, snapshot/outbox siguen iguales. `PresentationIsExplicitAndReadonly`: texto “Idea de compra · no está en tu armario”, solo IDs reales para ficha, ningún enlace/botón Guardar outfit; sin datos no fabrica tarjeta; pending datos ofrece revisión; sin foto usa placeholder. Fakes de local store existentes, sin red ni GPS.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter "FullyQualifiedName~WardrobeGapStateTests|FullyQualifiedName~GapPresentationTests"` → RED.
- [ ] **Step 3:** Analizar sobre copia semántica de catalog.Garments no eliminadas. Fingerprint incluye DeviceId y todos los campos usados (incluida versión, color legacy/principal, categoría, estilo, availability, condition, season/mangas cuando relevantes), no solo cursor: un edit local puede mantener versión remota. CTS/generación por evaluación; revalidar local antes de publicar/abrir. Entre cada Step usar yield asíncrono real al event loop (Task.Delay(1, ct) en WASM), no Task.Run de CPU ni 216 llamadas síncronas. Registrar estado sin logging de ropa, propagar error solo al bloque, no resto de Hoy. Card compacta tipo/color/ocasión/razón, fotos propias y botones Ver por qué/Ocultar por ahora. Modal usa silueta inline SVG y swatch para candidato, collages propios para 2–3 ejemplos; sin foto generada ni entidad guardable. Close restaura foco; para abrir ficha, cerrar modal primero y llamar callback evitando dos diálogos activos. Pending review enlaza IDs reales; cero ideas muestra copia exacta. Offline etiqueta “Según tu armario guardado”. DI registra state scoped; no HTTP/previsión en constructor.
- [ ] **Step 4:** Repetir tests → PASS, regresión `dotnet test tests/Wardrobe.Web.Tests --filter "FullyQualifiedName~OutfitEditorSession|FullyQualifiedName~GarmentDetails"` → PASS. Ninguna operación nueva después de generar/abrir/ocultar.
- [ ] **Step 5:** Añadir las ocho rutas enumeradas y `git commit -m "feat: present cancellable color-gap ideas without inventory mutations"`.

### Task 3: Integrar en Hoy y verificar privacidad, responsividad y regresiones

**Files:** Modify `src/Wardrobe.Web/Components/TodayDashboard.razor`, `src/Wardrobe.Web/Components/TodayDashboard.razor.cs`, `src/Wardrobe.Web/Auth/WebAuthenticationState.cs`; Test `tests/Wardrobe.Web.Tests/PublishedWardrobeGapTests.cs`; Extend `tests/Wardrobe.Web.Tests/PublishedTodayNavigationTests.cs`; Update informe `docs/superpowers/plans/2026-10-05-today-release-review.md` con resultados reales del bloque completo.

**Interfaces:** Consume tarea 2, Catálogo/Ocasión y `OpenGarmentAsync(string)` de plan Hoy. Añadir `WardrobeGapState? gaps=null` al final del constructor Auth (después de today); llamar Reset en finally de cierre. Dashboard cancela/resetea al salir y al invalidar sesión/dispositivo; pasa callback de ficha. No dependencia de estado meteorológico ni sustitución del editor abierto.

- [ ] **Step 1: Tests RED.** Partial PublishedPwaOfflineTests agrega `GapIdeasAppearAfterMainHoyAndNeverSendWardrobeData`, `GapWitnessModalCannotSaveAndRestoresFocus`, `GapRecomputesOnLocalAndRemoteEditsWithoutTouchingDraft`, `GapOfflineGuestAndLogoutStayPrivate`, `GapThousandItemAnalysisKeepsNavigationInteractive`. Sembrar inventarios sintéticos con duplicados y ejemplos útiles. Interceptar cualquier red del bloque con clima sin configurar: GPS=0, consultas externas=0; Outbox/Wear/garments idénticos tras abrir/ocultar. Guest no ve idea; logout en otra pestaña borra resultados; foto sin descargar no crea falso hueco. Cambiar ocasión, editar prenda local sin cambiar versión, borrar pieza remota y respuesta tardía invalidan. Modal solo abre fichas reales y devuelve foco; 1.000 prendas no impiden pulsar Armario/Crear outfit durante cálculo; registrar búsquedas<=216. No exigir duración universal en hardware desconocido ni afirmar un test físico de iPhone.
- [ ] **Step 2:** `dotnet test tests/Wardrobe.Web.Tests --filter "FullyQualifiedName~PublishedPwaOfflineTests.Gap"` → RED, cinco métodos nuevos ejecutados.
- [ ] **Step 3:** Añadir sección “Para completar tu armario” después de outfits/accesos; lanzar análisis tras primer render con catálogo cargado y acceso válido. Actualizar por ocasión o catálogo semánticamente cambiado, no por una nueva previsión; mantener copia del editor mientras hay draft. Cambiar sesión/catálogo cancela resultado previo; estado/loading/vacío/error separados y sin bloqueo de Hoy. Reset en Auth, salida y revocación; aplicar invalidación de otra pestaña del plan Hoy. Nunca cargar inventario de producción en tests. Integrar estilos sin mover nav/modal detrás del teclado ni duplicar control de foco.
- [ ] **Step 4:** Ejecutar tests publicados del bloque y Hoy, revisar preview a 360/390/768/apaisado/texto 200 % con teclado simulado y fotos placeholder; capturas/consola/foco sin errores. Revalidar fingerprints antes de abrir ejemplo; análisis no modifica ni ropa ni draft. Verificar desconexión del contexto y señal visual de copia local.
- [ ] **Step 5:** Ejecutar exactamente la matriz final del plan Hoy tarea 6 (Release build, suite completa, Node packaging/JS, smoke nativo estándar y contenedor si disponible), registrar resultados/limitaciones nuevos, no reciclar counts anteriores. Revisión independiente de la rama completa y resolver hallazgos dentro del alcance; verificar `git diff --check`, stage solo las seis rutas enumeradas y commit `feat: integrate useful color-gap ideas into Today`. Pedir decisión de integración/publicación; no usar autorizaciones de entregas anteriores.

## Cobertura y revisión del plan

Autorrevisión: criterio 11 → tarea 1; 12 → 1–2; 13 → 2–3. Los cinco Review Focus tienen tests explícitos. La API de salida no contiene prenda hipotética persistible; fingerprint cubre edición local de misma versión; presupuesto incluye toda llamada Find. Plan Hoy entrega su pantalla sin depender de este bloque; compras no depende del clima. No se han ejecutado pruebas de producto al escribir este documento.
