# Carga local primero y fotos compartidas

Estado: implementado y verificado localmente; el usuario autorizó fusionar y subir a GitHub el 19 de octubre. La suite completa terminó con 794 pruebas .NET correctas y las 20 de JavaScript también pasaron, sin fallos ni omisiones. La revisión independiente encontró dos casos de pérdida de acceso que se corrigieron; la segunda revisión estática no encontró P1/P2 pendientes en ese parche. La confirmación de GitHub y del despliegue se comunica aparte después de ejecutar la integración.

## Cambios visibles

- Armario y Crear outfit muestran las prendas ya guardadas sin esperar a la API. La actualización continúa en segundo plano con el indicador «Actualizando…», manteniendo visible el número de cambios pendientes.
- Inicio muestra los accesos rápidos y la tarjeta del tiempo antes de calcular las ideas. No se reducen los presupuestos ni se cambian las reglas de recomendación.
- Dos vistas de la misma foto comparten su descarga y su URL de imagen. Al cerrar o reemplazar una vista se libera su referencia; la imagen solo se elimina de memoria cuando ya no hay consumidores. La copia para consultar sin conexión se conserva.
- La limpieza incluye fotos adicionales, respuestas de imágenes que llegan después de cerrar la vista y fallos recuperables.

## Protección de datos

Se conserva el flujo existente de sincronización y guardado con comparación de versiones, recibos e identificadores idempotentes. Una respuesta de sincronización no sustituye el formulario ni el borrador que se está editando. Salir de una página cancela su petición; perder el dispositivo o recibir un rechazo de autenticación oculta la vista privada. Una indisponibilidad del servidor permite seguir con la copia local.

No se modifican credenciales, esquema de base de datos, fotos del inventario, algoritmos de puntuación, dependencias ni workflows. Estas mejoras no reducen todavía el tamaño del motor WebAssembly de la primera instalación y no constituyen una medición en un iPhone físico.

## Evidencia funcional

| Requirement | Evidence |
|---|---|
| Usar el catálogo mientras la API sigue pendiente, en ambas páginas | `LocalCatalogCanBeUsedBeforeBackgroundSyncCompletes` |
| Conservar un cambio guardado y el mismo identificador de operación durante un pull | `GarmentSaveSurvivesAnAlreadyRunningBackgroundPull` |
| Conservar los campos aún no guardados | `UnsavedGarmentFieldsSurviveBackgroundSyncCompletion` |
| Conservar nombre y piezas del borrador | `OutfitDraftSurvivesBackgroundSyncWithoutReplacingTheSelection` |
| No recuperar la vista privada después de cerrar sesión | `BackgroundSyncCannotRestoreCatalogAfterSignOut` |
| Ocultar Inicio tras un rechazo de sesión sin borrar una operación local pendiente | `HomeRejectsRevokedSessionWithoutDeletingPendingLocalChanges` |
| Distinguir servidor no disponible de acceso revocado | `BackgroundFailureDistinguishesUnavailableServerFromRevokedAccess` |
| Cancelar la petición anterior sin bloquear la siguiente página | `LeavingCatalogCancelsBackgroundWorkWithoutBreakingTheNextPage` |
| Mostrar accesos y tiempo antes de acabar las recomendaciones | `HomeQuickActionsAndWeatherRenderBeforeInitialRecommendations` |
| Una descarga para peticiones simultáneas y promoción de fotos esenciales | `ConcurrentRequestsFetchOnceAndPromoteEssentialDemand` |
| Mantener la imagen hasta liberar el último consumidor | `SharedObjectUrlSurvivesOneReleaseAndIsRevokedAfterTheLast` |
| Liberar imágenes al cerrar, reemplazar o recibir una respuesta tardía | `LeavingPhotoReleasesItsObjectUrl`, `DisposedPhotoReleasesAnAcquisitionThatFinishesLater`, `ReplacingPhotoCannotPublishOrLeakThePreviousPendingUrl` |
| Liberar la foto adicional al cerrar el detalle | `ClosingGarmentDetailsReleasesTheAdditionalPhotoUrl` |
| Reintentar los fallos sin conservar una promesa fallida | `FailedPhotoCanRetryWhenTheSamePhotoIsRequestedAgain`, `NetworkFailureCanRetryWithoutPoisoningOtherImages`, `FailedObjectUrlReadCanRetry` |
| Conservar una imagen visible durante la limpieza de fotos bajo demanda | `ClearingOnDemandKeepsAnInUseUrlButReleasesItsMemoryLater` |
| Promover una foto ya descargada sin otra petición | `CachedOnDemandAssetCanBePromotedWithoutAnotherDownload` |

Las 19 regresiones iniciales pasaron en la tanda focalizada; las 20 pruebas Node de caché, navegación, diagnósticos y publicación también. La comprobación ampliada confirmó primero los tres fallos de acceso (dos rutas y el rechazo de Inicio). Tras corregirlos, `loading-access-green-and-statistics.trx` terminó con 37 ejecutadas, 37 correctas, cero fallos y cero omitidas: los tres casos de acceso y las 34 pruebas de estadísticas. Las aserciones de fotos no se eliminan: se ejecutan después de `OnAfterRender`, como en el cliente interactivo.

La comprobación general también detectó que la preparación antigua de las pruebas de Hoy guardaba un dispositivo local sin iniciar su sesión de navegador. Una ejecución diagnóstica confirmó `/api/brands` con 401 y la ocultación correcta del contenido. Se corrigió únicamente esa preparación con la sesión del servidor de pruebas; no se relajó la protección.

Resultados finales, sobre el mismo código:

- `loading-weather-fixture-green.trx`: 21 ejecutadas y correctas, cero fallos y cero omitidas. Filtro: `FullyQualifiedName~PublishedDailyWeather|FullyQualifiedName~Hoy`.
- `loading-web-complement-final.trx`: 773 ejecutadas y correctas, cero fallos y cero omitidas. Filtro complementario: `FullyQualifiedName!~PublishedDailyWeather&FullyQualifiedName!~Hoy`.
- La lectura de ambos TRX confirmó 794 nombres de caso distintos, sin duplicados entre tandas. Coincide con los 794 casos descubiertos en la suite completa.
- Node: 20 ejecutadas y correctas, cero fallos y cero omitidas. Incluye las seis regresiones nuevas de caché de imágenes.
- `git diff --check`: correcto. No se han consumido minutos de GitHub Actions.

Los resultados finales incluyen las comprobaciones de WebKit, edición offline, conservación del borrador, sincronización con otro dispositivo, seguridad de cambio de identidad y persistencia tras respuestas perdidas. Las ejecuciones interrumpidas anteriores no se contabilizan como verificaciones completas ni se suman a estos totales. Las 37 pruebas focalizadas son evidencia adicional, no casos nuevos que se sumen otra vez.

## Medición acotada

En la última tanda de Chromium, con `/health` retenido, la prueba pudo abrir el catálogo local y seleccionar una prenda en 2.253 ms en Armario y 2.552 ms en Crear outfit, incluyendo navegación completa y arranque de WebAssembly. La versión anterior seguía mostrando el skeleton mientras esa petición permanecía retenida. Es una prueba controlada de independencia de la red, no un porcentaje de mejora para todas las conexiones ni una medición del tiempo de primera instalación.

Las advertencias NU1903 ya existentes del servidor WebAssembly permanecen fuera del alcance de esta optimización.
