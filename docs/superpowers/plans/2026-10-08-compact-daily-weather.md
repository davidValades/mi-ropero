# Compact Daily Weather Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Mostrar en Hoy un resumen visual del día y franjas bajo demanda, orientando capas según las horas restantes.

**Architecture:** Ampliar el modelo compartido de tiempo con propiedades opcionales, parsear pronóstico diario/horario real y calcular franjas mediante la zona del pronóstico. Mantener caché y privacidad existentes. Separar resumen compacto y detalle accesible sin escribir nada en el catálogo ni cambiar los filtros de estilo/color.

**Tech Stack:** .NET 10/C#, Wardrobe.Today compartido, Blazor WASM, Open-Meteo, xUnit y Playwright existentes.

**Spec:** `docs/superpowers/specs/2026-10-08-outfit-laundry-daily-weather-design.md`

## Global Constraints

- Mañana (06:00–12:00), Tarde (12:00–20:00) y Noche (20:00–24:00), hora local del pronóstico.
- Mostrar «Ahora» solo como dato secundario. Mínima/máxima y condición diaria protagonizan el resumen.
- Nunca inventar franjas. Identificar claramente pronósticos guardados o desactualizados.
- Mantener consentimiento explícito, zona aproximada de 0,1° y caché independiente del inventario.
- No incorporar IA, nuevos proveedores, analítica ni tareas programadas.
- Implementar en copia aislada; no publicar ni modificar datos personales durante pruebas.

## Review Focus

1. Array horario con longitud distinta de time o dato fuera de rango: conservar resumen diario válido y omitir detalle no fiable (tarea 1).
2. Dos instantes corresponden a la misma hora local por cambio de horario: no asumir 24 entradas ni perder su identidad UTC (tarea 1).
3. La mínima ya pasó de madrugada: no obligar abrigo pesado para una tarde cálida (tarea 2).
4. ForecastSnapshot antiguo se deserializa con constructores estrictos: no invalidar ni sobrescribir bytes del caché (tarea 1).
5. Cambio de dispositivo/ciudad durante descarga o detalle abierto: no presentar tiempo de otro perfil como vigente (tareas 2–3).

## Mapa de archivos e interfaces

Modificar `src/Wardrobe.Today/WeatherModels.cs`: mantener el constructor actual de ForecastSnapshot y añadir propiedades init opcionales `int? DailyWeatherCode`, `double? DailyWindMaxKmh`, `IReadOnlyList<HourlyWeatherPoint>? Hourly`. `HourlyWeatherPoint(DateTimeOffset InstantUtc, double? TemperatureC, double? ApparentC, int? WeatherCode, double? RainProbability, double? WindKmh)`.

Crear `src/Wardrobe.Today/DailyWeatherSummary.cs`: `enum WeatherPeriod { Morning, Afternoon, Night }`, `WeatherPeriodSummary(WeatherPeriod Period, double? MinC, double? MaxC, int? WeatherCode, double? RainProbability, double? WindMaxKmh)`, `DailyWeatherSummary.BuildPeriods(ForecastSnapshot forecast) -> IReadOnlyList<WeatherPeriodSummary>`. Convertir instantes con TimeZoneInfo por ID IANA del proveedor; zona desconocida impide detalle, no usa la zona del PC como sustitución silenciosa.

Fuente técnica: https://open-meteo.com/en/docs . El código diario es la condición más severa; no representa duración ni predominancia. Consultar `timeformat=unixtime` para identificar horas repetidas; esto también cambia daily.time y current.time, por lo que el parser debe admitir y validar ambos formatos, no solo el array horario.

### Tarea 1: Datos diarios/horarios y caché compatible

**Files:** Modificar `src/Wardrobe.Today/WeatherModels.cs`, `OpenMeteoWeatherClient.cs`, `OpenMeteoParser.cs`; crear `DailyWeatherSummary.cs`. Ampliar `tests/Wardrobe.Web.Tests/OpenMeteoWeatherClientTests.cs`, `DesktopWeatherCacheShapeTests.cs`, `TodayWeatherStoreTests.cs`; crear `DailyWeatherSummaryTests.cs`.

**Interfaces:** Produce los tipos anteriores. Mantiene ParseForecast(string json, WeatherArea area, DateTimeOffset downloadedAt) y el contrato IWeatherClient. Ni IndexedDB ni FileTodayWeatherStore necesitan migración destructiva.

- [ ] Escribir `DailyCodeDoesNotUseCurrentCode`, `PeriodsUseForecastTimezone`, `RepeatedLocalHourKeepsDistinctInstants`, `MissingHourlyLeavesDailySummary`, `MalformedHourlyDoesNotEraseDaily` y `LegacyForecastCacheRoundTrips`. Assertions: current=0 y daily=61 producen icono diario=61; array mal formado deja Hourly null con MinC/MaxC intactos; cache antiguo conserva valores y no requiere claves nuevas.
- [ ] Ejecutar `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --filter "FullyQualifiedName~Weather|FullyQualifiedName~OpenMeteo"`; confirmar RED.
- [ ] Añadir daily weather_code y wind_speed_10m_max; hourly temperature_2m, apparent_temperature, weather_code, precipitation_probability, wind_speed_10m; conservar current y forecast_days=1/timezone=auto, unidades actuales. Usar timeformat=unixtime.
- [ ] Para UNIX: tratar timestamps como instantes UTC, convertir a la zona IANA para día/buckets; no sumar offset fijo a horas para suplir DST. Para respuestas ISO antiguas: conservar parser previo de daily/current y resolver horas ambiguas mediante TimeZoneInfo en orden temporal, descartando detalle si no puede establecerse correspondencia fiable.
- [ ] Validar unidades, rangos existentes, longitudes y finitud por sección. Datos diarios inválidos rechazan pronóstico; hourly opcional inválido se omite, sin fabricar valores. Agrupar puntos reales por intervalos semiabiertos [06,12), [12,20), [20,24); extrema/lluvia/viento solo de valores presentes; para código de franja usar prioridad WMO explícita tormenta>nieve>lluvia>niebla>nubosidad>despejado, no máximo numérico arbitrario. No rellenar horas inexistentes.
- [ ] Repetir filtros y suites de stores/privacy/paridad compartida. Commit `feat: add backward-compatible daily and hourly weather`.

### Tarea 2: Orientación térmica del resto del día

**Files:** Modificar `src/Wardrobe.Today/TodayWeatherRules.cs`, `TodayWeatherCoordinator.cs`, `TodayOutfitService.cs`; ampliar `tests/Wardrobe.Web.Tests/TodayWeatherRulesTests.cs`, `SharedWeatherCoordinatorTests.cs`, `TodayOutfitServiceTests.cs`, `SharedTodayParityTests.cs`.

**Interfaces:** Añadir `BuildContext(ForecastSnapshot forecast, bool isSaved, DateTimeOffset now)`; mantener overload anterior como compatibilidad si hay consumidores, delegando con un instante explícito documentado. Coordinator siempre pasa su TimeProvider.GetUtcNow(). Consumidores reciben TodayClimateContext ya existente.

- [ ] Escribir `PastDawnMinimumDoesNotForceColdAfternoon`, `FutureCoolingOffersOptionalLayer`, `PreviousDayCannotGuide`, `NoHourlyDoesNotInventLaterCooling`, `ChangedIdentityDoesNotReuseClimate`. Ejemplo: a las 14:00 local, madrugada=8°C, tarde=24°C, noche=22°C => Band Mild y CoolLater false; tarde=24°C/noche=12°C => Mild y CoolLater true.
- [ ] Ejecutar filtro TodayWeather/TodayOutfit y constatar RED antes de implementar.
- [ ] Elegir temperatura representativa como mediana de sensación válida (o temperatura) de horas restantes entre max(06:00, ahora) y 20:00; después de 20:00, restantes hasta 24:00. Frío <12, fresco <20, templado <27, calor >=27, umbrales existentes. Sin puntos útiles: punto actual si pertenece al día, después media de extremos diarios con identificación de aproximación; si faltan ambos, ThermalBand.None.
- [ ] CoolLater solo cuando la banda representativa sea Mild/Hot y haya temperatura futura <14°C fuera del tramo representativo. Lluvia/viento: umbrales actuales 60%/35 km/h, usando máximos diarios para avisos del día; no confundir probabilidad con duración. Revalidar fecha/zona y frescura con las reglas actuales antes de guiar outfits; mantener consultas/redondeo/consentimiento y protección de identidad.
- [ ] Repetir pruebas de paridad web/escritorio y recomendaciones de estilo/capas; commit `feat: guide outfits with remaining-day weather`.

### Tarea 3: Hoy minimalista y detalle accesible

**Files:** Modificar `src/Wardrobe.Web/Components/WeatherCard.razor`, `TodayDashboard.razor`, `wwwroot/css/app.css`. Crear `WeatherDetails.razor` y `tests/Wardrobe.Web.Tests/PublishedDailyWeatherTests.cs`; ampliar `PublishedTodayTests.cs`, `PublishedTodayPrivacyTests.cs`, `PublishedTodayNavigationTests.cs`.

**Interfaces:** WeatherCard conserva Display y acciones del estado TodayWeatherState. WeatherDetails recibe `[Parameter] WeatherDisplay Display` y `[Parameter] EventCallback OnClose`; administra controles de ciudad/actualización/olvido existentes, sin pedir posición al abrir el detalle. Integrar con el patrón modal existente (foco, Escape, retorno al botón, scroll móvil).

- [ ] Escribir tests publicados con respuesta de tiempo sintética: resumen contiene zona y mínima/máxima, no temperatura actual dominante; detalle muestra las tres franjas y «Ahora» secundario; cerrar devuelve foco; cache antiguo informa ausencia de franjas; ubicación denegada no bloquea armario; proveedor caído no elimina pronóstico guardado.
- [ ] Ejecutar filtro PublishedDailyWeather y confirmar RED.
- [ ] Implementar resumen pulsable de dos líneas, icono SVG del sistema existente basado en DailyWeatherCode y no WeatherCode actual. Sin código diario usar icono neutro, no inventarlo. Avisos cortos «Lluvia», «Viento», «Refresca después»; estado «Guardado»/«Desactualizado» cuando corresponda. Atribución Open-Meteo visible y privacidad dentro del detalle.
- [ ] Sin zona elegida: bloque corto «Elige tu zona»; en detalle explicar ubicación aproximada antes del botón de consentimiento. Mantener selección manual como alternativa. Hoy/date y fotos se priorizan, no añadir nuevos widgets ni textos explicativos largos.
- [ ] Verificar 320/390/768/1280 px, teclado, foco/Escape y scroll; capturas con datos sintéticos. Ejecutar `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release`, `dotnet test Wardrobe.sln -c Release` y smoke `--today-check`, `--today-navigation-check` en salida limpia. Revisar la rama completa con revisión independiente disponible.
- [ ] Commit `feat: simplify Today with compact daily weather`. Mantener publicación como paso separado autorizado.

## Entrega y orden

Este bloque no depende de los contratos del lavado y puede verificarse separado; implementarlo después del plan de lavado para simplificar la revisión. Entregar evidencia de datos diarios/horarios, caché antigua, permisos, estados offline y UI móvil. No prometer pruebas físicas de GPS/iPhone si solo se usaron dobles de test. Publicar únicamente después de revisión y autorización, manteniendo el orden API primero cuando también se entregue lavado.
