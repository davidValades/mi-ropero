# Recuperación de guardado y rendimiento de outfits

## Cambios

- La comparación atómica de IndexedDB equipara la ausencia de `remoteAbsenceConfirmed` con `false` en revisiones antiguas. No transforma `true`, no borra revisiones ni pendientes y no reinicia el cursor. Una caché de este tipo reproducía «Hay otro cambio en curso» incluso al editar otra prenda.
- Ajustes explica la fase y la causa de un fallo de sincronización mediante mensajes locales predefinidos. No muestra cuerpos de error arbitrarios ni credenciales. Los errores de interoperabilidad JS al confirmar una escritura se tratan como fallos del almacenamiento local; no se confirman recibos hasta poder guardar y la cancelación sigue propagándose.
- El motor mantiene un índice ordinal de prendas, reconstruido al cargar o refrescar el catálogo. Sustituye la búsqueda de cada prenda dentro de todo el armario al comprobar disponibilidad (O(n²)) por consultas al índice (O(n)). Se conservan el algoritmo, presupuestos de búsqueda, intención cromática, bloqueos y evaluación del lavado con la hora actual.

## Verificación de comportamientos

| Requirement | Evidence |
| --- | --- |
| Editar y sincronizar otra prenda conservando una revisión antigua | `LegacyReviewCacheCanSaveMetadataWithoutDroppingTheReview`: reproducción roja anterior y verde con el arreglo. |
| Rechazar una escritura obsoleta si cambia una confirmación real | `LegacyReviewDefaultDoesNotHideAConcurrentAbsenceConfirmation`. |
| Explicar un fallo del envío y reintentar sin perder el conjunto | `SettingsExplainsFailedPushAndCanRetryWithoutLosingTheOutfit`, tres causas. |
| Conservar la operación si falla el almacenamiento tras un envío aceptado | `BrowserStorageFailureAfterAcceptedPushRemainsRetryableWithoutLosingTheOutfit`: DOMException real en el puente JS/WASM, pendiente intacto, mismo ID en los dos envíos y una única revisión remota. |
| Identificar descarga, almacenamiento y contención, y limpiar el error tras reintentar | `FailedPullKeepsPendingOperationsAndIdentifiesTheDownloadStep`, `LocalCasFailureKeepsTheOperationEvenAfterTheServerAcceptedIt`, `LocalStorageFailureIsNotReportedAsAServerFailure`, `SuccessfulRetryClearsThePreviousFailureInTheUiState`. |
| Mantener rapidez y comportamiento con 1.000 prendas | `PublishedThousandGarmentCoatSearchRemainsResponsive`, límite de 500ms sin cambios; `RepeatedThousandGarmentAvailabilityChecksAvoidPerItemSearchAllocations`. |
| Mantener variedad, abrigo fijo y caducidad de lavado | `ThousandGarmentVariationsKeepFixedCoatAndVisitDistinctCompleteLooks`, `AvailabilityChecksStillObserveHoldExpiryAndReplacementCatalog`. |

## Evidencia de ejecución

La batería focalizada final completó 13 pruebas correctas, 0 fallos, 0 omitidas. Incluye el caso de almacenamiento que antes terminaba en el aviso global, además del benchmark original: máximo de diez variaciones calentadas de 188,1ms. Las 14 pruebas Node de rutas, preparación de publicación y diagnóstico también pasaron. El motor completo volvió a pasar 546 pruebas, 0 fallos, 0 omitidas.

La medición anterior del agente sobre el mismo cambio fue de 564,3 a 125,8ms con instrumentación, y 121,9ms en la prueba original sin instrumentación. Son medidas de laboratorio, no una garantía de velocidad en todos los móviles. El umbral y la prueba original no se han debilitado.

La batería Web completa terminó con 774 pruebas ejecutadas y correctas, 0 fallos y 0 omitidas (`web-final-full.trx`, XML validado). Incluye la afirmación de una sola revisión remota de versión 1 tras reintentar el envío aceptado con fallo local. En esta batería, el benchmark original midió un máximo de 207,7ms, sin instrumentación y con el límite de 500ms intacto. Ya no queda el fallo de rendimiento previo de esta prueba.

Comandos de verificación principales:

```powershell
dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj --configuration Release --no-restore
dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --configuration Release --no-restore
node --test deploy/vercel/api-ready.test.mjs deploy/vercel/build.test.mjs deploy/vercel/ui-availability.test.mjs tests/browser/error-diagnostics.test.mjs
```

La publicación autorizada se realiza por el workflow existente al subir `main`; su resultado y los archivos públicos se comprueban después de la fusión. No se añade una segunda publicación manual ni se activa la verificación costosa de Windows.

## Alcance y cautelas

El usuario confirmó que sigue viendo el mismo mensaje y autorizó fusionar y publicar cuando estén verificadas las correcciones. Euclid revisó por separado sincronización y motor; el P2 de excepciones JS quedó corregido y cubierto por la reproducción real.

La descarga autenticada de producción y la proyección C# de 406 revisiones funcionaron durante el diagnóstico. No se enviaron outfits ni se editaron prendas reales. No se modificaron credenciales, Supabase, Render ni workflows. Los avisos de dependencias NU1902/NU1903 son previos y no quedan resueltos por estos cambios.

No se tiene acceso a la caché física del iPhone: después de publicar hay que cerrar/abrir o recargar la web y probar el guardado real, sin borrar los datos del sitio. Las demás mejoras de interfaz aprobadas no forman parte de este arreglo. La limitación anterior de eliminar elementos de la colección original del motor in-place sin llamar a `RefreshWardrobe` queda fuera de este cambio.
