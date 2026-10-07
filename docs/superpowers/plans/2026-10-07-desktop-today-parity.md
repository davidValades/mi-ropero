# Hoy y paridad funcional del escritorio Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Añadir Hoy, meteorología, propuestas, oportunidades cromáticas, estadísticas y preferencias al escritorio manteniendo las reglas de la web.

**Architecture:** Extraer modelos y reglas independientes de plataforma a Wardrobe.Today, conservar fachadas/adaptadores web y añadir adaptadores Windows y UI WPF. Consumo de catálogo por snapshots y leases evita presentar resultados viejos tras editar/cambiar identidad.

**Tech Stack:** .NET 10, WPF, módulo .NET común, Blazor existente, HttpClient/Open-Meteo existentes y JSON local. Windows Geolocation opcional tras acción y consentimiento, ciudad manual siempre disponible.

**Spec:** `docs/superpowers/specs/2026-10-07-safe-photos-desktop-parity-design.md`, sección 3. Prerrequisitos: planes A `2026-10-07-safe-garment-photos.md` y B `2026-10-07-desktop-primary-photo.md` verificados. Fotografías de nuevas vistas usan el resolvedor del plan B.

## Global Constraints

- Misma entrada de catálogo/fecha/ocasión/clima produce mismas propuestas web y Windows. Hasta tres conjuntos completos; sin outfit completo, ofrecer creación manual.
- Cambiar solo prendas marcadas; conservar base/no marcadas/abrigo vacío y Fácil/Tonal/Contraste. No auto-guardar propuestas por abrirlas.
- Ubicación solo por acción explícita y consentimiento; coordenadas a 0,1 grados, sin historial ni outbox. Caché online 30 minutos; guía meteorológica solo misma zona/día y antigüedad <24 horas, reloj no anterior a descarga.
- Offline conserva catálogo y propuestas Sin ajuste meteorológico. Denegado/no soportado/timeout lleva a ciudad manual. No inventar temperaturas ni usar pronóstico de otra zona/día.
- Estadísticas sin eliminadas pero con ropa en lavado; no precio/uso inventado. Preferencias locales: ocasión, modo inicial y zona; no sincronizar gustos ni fotos originales.
- No SDK/software instalado, cambios de permisos de Windows, secretos, RLS o despliegues automáticos. Si faltan referencias de compilación Windows o permisos de Git, registrar bloqueo real y solicitar dirección; no implementar geolocalización fingida ni omitir su cobertura.
- Preservar cambios ajenos y la candidata previa de Deshacer con sus puertas pendientes. Este plan no convierte su revisión/PG en aprobados ni autoriza integrarla.

## Review Focus

1. Usuario sin emparejar o con perfil/dispositivo cambiado durante fetch: Hoy local funciona sin passkey y una respuesta vieja no se proyecta al perfil nuevo.
2. Medianoche/reloj hacia atrás/zona cambiada: la caché no orienta prendas con un clima antiguo presentado como actual.
3. Edición local que no aumenta versión remota: una sugerencia antigua no abre prendas obsoletas ni cambia el outfit al hacer clic.
4. Ventana cerrada o consulta cancelada: ningún callback modifica UI destruida ni queda el indicador ocupado.
5. Datos incompletos, lavado y prendas eliminadas: métricas honestas y conjuntos completos sin introducir falsas compras/prendas.

## Mapa de archivos

Nuevo `src/Wardrobe.Today` solo depende de Wardrobe.Domain y BCL; no WPF, Web, JSInterop, IndexedDB, Media ni secretos. Las interfaces de identidad, entorno y caché separan estado de plataforma. Adaptadores/fachadas web mantienen el contrato visible y la estructura JSON actual. `Wardrobe.App/Today` contiene adaptadores/controlador WPF; vistas Hoy/Estadísticas/Preferencias son archivos propios, no un nuevo dashboard monolítico.

### Task 1: Reglas y propuestas comunes, sin cambiar resultados web

**Files:** Create `src/Wardrobe.Today/Wardrobe.Today.csproj`, `WeatherModels.cs`, `TodayWeatherRules.cs`, `TodayCatalogInput.cs`, `TodayOutfitService.cs`, `TodayOutfitProposal.cs`, `GeoLocationModels.cs`, `CityChoice.cs`; Modify `Wardrobe.sln`, proyectos `Wardrobe.Web.csproj` y `Wardrobe.App.csproj`; mover declaraciones de modelos desde `src/Wardrobe.Web/Today/WeatherModels.cs`, `TodayOutfitProposal.cs`, `IWeatherBrowser.cs`, `IWeatherClient.cs` sin dejarlas duplicadas; mantener fachadas Web `TodayWeatherRules.cs`, `TodayOutfitService.cs`; Create `GlobalTodayModels.cs` en Web/App/Web.Tests con `global using Wardrobe.Today.Models;`, `tests/Wardrobe.Web.Tests/SharedTodayParityTests.cs` y referencia al módulo en tests.

**Interfaces:** Modelos actuales en `Wardrobe.Today.Models`, mismos nombres/campos/valores y JSON; servicios/reglas en `Wardrobe.Today`. `TodaySavedOutfit(string Id,IReadOnlyList<string> ItemIds)`, `TodayCatalogInput(Guid ProfileId,string Fingerprint,IReadOnlyList<ClothingItem> Garments,IReadOnlyList<TodaySavedOutfit> SavedOutfits)`; `Wardrobe.Today.TodayOutfitService.Generate(TodayCatalogInput catalog,TodayClimateContext climate,DateOnly day,OutfitOccasion occasion)` retorna `IReadOnlyList<TodayOutfitProposal>`. La fachada Web conserva Generate(LocalWardrobeState,...) y delega al servicio común con mapper. Las fachadas Web de reglas también delegan; importar solo Models evita ambigüedad entre servicios homónimos. No introducir referencia al proyecto Web desde App.

- [ ] Tests `SameInputsYieldIdenticalWebAndSharedProposals`, `SavedProposalKeepsExactIds`, `UnknownStyleAndLaundryDoNotMakeIncompleteOutfits`, `ThreeIdeasMaximumAndDeterministicDailyOrder`. Comparar IDs ordenados, keys, razón, WeatherAdjusted y SourceOutfitId, no solo cantidad. Capturar resultados actuales de fixtures antes de mover reglas.
- [ ] Run `dotnet test tests/Wardrobe.Web.Tests -c Release --filter 'FullyQualifiedName~SharedTodayParityTests|FullyQualifiedName~TodayWeatherRulesTests|FullyQualifiedName~TodayOutfitServiceTests'`. Expected RED para módulo/mapper ausente; mantener tests existentes como baseline.
- [ ] Extraer lógica, conservar umbrales térmicos 12/20/27, lluvia 60 %, viento 35 km/h y refresca si mínima <14 en banda templada. Mantener orden/identidades, estilos, límites y parsing actuales. Usar fachadas/aliases compatibles donde sea necesario, sin duplicar cuerpos de algoritmo.
- [ ] Run el mismo filtro y `dotnet build Wardrobe.sln -c Release -m:1`. Expected GREEN, sin warnings nuevos ni cambios de propuestas anteriores.
- [ ] Commit propios: `refactor: share today weather and outfit rules across clients`.

### Task 2: Coordinador meteorológico compartido y adaptadores Windows

**Files:** Create `src/Wardrobe.Today/IWeatherEnvironment.cs`, `IWeatherIdentity.cs`, `ITodayWeatherStore.cs`, `IWeatherClient.cs`, `TodayWeatherCoordinator.cs`, `OpenMeteoWeatherClient.cs`; Create `src/Wardrobe.Persistence/Today/FileTodayWeatherStore.cs`, `LocalWeatherProfileStore.cs`, con referencia a Wardrobe.Today desde Persistence; Create `src/Wardrobe.App/Today/DesktopWeatherEnvironment.cs`, `DesktopWeatherIdentity.cs`, `src/Wardrobe.Web/Today/WebWeatherIdentity.cs`; Modify fachadas/interfaces web `TodayWeatherState.cs`, `OpenMeteoWeatherClient.cs`, `IWeatherBrowser.cs`, `ITodayWeatherStore.cs`, `IWeatherClient.cs`, `BrowserWeatherAdapter.cs`, `BrowserTodayWeatherStore.cs` y composición `src/Wardrobe.Web/Program.cs`; Create `tests/Wardrobe.Web.Tests/SharedWeatherCoordinatorTests.cs`, `DesktopWeatherStoreTests.cs`. Los tests net10.0 referencian Core/Persistence, no el proyecto App Windows.

**Interfaces:** `IWeatherEnvironment` conserva `GetPositionAsync(CancellationToken)`, `GetDateAsync(string? timeZone,DateTimeOffset instantUtc,CancellationToken)`, `IsOnlineAsync(CancellationToken)`. `IWeatherIdentity.ReadProfileIdAsync(CancellationToken)` retorna `Task<Guid?>`. Store conserva las firmas Read/ChangeSelection/TrySaveForecast/Forget y evento Invalidated; FileTodayWeatherStore consume raíz de preferencias y conserva JSON actual. `TodayWeatherCoordinator(identity,store,client,environment,TimeProvider)` expone Display, Changed y Enter/ActivateLocation/ChooseCity/Refresh/Forget/Leave/DisposeAsync equivalentes a estado web. La fachada TodayWeatherState mantiene su constructor actual y adapta ILocalWardrobeStore mediante WebWeatherIdentity (null cuando no elegible). Identidad nativa: GUID local persistido por raíz cuando no emparejada, identidad del dispositivo vinculado cuando existe; transición invalida leases. No es credencial ni entra en sync. Las interfaces Web de entorno/store/cliente heredan de Core y sus implementaciones usan modelos comunes.

- [ ] Tests `UnpairedLocalProfileCanEnterToday`, `ProfileReplacementDropsLateForecast`, `WrongDayAreaAndBackwardsClockDisableClimate`, `LateCityReplyCannotReplaceNewChoice`, `ForgetCasCannotRestoreOlderSelection`, `CloseCancelsBusyState`, `CorruptCacheDoesNotBlockCatalog`. Con fake TimeProvider/red/location y store temporal, exigir Changed correcto, cero outbox y no llamar ubicación en primer Enter sin selección/acción autorizada.
- [ ] Run `dotnet test tests/Wardrobe.Web.Tests -c Release --filter 'FullyQualifiedName~SharedWeatherCoordinatorTests|FullyQualifiedName~DesktopWeatherStoreTests|FullyQualifiedName~TodayWeatherStateTests|FullyQualifiedName~TodayWeatherStoreTests|FullyQualifiedName~OpenMeteoWeatherClientTests'`. Expected RED antes de coordinador/adaptadores.
- [ ] Extraer cliente y ciclo/cancelación/CAS a Core; fachada web mantiene comportamiento y caché JSON. Windows usa TimeZoneInfo y NetworkInterface, ciudad manual, JSON `today-weather.json` con generación/perfil y atomic replace. Cambiar identidad cancela solicitudes y no lee/escribe el registro previo en perfil nuevo. Mantener 30 minutos y <24 horas; evento Invalidated no puede reaplicar forecast obsoleto.
- [ ] Ubicación nativa: adaptar `Windows.Devices.Geolocation.Geolocator.RequestAccessAsync` en dispatcher solo por acción; obtener posición con deadline 10 s y convertirla a GeoCell aproximada. Denegado/unsupported/invalid/timeout se diferencian y ofrecen ciudad manual. Verificar referencias Windows antes de tocar TFM; si disponibles, usar `net10.0-windows10.0.19041.0` en App y Smoke. Si requiere restaurar un targeting package no disponible y la sesión no lo permite, parar esa parte y reportarla como pendiente, no instalarlo/descargarlo en secreto. No elevar permisos ni activar Location de Windows automáticamente.
- [ ] Run filtro anterior y browser weather tests/sintaxis actuales. Expected GREEN. Esta cobertura prueba el adaptador con una fachada WinRT inyectada, sin obtener ubicación real; cualquier prueba física requeriría acción explícita de David.
- [ ] Commit propios: `feat: provide consent-based desktop weather with shared cache rules`.

Referencias técnicas: [WinRT desde WPF/.NET](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/winrt-apis-desktop-apps), [RequestAccessAsync](https://learn.microsoft.com/en-us/uwp/api/windows.devices.geolocation.geolocator.requestaccessasync?view=winrt-26100). El TFM puede requerir referencias de targeting; no equivale a permiso de instalar componentes del sistema.

### Task 3: Hoy nativo y propuestas cromáticas con contexto estable

**Files:** Create `src/Wardrobe.App/Today/DesktopTodayController.cs`, `DesktopTodayCatalog.cs`, `TodayView.xaml`, `.xaml.cs`, `MainWindow.Today.cs`, `tests/Wardrobe.App.Smoke/TodayChecks.cs`; Modify hooks de `MainWindow.xaml`, `MainWindow.Navigation.cs`, `WardrobeDashboard.xaml.cs` y `tests/Wardrobe.App.Smoke/Program.cs` sin absorber sus diffs ajenos.

**Interfaces:** `DesktopTodayCatalog.Read()` retorna TodayCatalogInput usando copias de catálogo y favoritos existentes; fingerprint incluye contenido relevante, no solo versión remota. `DesktopTodayController.RefreshAsync(OutfitOccasion,CancellationToken)`, `TryOpenProposal(string key)` y `TryOpenGapExample(string ideaKey,int exampleIndex)` revalidan perfil/fingerprint/disponibilidad antes de entregar IDs; expone propuestas, resultado gap, estado, Changed y Dispose. exampleIndex pertenece a Ideas/Examples del resultado capturado y se valida antes de usarlo. Gap usa `WardrobeGapAnalyzer.Start(...)` y chunks existentes, sin cambiar sus reglas ni guardar sugerencias en DB.

- [ ] Smoke sintético `--today-check`: `ManualCityShowsWeatherAndThreeExactIdeas`, `OfflineStillCreatesOutfits`, `LocalEditInvalidatesOldIdeaWithoutVersionAdvance`, `ChangingProfileOrClosingDropsCallbacks`, `GapExampleOpensOnlyCurrentItems`, `PhotoChoiceUsedOnTodayCards`, `EmptyWardrobeHasUsefulActions`. `Require` compara IDs de propuesta con editor abierto, cuerpo de fixture forecast y ausencia de favoritos/uso/outbox creados al abrir.
- [ ] Run `dotnet run --project tests/Wardrobe.App.Smoke -c Release -- '<WORKTREE>' --today-check`. Expected RED sin Hoy nativo.
- [ ] Añadir ruta Inicio/Hoy y tarjeta tiempo, selector de ocasión, tres ideas y accesos. Mantener armario y filtros existentes; pasar una propuesta como draft exacto al builder, no regenerarla ni guardarla por abrir. Descartes/busy usan handlers existentes. Analizar gaps en chunks con cancelación y lease; ejemplos abren modal interno y revalidan al pulsar. Renderizar fotos con resolvedor del plan B.
- [ ] Run smoke anterior y published tests `FullyQualifiedName~PublishedToday|FullyQualifiedName~PublishedWardrobeGap`. Expected GREEN; revisar teclado, ventana estrecha, foco retorno y errores/cierre. Sin consultas meteorológicas reales en smoke.
- [ ] Commit hunks propios: `feat: add desktop today dashboard and contextual wardrobe ideas`.

### Task 4: Estadísticas, preferencias e Información/Conjunto

**Files:** Create `src/Wardrobe.Domain/WardrobeVisualStatistics.cs`, `src/Wardrobe.Persistence/DesktopPreferencesStore.cs`, `src/Wardrobe.App/StatisticsView.xaml`, `.xaml.cs`, `PreferencesView.xaml`, `.xaml.cs`, `tests/Wardrobe.Domain.Tests/VisualStatisticsTests.cs`, `DesktopPreferencesTests.cs`, `tests/Wardrobe.App.Smoke/TodayNavigationChecks.cs`; Modify hooks mínimos en MainWindow navegación/detalles y controlador Today.

**Interfaces:** `WardrobeVisualStatistics.Compute(IReadOnlyList<ClothingItem> items)` retorna `WardrobeVisualSummary(int Total,IReadOnlyDictionary<string,int> Categories,IReadOnlyDictionary<ColorFamily,int> Colors,IReadOnlyDictionary<string,int> Brands,int UnknownColors)`; Colors excluye null/ColorFamily.Unknown, incluidos en UnknownColors. Estadísticas por uso consumen `WearStatistics.Calculate(decimal? price,IEnumerable<WearEntry> history)` existente. `DesktopPreferences(OutfitOccasion Occasion,PaletteIntent Palette)`, store Read/Save/Reset + Changed en `desktop-preferences.json`; zona sigue exclusivamente en store meteorológico, no duplicarla. Defaults comprobados en código: OutfitOccasion.Daily y PaletteIntent.Balanced. UI traduce Balanced/Related/Accent a Fácil/Tonal/Contraste y Daily/Smart/Sport a Diario/Arreglado/Deportivo; no inventar miembros Casual/Contrast.

- [ ] Unit tests: `DeletedDoesNotCountLaundryDoes`, `AbsentBrandAndColorHaveHonestBuckets`, `NoPriceOrNoWearHasNoInventedCost`, `PreferenceWriteFailureKeepsPriorValue`, `InvalidEnumsFallBackWithoutChangingItems`. Assertions total/contajes, marca Sin marca, UnknownColors, coste por uso null en datos insuficientes y catálogo/outbox intactos.
- [ ] Run `dotnet test tests/Wardrobe.Domain.Tests -c Release --filter 'FullyQualifiedName~VisualStatisticsTests|FullyQualifiedName~DesktopPreferencesTests|FullyQualifiedName~WearStatisticsTests'`. Expected RED antes de agregador/store nuevos.
- [ ] Implementar estadísticas con catálogo no eliminado y buckets declarados, excluyendo lavado solo de propuestas, no posesión. Preferencias locales atómicas y reset; nunca mutan prenda ni outfit. Añadir vistas accesibles desde Hoy; gráficos con etiquetas/valores y vacío útil. Información/Conjunto dentro del detalle, con elección de foto y edición en Información; no abrir ventanas separadas ni reiniciar sesión de outfit al alternar pestaña.
- [ ] Smoke `--today-navigation-check`: navegar Hoy/estadísticas/preferencias, cambiar y reabrir default, alternar Información/Conjunto, mantener sidebar/ancho/filtros y prendas protegidas. Run smoke y filtros anteriores. Expected GREEN; texto 200 %, escalado Windows y controles alcanzables.
- [ ] Commit propios: `feat: expose desktop wardrobe statistics and local preferences`.

### Task 5: Verificación conjunta y entrega sin publicación implícita

**Files:** Create informe ignorado `artifacts/desktop-today/final-review.md`; no nuevo código para ocultar fallos.

- [ ] `dotnet build Wardrobe.sln -c Release -m:1`; `dotnet test Wardrobe.sln -c Release --no-build --logger trx --results-directory artifacts/desktop-today/final -- RunConfiguration.TestSessionTimeout=2700000`. Expected cero fallos; leer/parsear TRX, no usar conteos del plan anterior como prueba del estado nuevo.
- [ ] Smoke sintéticos `--today-check`, `--today-navigation-check`, `--primary-photo-check`, `--safe-photos-check`, `--style-check`. Node packaging/weather y syntax existentes. Serializar C# builds/tests; redirección de output de publish conserva diagnósticos. No ejecutar modos live/backup sobre datos reales.
- [ ] Una revisión fresca del conjunto del bloque, cinco Review Focus y efectos sobre web/paridad. Corregir Important/Critical con test RED/GREEN y matriz fresca; documentar limitaciones de foto real, iPhone y ubicación física. Conservar las puertas independientes de Deshacer/PG y código ajeno.
- [ ] Revisar diff/staged, commits de alcance propio si permisos lo permiten, y entregar SHA o lista de cambios no commiteados con motivo. No borrar/archivar worktree que contiene cambios ajenos. Solicitar por separado actualización de instalación y/o integración/publicación; no ejecutarlas en este plan.

## Handoff de los tres planes

Orden recomendado: A recorte y aprobación → B foto principal → C Hoy y paridad. Cada bloque entrega una función verificable sin necesitar publicar los otros. Revisar estos planes antes de ejecutar. Recomiendo ejecución **nativa** para mantener continuidad entre aprobación de fotos, resolvedor y adaptadores; se elimina el coste de nuevos implementadores por tarea y se conserva una revisión fresca al cerrar cada bloque. Alternativa: subagentes con revisión de cada tarea, más coste y más contextos. David debe aprobar los planes y elegir el método; esta documentación no inicia código ni despliegues.
