# Primera entrega de ficha web — verificación

Fecha: 2026-10-05. Rama de trabajo: `design/layered-outfits-showcase`, base `60be995`.

## Estado

Implementación verificada y fusionada en `main` como `0b76f8c` tras la autorización de David y el cambio a acceso pleno. Vercel publicó esa versión correctamente. La comprobación de producción detectó un fallo de arranque en Render por ausencia de `Europe/Madrid` en la imagen Alpine; la API anterior permanece activa. La publicación conjunta sigue pendiente de corregir y verificar ese contenedor. Los intentos bloqueados de las secciones históricas no describen el estado actual.

La autorización anterior para continuar con comprobaciones estáticas no convertía las pruebas no ejecutadas en pruebas aprobadas. La nueva autorización incluye integración y publicación, sujetas a las comprobaciones funcionales en GitHub; no cambia la evidencia histórica que se documenta a continuación.

## Estado actual — comprobación con acceso pleno, 2026-10-05

Tras el cambio de permisos indicado por David, las restricciones de MSBuild/testhost han desaparecido. Se retoma la integración/publicación ya autorizada mediante Git normal; los intentos bloqueados que figuran abajo son históricos, no resultados de esta nueva ejecución.

- Build real completo de `Wardrobe.sln`, Release: exit 0, 0 advertencias/errores (38,84 s). Repetido después de las correcciones: exit 0, 0 advertencias/errores (14,60 s).
- Primera suite completa: Contracts 10/10, Domain 291/291, API 80/81 y Web 237/248. Esta primera ronda es **roja**, no una aceptación de publicación.
- Cuatro incompatibilidades de fixtures se corrigieron sin debilitar los contratos de producto: Restore explícito al recuperar una prenda eliminada; recarga de WearVersions pasando por IndexedDbWardrobeStore real (su DTO persistido convierte el set en array); retención de un outfit rechazado en ChangeReviews, sin reenvío automático desde la outbox, comprobada también tras recarga; y simulación de medianoche cambiando el valor de un reloj estable, no la identidad de la función JS que Blazor ya había cacheado. El refresco real del día pasó después de corregir la fixture. La hipótesis inicial de un fallo por guardado simultáneo no se confirmó y su cambio especulativo se retiró.
- Las regresiones de navegador reprodujeron solapamiento de cabecera/barra con texto 200% y menú fuera del viewport tras rotación. La cabecera deja de ser fija solo cuando no hay espacio útil suficiente; el scroll-padding usa su altura real; los avisos largos de la barra siguen legibles con scroll; el menú se limita al viewport visible aunque el botón quede fuera. La cabecera general permite reflow para no desbordar al aumentar el texto.
- La prueba corregida LegacyDeleteAndRestoreKeepStyle pasó: 1/1. Primera ronda acotada Web 31/33; diagnóstico posterior 4/5, incluido refresco de medianoche. El único caso todavía rojo fue el desbordamiento general a 768 px, no un solapamiento del modal. Se corrige el reflow antes de la suite final.
- Smoke sintético `--style-check`: exit 0. El intento adicional `--style-regression-check` encontró `Base picker offers every available supported category`: assertion del bloque nativo preexistente que no incluye Bañador, mientras su selector sin commit sí lo permite. Ese bloque no se incorpora ni se altera en esta entrega web; el smoke de publicación usa el flujo sintético soportado. No se tocó la base de datos instalada.
- Node: 4/4 tests de empaquetado; comprobaciones de sintaxis JS y diff sin errores.

### Verificación final verde

- Build completo final Release: exit 0, 0 advertencias/errores (6,39 s).
- `dotnet test Wardrobe.sln --configuration Release --no-build`: exit 0. Contracts **10/10**, Domain **291/291**, API **81/81**, Web **248/248**: **630 pruebas aprobadas, cero fallos y cero omisiones**. La parte Web tardó 14 min 23 s e incluyó las fixtures publicadas, guardados offline, conflictos, colores, uso diario, fotos de estudio, capas, rotación y variación selectiva.
- Node volvió a pasar **4/4**; sintaxis JS y comprobación de diff staged sin errores.
- Se inspeccionaron las capturas reales de las fixtures con texto ampliado, incluyendo tablet: modal y barra no se solapan y el documento no desborda.
- Smoke sintético de estilo/escritorio aprobado. La comprobación ampliada del bloque nativo sin commit queda fuera y conserva el fallo preexistente nombrado arriba; no se declara aprobado ese bloque.

Resultados bajo `.superpowers/sdd/2026-10-05-garment-detail-information-outfit/FinalResults/`. David ya autorizó integración/publicación; se procede a fusionar solo los archivos propios y los commits anteriores aprobados. El despliegue se comprobará después en Vercel y Render, sin modificar credenciales, inventario ni esquema.

### Corrección de empaquetado detectada al publicar

- Fusión fast-forward en el checkout principal y push de `main` confirmados para `0b76f8c`. Build del árbol integrado: 0 errores/advertencias; regresiones no browser: 539/539; smoke sintético de escritorio `--style-check`: exit 0.
- Vercel READY y workflow `37293031748` completado correctamente. Integridad de CSS/JS y WASM frontal verificada contra el commit. Render `dep-db1n7abtqb8s739hcb50` falló al arrancar: `TimeZoneNotFoundException`, archivo `/usr/share/zoneinfo/Europe/Madrid` inexistente. No se declara publicación completa por un frontend READY.
- Prueba nueva del Dockerfile real, con SQLite/almacenamiento desechables y sin credenciales de producción: RED observado, reproduciendo exactamente ese error. Se instala únicamente `tzdata` en la imagen runtime; no se cambia el calendario aprobado ni se oculta el fallo con UTC. La prueba también exige los desfases reales de invierno y verano, y se añade al CI Linux.
- No se alteran Supabase, credenciales, esquema ni inventario. El contenedor de prueba usa un nombre único y se elimina al terminar, junto con su imagen; no se ejecuta ningún prune global.
- GREEN observado después de instalar `tzdata`: arranque real saludable y desfases `+0100` en enero / `+0200` en julio. Repetición conjunta Node: 5/5. Regresiones .NET no browser repetidas después del cambio: 539/539, sin fallos/omisiones. Esta corrección solo cambia empaquetado/CI/documentación; la suite completa 630/630 previa sigue siendo la evidencia funcional del código de la ficha.

## Alcance escrito

- Un modal con pestañas Información | Conjunto; el conjunto se monta al abrirlo y se conserva al cambiar de pestaña.
- Ficha por grupos con datos registrados, foto frontal de estudio, detalles adicionales expandibles y etiquetas españolas.
- Edición de identidad, talla, tejido, corte, estación, ocasión, precio, año, estado, disponibilidad, mangas, estilo y notas, dentro de la ficha.
- Catálogo visual de tonos principales/secundarios, sin ampliar ColorFamily ni el contrato remoto; textos heredados intactos si no se editan.
- Registro diario de uso, Deshacer de hoy, número de días, último uso y coste por uso calculado. La fecha se consulta al pulsar; servidor con zona Europe/Madrid configurable y validada al iniciar.
- Persistencia atómica con operación en cola, comparación de contenido y versión, cinco reintentos CAS y borrador retenido si falla.
- Rechazos terminales retirados de la cola pero conservados para revisión; comparación antes/intento/remoto y reenvío explícito con una nueva identidad de operación. Tombstones remotos normalizados para no tratar una prenda eliminada como activa.
- Enlace a revisiones también para prendas eliminadas, sin depender de encontrarlas en el catálogo activo.
- Revisión de intentos de conjuntos/favoritos en Conjuntos y Ajustes, con descarte confirmado que no borra la copia remota ni un guardado posterior.
- Protección en el cliente y la API frente a metadatos offline con fotos antiguas y frente a reactivación implícita de prendas eliminadas; Restore y los cambios de fotos intencionados mantienen su contrato.
- Se conservan el compositor y las reglas de cambio selectivo, capas, estilos, ancla, opcionales vacías y Fácil/Tonal/Contraste; la navegación de pestañas no debe robar el foco al montar el editor.

No incluye todavía Hoy/tiempo/widgets, alta de prendas móvil, estadísticas globales ni preferencias. Tampoco OCR, recorte, IA ni modificaciones de fotos.

## Evidencia obtenida en esta ejecución

| Comprobación | Resultado y límite |
| --- | --- |
| Build ordinario de Domain.Tests | Exit 0; 0 errores/advertencias. Es compilación, no ejecución de tests. |
| Build ordinario de Wardrobe.App | Exit 0; 0 errores/advertencias. No se lanzó ni instaló la app. |
| Compilación API sin reconstruir referencias | Exit 0; 0 errores/advertencias. No valida el empaquetado web dependiente. |
| Proyección de compilación C#/Razor web | Exit 0; se inspeccionó la generación de todos los componentes nuevos. NU1900: el feed de vulnerabilidades no es accesible. No es un build WebAssembly. |
| Proyecciones de compilación Web.Tests/API.Tests | Ambas repetidas después de las correcciones finales: exit 0, 0 errores; NU1900 por feed inaccesible. Incluyen las fuentes C#/Razor web finales. No ejecutan tests. |
| `node --test deploy/vercel/build.test.mjs` | 4 tests aprobados, 0 fallos. Verifican el empaquetador existente, no las nuevas funciones. |
| Sintaxis de ui.js y wardrobe-indexeddb.js | Exit 0. |
| `git diff --check` | Repetido tras las correcciones finales: exit 0, con avisos habituales LF/CRLF. |
| Build ordinario Web/API | Bloqueado en ComputeWasmBuildAssets: MSB4216/MSB4027, no se conecta al host auxiliar de MSBuild. |
| VSTest de referencia | Abortó antes de ejecutar tests por conexión fallida con testhost. Una comprobación TCP local independiente recibió denegación de acceso a sockets. No se eludió esta restricción. |

Proyectos de comprobación y logs: `.superpowers/sdd/2026-10-05-garment-detail-information-outfit/`. Son archivos ignorados, no dependencias ni configuraciones de producto. Usan fuentes reales y versiones ya existentes; no sustituyen pruebas funcionales ni el build de publicación.

La última ronda queda resumida en `final-static-checks.md` dentro de ese directorio. La API se recompiló después de incorporar su protección de fotos/tombstones; Web.Tests volvió a compilar después de reforzar las assertions de selección/Deshacer y de esperar al estado final de carga de la foto (aria-busy), evitando que una assertion inmediata de ausencia de imagen dé un falso positivo.

### Reintento posterior autorizado

David autorizó continuar la validación. Se repitieron una prueba acotada y el build web normal, sin cambiar configuración ni eludir restricciones:

- `dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false --filter "FullyQualifiedName~GarmentColorCatalogTests|FullyQualifiedName~WearStatisticsTests" -- RunConfiguration.TestSessionTimeout=30000`: exit 1; la serie se anuló al superar 30.000 ms, sin resultados de métodos de prueba. Las dependencias y el ensamblado de tests llegaron a compilar; esto no demuestra que sus tests pasen.
- `dotnet build src/Wardrobe.Web/Wardrobe.Web.csproj --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false`: exit 1, los mismos MSB4216/MSB4027 en ComputeWasmBuildAssets (2 errores, 0 advertencias; 5,94 s reportados).

El bloqueo de verificación persiste. No se vuelve a lanzar la suite completa ni un preview que dependa del mismo host/sockets bajo estas condiciones. La web actual sigue sin cambios.

Se revisaron los métodos reales de las fixtures publicadas y se repararon los filtros de las tareas 6–8 del plan: esas pruebas viven en la clase parcial PublishedPwaOfflineTests, no en clases con los nombres de sus archivos. El plan usa ahora esa clase o los métodos actuales, incluido el test reforzado de marcas/Deshacer. Esta corrección evita una futura selección vacía; no es evidencia de ejecución.

## Cobertura preparada, aún por ejecutar

- Dominio: catálogo de colores y WearStatistics (fechas únicas, precio cero/desconocido y coste derivado).
- Web/unidad: GarmentColorSelectionTests, GarmentEditorSessionTests, GarmentPendingSyncTests, LocalChangeReviewTests, GarmentSavingTests, GarmentWearTests y GarmentReviewResolutionTests.
- API: GarmentMetadataSyncTests, GarmentWearSyncTests; comprobación Madrid antes de medianoche UTC, futuro rechazado, identidad, pertenencia, idempotencia, enums/precio y round-trip por un WardrobeStore temporal. Se añaden fotos antiguas frente a cambio intencionado, historial aceptado ausente, importación base cero y Upsert frente a Restore de una prenda eliminada.
- Navegador publicado: PublishedGarmentDetailsTests, PublishedGarmentEditingTests y PublishedGarmentSyncTests. Reutilizan la clase parcial PublishedPwaOfflineTests y sus helpers, por lo que el filtro debe usar sus nombres de métodos o esa clase, no el nombre del archivo.
- Interfaz: conservación de la sesión al alternar, teclado/foco, coste 29,95/3 = 9,98 €, edición offline y reload, error de almacenamiento, descarte explícito, revisión tras reload, dos dispositivos y un solo uso diario, conflicto remoto, CAS de nuevos metadatos, 360/390/768 px, texto 200%, vista corta y movimiento reducido.
- Regresión existente: se han actualizado únicamente los selectores de apertura de Conjunto en PublishedPwaOfflineTests, PublishedCombinationBarTests y PublishedSelectiveVariationTests; no se han eliminado assertions.

No se ha ejecutado `dotnet test Wardrobe.sln` de nuevo bajo la misma restricción ya diagnosticada, ni se ha iniciado un servidor de preview que necesite sockets. No hay capturas nuevas de navegador ni resultados funcionales aprobados. Validar estos casos y las regresiones completas sigue siendo obligatorio antes de publicar.

## Revisión independiente

Revisor nuevo y de solo lectura: `01a10a41-5006-7de2-81b4-73aef519052e`, considerando fuentes sin seguimiento y excluyendo cambios nativos preexistentes.

Primera revisión: sin hallazgos Critical; cuatro Important y dos Minor, con veredicto de cambios necesarios. Se aceptaron los hallazgos y se escribieron estas correcciones:

1. **Fotos/deletions:** una operación pendiente incompatible con fotos o tombstones remotos pasa a revisión antes de reproyectarse. La recuperación usa el payload remoto incluso por debajo de Cursor, no una copia optimista antigua. Además, la API rechaza el Upsert que reactivaría una eliminación y el snapshot de metadatos que conserva las fotos de su versión base mientras el remoto ya tiene otras. Un cambio intencionado de fotos y Restore siguen sus flujos explícitos.
2. **Primer uso rechazado sin registro remoto:** solo un Pull(0) completo confirma la ausencia. Se retira su proyección exacta y se permite descarte/reenvío explícito con identidad nueva, conservando otros días y cambios posteriores. Una ausencia desconocida no se presenta como confirmada.
3. **Rechazos de conjuntos/favoritos:** visibles en Conjuntos/Ajustes, intento retenido y descarte en dos pasos, sin reenviar automáticamente ni borrar la versión actual.
4. **Tests de navegador:** se prepara Ver todo tras reload, se corrige Garment=0 en la fixture de revisión y se actualiza el selector antiguo del test de estilo, conservando sus assertions.
5. **Minor:** actualización del día al recuperar foco/visibilidad y cada minuto visible; refresco del catálogo ante un cambio de fuente, sin perder el borrador.

También se reforzó la cobertura de prendas marcadas/no marcadas y de un Deshacer realmente habilitado al alternar pestañas. Las fotos de estudio siguen sin fallback a originales; el test espera ahora el fin de la carga.

La segunda lectura se interrumpió inicialmente por disponibilidad. Tras la autorización posterior de David, se retomó el mismo asiento y **el segundo informe sí se completó**: sin Critical, dos Important y ningún Minor nuevo. El veredicto fue cambios necesarios antes de integración, no una aprobación de pruebas ni de publicación. Informe recibido en `.superpowers/sdd/2026-10-05-garment-detail-information-outfit/second-review.md`.

Correcciones posteriores a ese informe, con cobertura escrita antes del cambio y bajo la excepción estática autorizada:

- **Respuesta completa desactualizada:** la ausencia solo se confirma si `pull.Cursor >=` el cursor leído durante CAS. Una evidencia Favorite anterior tampoco restaura su valor, porque no se retiene una versión local de Favorite; una revisión desconocida solicita evidencia completa fresca en la siguiente sincronización. Regresiones: DelayedFullPullCannotEraseFavoriteAcceptedByAnotherSync, StaleFavoriteSnapshotLeavesUnknownReviewUntilFreshPull, CurrentFullPullMayConfirmFavoriteAbsenceWithoutRemovingOtherFavorite y StaleFullPullDoesNotConfirmAbsentVersionedEntity (Wear/Outfit). No se ejecutaron por el bloqueo documentado.
- **Fixtures y CAS:** los dos ejemplos publicados incluyen `remoteAbsenceConfirmed: false`; el de Outfit incluye además `basePayloadJson: null`, como la serialización real. Antes de leer IndexedDB al final, esperan que desaparezca la revisión ya resuelta, evitando una carrera con el guardado asíncrono. No se normalizó el comparador para acomodar datos de prueba incompletos ni se cambió el formato de producción.

La proyección real C#/Razor/Web.Tests se recompiló antes y después de estas correcciones: ambas exit 0, 0 errores, con NU1900 por feed inaccesible; última ejecución 8,46 s reportados. No son RED/GREEN ni pruebas funcionales. JS syntax y diff check terminaron sin errores; el empaquetador Node repitió 4 aprobados/0 fallos. Se conservan los numstats preexistentes nativos. No se solicitó una tercera lectura: la verificación de estas correcciones sigue pendiente de sus regresiones y suite ejecutadas.

La guía de Supabase influyó en la comprobación del historial aceptado: consulta de solo lectura, filtrada por propietario, entidad y versión, proyectando únicamente el payload necesario. Se revisaron los índices existentes; no se creó migración ni se accedió a Supabase real. El plan de consulta y sus regresiones de ejecución siguen pendientes.

## Cambios preexistentes preservados

No son parte de esta entrega: WardrobeDashboard.Builder/Create/xaml.cs, DetailsBuilderChecks/Program de Wardrobe.App.Smoke, LayeredBuilderChecks y el informe 2026-10-04. La comprobación de compilación no concede autoría sobre esos cambios.

## Puerta de publicación

### Intento de integración autorizado — 2026-10-05

Se verificó que GitHub `main` y el despliegue Vercel de producción aún corresponden a `f27b7ebded284add9990c646f5aecc6acb29ab33`. La copia local contiene además los commits hasta `60be995` (capas, eliminación y portadas), todavía no presentes en GitHub. Se preparó una exportación de 115 archivos: los cambios ya registrados en esos commits y la nueva ficha web, dejando fuera los retoques nativos sin commit y los archivos privados/ignorados. En los archivos nativos compartidos se exportó la versión de HEAD, no el contenido modificado de la copia de trabajo.

Se añadió `.github/workflows/verify-wardrobe.yml` para compilar la solución real en Windows, instalar Chromium y ejecutar la suite .NET, las fixtures publicadas y el smoke de escritorio con inventario temporal. El workflow aún no se ha subido ni ejecutado.

La primera escritura mediante `github_create_tree` fue rechazada por la plataforma: `MCP tool call requires approval, but approval policy is never`. No se creó rama, commit, PR ni despliegue. No se intentó eludir la denegación mediante otro conector, CLI, navegador o modificación del índice Git fuera del espacio permitido. La publicación necesita una sesión que permita las escrituras externas y después los resultados de CI; la autorización del usuario ya está registrada.

1. Ejecutar las regresiones de los dos Important del segundo informe y resolver cualquier fallo; su corrección escrita aún no equivale a una aceptación funcional.
2. En un entorno que permita las pruebas habituales, ejecutar suite .NET completa, build WebAssembly/API real y pruebas publicadas con fixtures.
3. Verificar visualmente móvil, teclado, texto ampliado y errores de almacenamiento/sincronización, sin inventario de producción.
4. Solo entonces decidir por separado integración y publicación. Este documento no declara la entrega terminada ni lista para desplegar.
