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

## Limitaciones comprobadas

Docker CLI existe pero el daemon `dockerDesktopLinuxEngine` no está disponible. `node --test deploy/oracle-free/runtime.test.mjs` no pudo ejecutar el build del contenedor por ese motivo; no se cuenta como prueba aprobada. No se instaló ni arrancó Docker.

La suite Release completa, smoke nativo, bloque de compras y revisión independiente quedan pendientes. Este registro solo recoge comprobaciones ya realizadas; se actualizará con la verificación final.
