# Hoy: registro de implementación y verificación

Fecha de trabajo: 2026-10-05. Rama aislada `design/layered-outfits-showcase`. No fusionada ni publicada por esta aprobación.

## Primer bloque: clima y propuestas propias

- Modelos y reglas: 9/9; cliente/parser/adaptador: 9/9; JS de ubicación: 3/3.
- Estado/privacidad/auth: 23/23. Borrado y leases comprobados en IndexedDB real con pestañas aisladas.
- Propuestas/editor/guardado/rotación: 41/41 pruebas web; dominio outfit/style: 169/169.
- Flujo publicado Hoy/privacidad/pairing: 13/13, `dotnet test tests/Wardrobe.Web.Tests --filter 'FullyQualifiedName~PublishedPwaOfflineTests.Hoy|FullyQualifiedName~TodayPrivacy_|FullyQualifiedName~DesktopPairing'`.
- `node --test deploy/vercel/build.test.mjs`: 4/4. `node --test tests/Wardrobe.Web.Tests/fixtures/today-browser.test.mjs`: 3/3. `node --check` para today-browser, ui y wardrobe-indexeddb: correctos.
- Captura móvil real `artifacts/today-tests/hoy-mobile.png` inspeccionada; inventario, previsión y ubicación son sintéticos. Hay fotos placeholder, no se ha cargado el inventario privado. No equivale a prueba física en iPhone.

## Decisiones de ejecución

- La matriz Release completa compartida se ejecutará tras integrar los dos bloques. Cada tarea conserva sus pruebas propietarias y regresiones antes del commit. Coste: las regresiones entre bloques se detectarían en la puerta final, no en el commit intermedio.
- `agent-browser` no está instalado: se usa el Playwright ya incluido y se inspeccionan sus capturas. Coste: no hay segunda automatización distinta de navegador; se conserva revisión independiente de código al final.
- Se incluye una corrección mínima fuera de las rutas del plan en `HttpWardrobeApiClient.EnsureSuccessAsync`: un 503 HTML/texto provocaba JsonException al navegar a Armario. Se normaliza a fallo de sincronización sin cambiar errores de autenticación válidos. Coste: el detalle malformado se sustituye por un mensaje genérico.
- Revisión independiente sobre el commit final, como exige el flujo nativo, antes de integrar/publicar. Coste: los hallazgos requieren commits adicionales y otra suite verde.
- Actualizada la expectativa heredada de navegación: exigía tres entradas, mientras que el diseño aprobado añade Inicio. Coste: ya no se exige el menú anterior; se conservan unicidad y ruta activa.

## Segundo bloque: ideas de colores

- Dominio incremental: 11/11 nuevas pruebas; regresión gap/outfit/color/style 46/46. Casos de 1.000 prendas no vacuos, sin recortar el pool interno, <=216 búsquedas y <=64 parejas por Step.
- Estado/presentación: 9/9; con regresión editor/fichas 19/19. Revalidación de versión y edición semántica de misma versión, cancelación, logout, ocultación efímera y modal no guardable.
- Navegador publicado: 6/6 para ideas, foco, navegación durante análisis, modo offline, borrador y logout en otra pestaña. 503 de texto/HTML reproducido y corregido; 6/6 transporte/sync.
- Capturas de tarjetas/modal inspeccionadas a 390 px y texto 200 %/viewport corto; pruebas geométricas a 360/390/768/apaisado. Fotos y datos sintéticos, sin inventario privado. Cero errores JS de aplicación en los flujos del bloque (errores de red simulados excluidos).
- Build Release: 0 advertencias, 0 errores. Smoke nativo estándar `--style-check` PASS con sandbox sintético. Node packaging 4/4, today-browser 3/3 y tres checks JS correctos.

## Limitaciones comprobadas

Docker CLI existe pero el daemon `dockerDesktopLinuxEngine` no está disponible. `node --test deploy/oracle-free/runtime.test.mjs` no pudo ejecutar el build del contenedor por ese motivo; no se cuenta como prueba aprobada. No se instaló ni arrancó Docker.

## Matriz Release completa

`dotnet test Wardrobe.sln -c Release --no-build --logger trx --logger 'console;verbosity=normal' --results-directory artifacts/today-tests -- RunConfiguration.TestSessionTimeout=2700000`: 716/716 (302 dominio, 81 API, 10 contratos, 323 web), cero omitidas. La primera pasada detectó únicamente la expectativa heredada de tres destinos; tras actualizarla y verla pasar, se repitió la suite completa y quedó verde. TRX en `artifacts/today-tests`.

Build Release sin advertencias/errores; Node packaging 4/4, today-browser 3/3, sintaxis de tres JS correcta y smoke nativo estándar PASS. Docker sigue sin daemon, por lo que el contenedor no se cuenta como aprobado. No se ha probado un iPhone físico ni el inventario de producción.

## Revisión independiente

Hegel, contexto fresco gpt-6-astra/xhigh, revisó `82c307b..4b9b32e`, incluidos los cambios previos del test-host. Confirmó los 716 resultados TRX, aislamiento HTTP, leases transaccionales, editor exacto y análisis acotado/no persistible. No halló Critical. Veredicto original: **With fixes**.

- #1 Important: una pestaña abierta conserva clima de ayer/futuro al recuperar foco si no cambia la generación; reproducido en export aislado. Se acepta para corregir.
- #2 Important: falta informar antes de activar que Automática obtiene otra posición cada vez que se abre Hoy. Se acepta para corregir.
- #3 Minor en revisión, regraduado Important: inventario totalmente pendiente no ofrece revisar metadatos y deja inutilizable el bloque con ropa legacy. Se corregirá.
- #4 Minor pospuesto: sin previsión cacheada, falta mostrar el texto offline específico. No inventa clima ni bloquea el armario.
- #5 Minor en revisión, regraduado Important: al cerrar una ficha abierta desde un ejemplo se pierde contexto/scroll/foco. Se corregirá.
- Cobertura menor pospuesta: fixture adicional heterogéneo de 1.000 prendas; el existente es no vacuo, cumple presupuesto y responde a navegación, sin fallo de rendimiento demostrado.

### Decisiones sobre aspectos no juzgados

- Cambios nativos/notas ajenos: preservados fuera de la revisión; su futura integración necesita revisión propia.
- iPhone/teclado real/inventario y GPS privados: solo afirmar prueba sintética Chromium; Safari/hardware permanecen sin verificar.
- Contenedor: no contar un éxito inexistente; falta verificarlo con Docker disponible.
- Open-Meteo vivo/CORS: las interceptaciones no prueban disponibilidad real; errores de proveedor deben dejar utilizable la copia local.
- Descubrimiento exhaustivo: conservar muestreo aprobado; puede omitir combinaciones y la copia no promete ausencia exhaustiva.
- Aislamiento/impermeabilidad: no inventar garantías técnicas; las propuestas no certifican protección.
- Dispose concurrente del test-host: mantener propiedad única sin nuevo consumidor concurrente; futuros consumidores necesitan su propia prueba.

## Correcciones y matriz final — 2026-10-06

La única pasada de correcciones está terminada. Cada hallazgo importante se reprodujo antes de implementar su corrección:

- #1: `ForegroundRevalidatesDayAgeAndRollbackWithoutGpsHttpOrWrites` (cambio de día, 24 h y reloj hacia atrás), `ForegroundReadFinishingAfterLeaveCannotPublishDifferentZone` y `HoyForegroundUpdatesDayAndRejectsYesterdayWithoutAnotherLocationOrRequest` RED→GREEN. Al volver al primer plano se revalida día/edad/zona sin GPS, HTTP ni escritura. Confianza automática limitada a la visita actual; fecha de cabecera actualizada.
- #2: `HoyAutomaticDisclosureIsVisibleBeforeConsentAndAfterActivation` RED→GREEN. Información visible antes de activar y modo automático visible después.
- #3: `EntirelyPendingWardrobeOffersReviewEvenWithoutDerivedCandidates` (color, estilo o ambos pendientes) y `GapEntirelyPendingWardrobeOffersRealReviewLinksWithoutPurchaseIdeas` RED→GREEN. Ofrece revisar piezas reales aunque no pueda derivar candidatos; no fabrica compras ni modifica inventario.
- #5: `GapWitnessModalCannotSaveAndRestoresFocus` y `GapGarmentReturnUsesSectionWhenOriginIsGone` RED→GREEN. La ficha vuelve a la tarjeta de origen; si desaparece, al encabezado de la sección. Callback contextual opcional compatible con el callback anterior.

Pruebas dirigidas: 47/47 web, 192/192 dominio. Matriz fresca después de todos los cambios: **728/728**, 305 dominio + 81 API + 10 contratos + 332 web, cero fallidas/omitidas. Comando Release completo idéntico al apartado anterior; cuatro TRX de `2026-10-06_13_08` (segundos 16, 17, 18 y 19) en `artifacts/today-tests`. Suite web: 16,9732 minutos.

`dotnet build Wardrobe.sln -c Release -m:1`: cero errores/advertencias. Node packaging 4/4 y today-browser 3/3; los tres `node --check` correctos. Smoke nativo estándar `--style-check` PASS, únicamente sandbox sintético; prueba realizada sobre la copia actual que conserva cambios nativos ajenos, no incorporados al commit. Docker sigue sin daemon; no se cuenta como aprobado. Captura móvil `hoy-weather.png` actual inspeccionada, con modo automático visible y datos sintéticos. Un intento adicional de consulta pública desde terminal no produjo un cuerpo JSON utilizable y no se cuenta como prueba de disponibilidad/CORS.

No hubo segunda revisión ni segunda pasada de correcciones. Sin Important/Critical pendientes; los dos menores permanecen aplazados. No fusionado, subido ni publicado: David decide la integración.

La limpieza del export aislado del revisor fue rechazada por la política del entorno; no se intentó otra vía. Queda `C:/Users/David/AppData/Local/Temp/wardrobe-readonly-review-220539c4642940cb9e08fc1a1727ccdf`, solo código del commit y artefactos sintéticos, sin inventario privado. Coste: espacio temporal hasta limpieza autorizada/permitida.

## Integración local autorizada — 2026-10-06

David eligió la opción 1: fusionar localmente con `main`. `origin/main` se comprobó al día en `7eddb3b`; la fusión `7a9c4a4` incorporó `design/layered-outfits-showcase` sin conflictos. El árbol fusionado coincidía exactamente con `fc858e8` antes de añadir este registro, y se volvió a verificar desde el checkout principal, no desde la copia aislada.

- Build Release: 0 errores y 0 advertencias.
- Suite Release completa: **728/728**, 305 dominio + 81 API + 10 contratos + 332 web; cero fallidas/omitidas. Suite web: 17,3720 minutos. Cuatro TRX y logs en `artifacts/today-merge-tests`; comando completo igual al de la matriz final, con esa carpeta de resultados.
- Node packaging 4/4, today-browser 3/3 y los tres checks de sintaxis JS correctos.
- Smoke de escritorio estándar `--style-check` PASS desde `main`, únicamente sandbox sintético.

Los archivos locales ajenos del checkout principal y las modificaciones nativas de la copia aislada se conservaron. No se eliminó esa copia ni su rama: está en una ubicación gestionada externamente y contiene trabajo sin commit. No se hizo push ni despliegue; la web publicada no cambia por esta fusión local.
