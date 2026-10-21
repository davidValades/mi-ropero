# Integración del avance de escritorio

El usuario solicita el 21 de octubre fusionar y subir la rama **antes** de continuar el roadmap. Esta integración conserva el estado de avance: no declara terminada la modernización ni activa el ejecutable del acceso directo.

## Alcance

- Integra la galería adaptable, las miniaturas persistentes, el arranque diferido, Hoy retenido, Mis outfits visual, Ajustes y el compositor dividido.
- Conserva el código nativo WPF, los datos locales, la política de lavado y la sincronización existentes. No contiene fotografías personales, bases de datos, credenciales ni binarios de publicación.
- No modifica workflows, PostgreSQL ni código web. El push a `main` puede activar el despliegue automático ya configurado; no se configura otro despliegue ni se ejecuta manualmente el workflow de Windows.
- Los archivos locales ajenos a este trabajo y los artefactos de pruebas se conservan sin añadirlos a Git. La copia de trabajo se mantiene porque el usuario pide continuar después de integrar.

## Verificación previa

Build Release y gate completo de escritorio con 21 grupos PASS, salida 0: `artifacts/desktop-gallery-preview/premerge-build.log` y `premerge-release-gate.log`. Las pruebas usan catálogos sintéticos o copias desechables; no escriben en el inventario del usuario.

Dominio: **545 correctas, 0 fallidas, 0 omitidas**, excluyendo únicamente la prueba de presupuesto temporal que se ejecuta separada, como en CI. Contratos: **37 correctas, 0 fallidas, 0 omitidas**. Registros `premerge-domain.log`, `premerge-contracts.log` y `premerge-search-performance.log`.

Las mediciones del paquete y las revisiones de cada bloque se documentan en los informes de galería, vistas diarias y compositor. Persisten avisos previos de seguridad de ImageSharp 3.1.12; no se han silenciado ni se interpreta una compilación correcta como ausencia de vulnerabilidades.

## Pendientes conocidos

La retención de las demás rutas, la sesión de lectura compartida, las mediciones visuales/DPI y la activación reversible siguen pendientes. El objetivo de navegación caliente de 200 ms no está demostrado por mediciones UIA/input-idle.

Menor aplazado: un outfit eliminado puede mostrarse en los pendientes mediante su identificador en lugar de nombre/fotos. No se altera ni descarta su operación de sincronización.

## Revisión final de integración

Se revisaron las interacciones entre los bloques, sin volver a revisar las correcciones ya cubiertas de galería, Hoy o compositor. Se reprodujo el fallo de salir desde Ajustes a Favoritas o desde su calendario a una prenda: el destino seguía oculto porque conservaba el propietario de página de Ajustes. Ambas rutas ahora navegan explícitamente a Armario antes de presentar su contenido.

También se reprodujo que las tres secciones desplegables de estadísticas no mostraban texto: el template perdía el encabezado. Se trata como un fallo de usabilidad funcional —no se puede identificar qué sección se abre—, no solo de decoración; queda corregido y probado con texto realmente renderizado.

| Requirement | Evidence |
|---|---|
| Favoritas abre la galería desde Ajustes con sidebar compacto | `FavoritesFromSettingsShowsTheRequestedFavoriteGallery` |
| La prenda del calendario sustituye correctamente Ajustes | `CalendarGarmentFromSettingsShowsTheActualGarmentDetail` |
| Los desplegables identifican categoría, paleta y marcas | `StatisticsDisclosureDisplaysItsCaption`, casos literales para las tres etiquetas |
| La navegación no altera la cola de inventario | `ReviewedNavigationDoesNotQueueAnInventoryChange` |

Los tres escenarios fallaron antes de corregir producción y pasaron después mediante `Wardrobe.App.Smoke.exe --integration-review-check favorites|calendar|statistics`. Se incorporan al gate completo; registros `integration-*-red.log` y `integration-*-green.log`. No se pidió otra revisión de esas mismas correcciones.

La repetición completa tras las correcciones terminó con **24 bloques PASS**, salida **0**, en `premerge-fixed-release-gate.log`. La prueba de presupuesto temporal ejecutada aparte también terminó con **1 correcta, 0 fallidas y 0 omitidas**: dominio suma 546 y contratos 37. La fusión prevista es fast-forward, sin resolver contenido distinto; se comprobará que `main` tiene el mismo árbol y se compilarán/ejecutarán allí las tres regresiones de integración antes del push.

Lo que el revisor dejó sin juzgar se mantiene explícito: la sesión compartida, retención de rutas restante, DPI, presupuestos finales y activación siguen pendientes; su exclusión no autoriza presentarlos como terminados. El comportamiento previo de refresco tras sincronización no se atribuye a esta entrega y no se cambia para conseguir un PASS. La nube real no se verifica con pruebas locales; fotos/credenciales/producción no se tocan. El menor conocido del outfit eliminado permanece aplazado sin ocultar su operación pendiente.

La comprobación del resultado fusionado y los identificadores remotos se registran al terminar esos pasos. No se eliminan la rama ni la copia de trabajo durante esta entrega intermedia.
