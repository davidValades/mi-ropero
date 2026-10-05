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

Revisión independiente de la rama pendiente; no fusionar ni publicar antes de su resultado y de la decisión de David.
