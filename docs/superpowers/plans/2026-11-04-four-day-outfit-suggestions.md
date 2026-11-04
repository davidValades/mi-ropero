# Four-day outfit suggestions implementation plan

> **For agentic workers:** Use superpowers:executing-plans. Steps use checkbox syntax for tracking.

**Goal:** Proponer ropa para hoy y los tres días siguientes, sin guardarla, en calendario e Inicio.

**Architecture:** Operación meteorológica de cuatro días independiente del contrato diario. Servicio de propuestas web temporal y componente compartido para calendario e Inicio; el registro de uso usa el flujo existente.

**Tech Stack:** .NET 10, Blazor WebAssembly, Wardrobe.Today, xUnit/VSTest y Playwright.

**Spec:** docs/superpowers/specs/2026-11-04-four-day-outfit-suggestions-design.md

## Global Constraints

- No crear outfits, planes ni usos al consultar o cambiar propuestas.
- Solo «Me lo pongo hoy» registra uso y lavado selectivo; conservar deshacer e idempotencia.
- No tocar workflows, autenticación, API ni los cambios de escritorio pendientes.
- No commit sin confirmación del usuario.
- Previsión y fechas locales válidas; nunca usar el tiempo actual para fingir el de otro día.

## Review Focus

- Cambio de día entre abrir y confirmar: exigir hoy de nuevo.
- Cambio de dispositivo o zona mientras se descarga: descartar respuesta anterior.
- Catálogo pequeño: explicar falta de alternativas sin inventar ropa ni forzar repeticiones incompatibles.
- Uso real o lavado posterior a generar: revisar disponibilidad al registrar.
- Error/red ausente: armario e historial disponibles, previsión ausente identificada.

## Task 1: Cliente meteorológico

Files: Wardrobe.Today/IForecastWindowClient.cs, OpenMeteoWeatherClient.cs y parser; adaptador web; tests OpenMeteoForecastWindowTests.cs.

Interface: Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area, CancellationToken ct).

- [x] Pruebas RED: cuatro fechas y sus valores, horas de cada fecha, unidades inválidas y cambio de zona.
- [x] Añadir la operación sin cambiar GetForecastAsync diario.
- [x] Pruebas GREEN y compatibilidad diaria.

## Task 2: Propuestas temporales

Files: Wardrobe.Web/Today/FourDayOutfitService.cs y tests FourDayOutfitServiceTests.cs.

Interfaces: `LoadForecastAsync(TodayWeatherRecord, DateOnly, CancellationToken)` devuelve `ForecastWindowResult`; `GenerateAsync(LocalWardrobeState, DateOnly, ForecastWindowResult, OutfitOccasion, IReadOnlyDictionary<DateOnly,int>?, CancellationToken, TodayOutfitProposal? = null)` devuelve las cuatro tarjetas. `ForecastPreviewClock` aporta el instante de disponibilidad de una edición futura sin alterar el reloj del registro de uso.

- [x] Pruebas RED por fecha, consulta sin mutación, lavado por categoría, disponibilidad futura, falta de datos y cancelación.
- [x] Implementar caché temporal por dispositivo/zona y generación secuencial con diversidad.
- [x] Pruebas GREEN, sin escrituras persistidas.

## Task 3: Calendario e Inicio

Files: FourDayOutfitSuggestions.razor(.cs/.css), ForecastDayCard.razor, WearLookCalendar.razor(.cs), Outfits.razor, TodayDashboard.razor y Program.cs.

- [x] Prueba RED de la ventana de cuatro días y del botón solo para hoy.
- [x] Mostrar día destacado y siguientes compactos; Inicio añade futuros compactos sin duplicar el conjunto de hoy.
- [x] Cambiar combinación y editar mediante el editor existente; wear directo conserva el flujo de revisión/deshacer.
- [x] Integrar eventos de actualización de catálogo y zona, cancelación al salir.

## Task 4: Verificación y revisión

- [x] Suite web afectada y regresiones del tiempo y uso; revisar TRX.
- [x] Playwright de web publicada localmente: consulta sin outbox, uso sin guardar, futuro sin wear, móvil sin desbordamiento.
- [x] Revisión independiente y corrección de problemas relevantes.
- [x] Documentar resultados, capturas y límites; no fusionar ni publicar sin autorización.
