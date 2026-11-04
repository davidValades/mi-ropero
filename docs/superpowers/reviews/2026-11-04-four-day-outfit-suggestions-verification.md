# Verificación de propuestas de cuatro días

Rama: `codex/four-day-proposals`, base `2c346fd`. Este informe recoge la verificación previa a la publicación; no se han alterado prendas ni usos reales durante las pruebas.

## Comportamiento

- Calendario: hoy y los tres días siguientes; el día seleccionado muestra una propuesta destacada y los otros tres aparecen como tarjetas pequeñas.
- Inicio: conserva Ideas para hoy y añade tres propuestas futuras pequeñas con acceso al calendario.
- Consultar, cambiar o abrir propuestas no crea outfits, planes, usos ni pendientes de sincronización. Guardar sigue siendo una acción explícita del editor.
- Solo hoy permite registrar uso. Se conserva el flujo existente de disponibilidad, lavado selectivo, idempotencia y Deshacer.
- Las propuestas futuras usan la previsión de su fecha y una simulación temporal del lavado. Las prendas reales se conservan.

## Evidencia comprobada

`forecast-current-final.trx`: **667/667**, cero omitidas. Incluye todas las pruebas web no publicadas y cinco flujos de navegador de esta función.

| Requisito | Prueba |
| --- | --- |
| Cuatro fechas sin guardar outfits ni usos | `FourDaysAreSuggestionsWithoutChangingOutfitsWearLaundryOrOutbox` |
| Valores meteorológicos y horas de cada fecha | `ParseFourDayForecastPreservesDailyValuesAndLocalHourlyBuckets` |
| Diversidad y lavado únicamente simulado | `SuggestedShirtsAreNotReusedDuringSimulatedFourDayLaundry` |
| Liberación real antes de una fecha futura | `RealLaundryBecomesEligibleOnlyAfterItsActualReleaseInstant` |
| Uso parcial real sin reservar otra camiseta | `PartialActualWearDoesNotReserveAnAdditionalUnwornShirt` |
| Recuperar uso existente y respetar la nueva zona | `RemountRecoversActualWearAndKeepsWeatherFromTheCurrentZone` |
| Previsualizar disponibilidad futura | `FuturePreviewUsesItsOwnLaundryAvailabilityWithoutEditingTheGarment` |
| Dispositivo y fecha originales al registrar | `ForecastSuggestionCannotRecordWearAfterItsOriginalDeviceChanged`, `ForecastSuggestionCannotRecordUseForADifferentDay` |
| Calendario y edición futura sin botón de uso | `ForecastCalendarShowsFourDaysAndFutureEditorCannotRegisterWear` |
| Tarjetas pequeñas, uso sin guardar y Deshacer | `CalendarWearIsUnsavedSelectiveAndUndoableWhileHomeShowsThreeSmallFutureCards` |
| Cambio de día, también desde fecha histórica | `CalendarRolloverSelectsNewTodayAndRetainsThreeCompactDays`, `HistoricalCalendarStillUpdatesItsForecastWindowAfterMidnight` |
| Cierre de sesión entre pestañas | `CrossTabSignOutRemovesCalendarSuggestionsAndOpenEditor` |
| Caché válida al cruzar medianoche sin red | `MidnightKeepsThreeOverlappingForecastsOffline` |

Navegador: web publicada en un servidor local de pruebas, Chromium con pantalla 390 × 844 y entrada táctil. Se comprueban tres columnas, dimensiones de tarjetas y ausencia de desbordamiento. Las peticiones reales del navegador para cuatro días excluyen cookies, autorización, referer e identificadores del armario.

Node: las **9/9** pruebas de rutas y empaquetado de Vercel pasaron. No se han modificado workflows.

## Revisión independiente

Un revisor independiente examinó identidad, medianoche, disponibilidad futura, uso parcial, caché y cierre de sesión. Se corrigieron sus hallazgos, se añadieron regresiones y su última revisión estática no encontró problemas pendientes en esos flujos.

## Límites y ejecución completa

- No se ha probado en un iPhone físico ni en Safari; no se presenta Chromium como prueba de esos entornos.
- La caché de previsión extendida es temporal, por dispositivo y selección de zona. Al reiniciar sin red se conserva la política existente de mostrar ausencia de previsión cuando no haya datos válidos.
- Las capturas usan un catálogo de prueba con fotos ficticias; los placeholders no describen las fotos del inventario real. No se han leído ni alterado prendas de producción.
- Una ejecución de toda la suite se interrumpió mientras aún se incorporaban las últimas correcciones; **no se declara una pasada completa de toda la suite web**. Detectó comprobaciones antiguas de enlaces que todavía exigían «Entrar con passkey». Se reprodujeron en la base publicada y se actualizaron al enlace actual «Entrar», comprobando también `/signin`.
- La advertencia NU1903 de `Microsoft.AspNetCore.Components.WebAssembly.Server` 10.0.13 ya aparecía en la base. No se ha cambiado esa dependencia ni el código de autenticación como parte de esta función.

La pasada adicional `forecast-browser-regressions-final.trx` terminó con **67/67**, cero omitidas: tiempo diario, retorno al primer plano, acceso revocado frente a servidor caído, cierre de sesión con sincronización en curso, acceso con contraseña y uso rápido sin guardar. Esta pasada contiene algunas pruebas también incluidas en la anterior; no se suman como un total de casos únicos.

El usuario confirmó el commit, la fusión en main y la publicación el 04-11-2026. El resultado de la entrega se recoge en el recibo local ignorado `artifacts/four-day-proposals/release.json`, después de comprobar el despliegue real.

## Comprobación de entrega

La selección combinada de entrega ejecutó 699 casos: 698 pasaron y uno leyó el estilo de una tarjeta que se estaba reemplazando al llegar la previsión. Se corrigió únicamente la espera de esa prueba: espera los datos meteorológicos finales y usa una aserción de CSS con reintentos del localizador. La prueba afectada pasó de nuevo en `forecast-release-layout.trx` (1/1); el código de la aplicación no cambió. Las nueve comprobaciones Node también volvieron a pasar. No quedan fallos conocidos en esta selección; no se presenta como una pasada completa de toda la suite.
