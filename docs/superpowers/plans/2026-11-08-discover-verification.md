# Verificación de Descubrir tu estilo

Fecha: 08-11-2026. Copia aislada: `C:/Users/David/.codex/worktrees/wardrobe-discover-style`, rama `codex/discover-style`, base local `442a798`. Se incorporó a la copia el cambio del punto azul ya publicado en `8a274da`; ese cambio heredado no forma parte del nuevo módulo. El usuario indicó «hazlo» para completar la entrega: se solicitó el cierre normal de Mi Ropero, se completaron las verificaciones y se preparó la integración. El resultado de publicación se recoge en el recibo local ignorado `artifacts/discover/release.json` después de comprobar el despliegue real.

## Implementado

- Acceso central «Descubrir» y ruta `/descubrir`, con cinco entradas en la navegación principal según la indicación posterior del usuario. La primera entrega usaba un botón en Inicio; se retiró al añadir el acceso permanente de la barra.
- Mazo deduplicado de looks usados explícitos, outfits guardados y propuestas compatibles. Filtro por ocasión, diversidad, lotes acotados y renovación cuando hay más candidatos.
- Gesto horizontal, botones, teclado, Saltar, Deshacer, revisión y retirada individual. Votar no registra uso, lavado ni outfits.
- Perfil puro derivado de preferencias únicas: reacción exacta prioritaria, parejas positivas normalizadas, afinidad individual solo con tres looks diferentes y patrones conocidos débiles. Descartar no penaliza prendas ni colores.
- Afinidad integrada en búsqueda conjunta, opciones del compositor y Hoy; el calendario usa el mismo servicio de propuestas. Las reglas de elegibilidad, clima, armonía y bloqueos conservan prioridad.
- Protocolo 2 aditivo para operaciones condicionales de preferencias; snapshots canónicos siguen siendo compatibles con el protocolo 1. Deshacer valida el ID del voto precedente y su vigencia en la transacción de servidor.
- Persistencia y capacidad ligadas al dispositivo; lotes de hasta 100 operaciones y 2 MiB sin dividir grupos de lavado. Cambios incompatibles se retienen sin bloquear otras entidades; se comprueba la identidad antes de cada lote.
- Conflictos revisables en Ajustes con fotos y descarte del grupo de intentos dependientes.
- Fotos preparadas en lote usando la caché compartida, timeout/placeholder/reintento y precarga limitada de la siguiente tarjeta. El skeleton y las imágenes ocupan la misma estructura.

## Evidencia ejecutada

Los archivos TRX están en `artifacts/discover/` (ignorados por Git).

| Selección | Resultado | Evidencia |
| --- | --- | --- |
| Web, excluyendo clases Published | 675 correctas, 0 fallos, 0 omitidas | discover-web-regressions.trx |
| API completa | 243 correctas, 0 fallos, 0 omitidas | discover-api.trx |
| PostgreSQL de preferencias | 3 correctas, 0 fallos, 0 omitidas | discover-postgres.trx |
| Playwright de Descubrir | 4 correctas, 0 fallos, 0 omitidas | discover-browser.trx |
| Navegación central, gestos y animación; 8 flujos de navegador y 1 de render | 9 correctas, 0 fallos, 0 omitidas | discover-navigation.trx |
| Dominio completo, con escritorio cerrado | 550 correctas, 0 fallos, 0 omitidas | discover-domain-release.trx |
| Empaquetado/rutas Node | 9 correctas, 0 fallos | salida node --test deploy/vercel/*.test.mjs |
| Compilación escritorio Release | 0 errores, 0 advertencias | salida dotnet build Wardrobe.App |

La primera pasada del dominio tuvo dos fallos causados por la protección de app abierta: `StyleReviewCliApplyRequiresConfirmationAndHasVerifiedPreChangeBackup` y `StyleReviewCliStaleCheckDoesNotWriteAndUnknownEmptyIsPending`. El CLI rechaza aplicar revisiones si hay un proceso `Wardrobe.App` abierto (tools/Wardrobe.StyleReview/Program.cs). Tras la indicación del usuario se cerró la ventana normalmente mediante CloseMainWindow, sin forzar el proceso ni retirar la protección. Las dos pruebas pasaron y después se repitió la suite completa del dominio: 550/550.

PostgreSQL se ejecutó de forma nativa y temporal en loopback con binarios oficiales EDB 16.15, base nueva por fixture y credenciales aleatorias solo de pruebas. Incluyó la regresión de voto rechazado + inversa que no puede borrar la reacción ganadora, concurrencia anterior y políticas RLS. El servidor temporal quedó detenido. No se utilizó Supabase ni ninguna base de producción.

Playwright ejecutó Chromium con viewport 390 × 844 y entrada móvil/táctil. Incluye swipe real mediante eventos del navegador, gesto vertical y cancelado sin voto, guardado offline, inversa con dependencia, retirada/restauración de un like anterior, caché con preferencias antiguas y cierre de sesión desde otra pestaña. Las pruebas se ejecutan en un host publicado localmente con catálogo/fotos ficticios; no prueban iPhone físico o Safari.

La prueba de carga mantiene bloqueadas las respuestas de fotos hasta medir el skeleton. Después libera todas y comprueba la altura definitiva dentro de 2 px. Capturas y medición reales están en `artifacts/discover/mobile-loaded.png` y `measurements.json`; no representan las fotos reales del inventario. El tiempo medido corresponde a esta navegación con fixtures, no es una promesa de rendimiento de producción.

La comprobación posterior de navegación verifica que la tercera opción sea Descubrir, que la burbuja siga el dedo y abra esa ruta únicamente al soltar, que la cancelación restaure la sección actual, que los cinco iconos reaccionen a pulsación y hover de escritorio y que la barra quepa a 320/390 px con texto al 200 %. El skeleton inicial también tiene cinco espacios. No se cambió el motor de preferencias ni la API en este ajuste.

## Revisión independiente

El revisor identificó y posteriormente dio por cerrados cinco hallazgos: falta de resolución de conflictos, cola mayor de 100 operaciones, lote de 72 interpretado como agotamiento, retirada individual ausente y cambio de dispositivo entre lotes. Se incorporaron regresiones. Su última revisión focalizada no identificó bloqueos materiales pendientes; fue revisión estática y no ejecutó las suites.

La pasada amplia también detectó dos fallos de registro del servicio del punto azul en el contenedor de pruebas de estadísticas. Se corrigió la configuración de ese fixture para reflejar los servicios reales; no se cambió el comportamiento de estadísticas. Se mantuvieron las garantías de no modificar snapshots al recibir recibos de lavado inválidos.

## Decisiones de implementación

- Los metadatos `PreferenceProtocol` y `PreviousPreferenceOperationId` residen en el payload de `OutfitPreferenceSnapshot` de la operación, no en columnas ni campos superiores de SyncOperation. Así, la validación de replay puede comparar exactamente el payload persistido. Se retiran al emitir el snapshot canónico. Es la misma garantía del diseño, sin migración de tabla.
- Se calcula el perfil por búsqueda/lote y por listado de candidatos, fuera de la exploración de nodos. Es una función pura sin contadores persistidos. La rotación del compositor ya invalida con cambios de preferencias/atributos.
- Se usa un componente de fotos específico sobre IMediaCache porque StudioPhoto no anuncia la finalización de un grupo. Las fotos visibles se decodifican antes de revelar la tarjeta completa.
- El gestor nativo de worktrees no respondió; se canceló su espera y se creó un worktree Git siguiendo la ubicación ya utilizada por este proyecto. La copia original y sus archivos no relacionados se conservaron.
- La ejecución del plan está autorizada por la aprobación del diseño y el método nativo previo; no se solicitaron aprobaciones adicionales entre tareas. Tras terminar la implementación se informó de las comprobaciones pendientes y de que todavía no estaba publicada; el usuario indicó «hazlo» y se continuó con el cierre y la entrega.

## Entrega

- Verificaciones locales completadas, incluida la pasada completa del dominio con Mi Ropero cerrada.
- Integración sobre el main remoto comprobado, preservando los cambios anteriores del punto azul y sin incluir archivos locales ajenos a esta función.
- Antes de declarar publicación completa, comprobar que la API anuncie RecommendationProtocol 2 y que la web publicada corresponda al mismo cambio; registrar URLs, commit y estado reales en el recibo local.

La restauración/persistencia y los votos están cubiertos por pruebas; no se ha migrado ni modificado el inventario real para esta tarea. Sigue apareciendo la advertencia NU1903 previa de Microsoft.AspNetCore.Components.WebAssembly.Server 10.0.13; esta función no cambia paquetes.

## Continuación: animación al valorar

Petición posterior del usuario: un gesto visual similar a Tinder, especialmente al deslizar. La tarjeta sigue al dedo, gira hasta 14 grados y muestra el rótulo de forma proporcional. Al confirmar continúa desde esa posición hacia el lado elegido durante 340 ms, conservándose fuera hasta terminar el guardado local. La tarjeta siguiente entra en 220 ms; si falla la escritura se recupera la actual. Con movimiento reducido se usa un fundido de 70 ms sin desplazamiento ni giro. Cancelar o soltar bajo el umbral vuelve al centro sin escribir.

Comando de verificación: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~DiscoverVoteButtons|FullyQualifiedName~DiscoverHeldTouch|FullyQualifiedName~DiscoverReducedMotion|FullyQualifiedName~DiscoverTouchSwipe|FullyQualifiedName~DiscoverFailedWrite|FullyQualifiedName~DiscoverLateContent|FullyQualifiedName~DiscoverHorizontalSwipe|FullyQualifiedName~DiscoverReviewCan|FullyQualifiedName~DiscoverVotesOffline|FullyQualifiedName~DiscoverVerticalAnd' --nologo -v quiet --logger 'trx;LogFileName=discover-motion-final.trx' --results-directory artifacts/discover`.

Resultado final: **12 correctas, 0 fallos, 0 omitidas**, 1 min 28 s. TRX: `artifacts/discover/discover-motion-final.trx`.

| Requisito | Evidencia |
| --- | --- |
| Botones: salida gradual a izquierda/derecha y un solo voto | `DiscoverVoteButtonsFlyOutInChosenDirectionBeforeAdvancing`, ambas direcciones |
| Arrastre táctil continuo, rótulo gradual y retorno bajo umbral | `DiscoverHeldTouchShowsGradualFeedbackAndSpringsBackWithoutVoting` |
| Salida desde el dedo sin desbordar la página | `DiscoverTouchSwipeFliesFromTheFingerAndSavesOnce`, ambas direcciones; entrada CDP táctil real de Chromium |
| Teclado y movimiento reducido sin vuelo ni giro | `DiscoverReducedMotionVotesByKeyboardWithoutFlyingTheCard` |
| Error de almacenamiento: recuperar tarjeta y reintentar sin duplicar | `DiscoverFailedWriteRestoresTheCardAndAllowsRetry` |
| Una foto tardía no reinicia la entrada durante una salida | `DiscoverLateContentDoesNotRestartArrivalDuringExit` |
| Persistencia anterior, cierre de sesión y altura del skeleton | `DiscoverHorizontalSwipeHandlesLegacyPreferencesAndIdentityInvalidation` |
| Retirar valoración y recuperar la anterior | `DiscoverReviewCanWithdrawAPreviousRatingAndUndoTheWithdrawal` |
| Votar offline sin guardar outfit ni registrar uso; deshacer condicional | `DiscoverVotesOfflineWithoutSavingOrWearingAndUndoIsConditional` |
| Scroll vertical, cancelación y saltar sin escrituras | `DiscoverVerticalAndCancelledGesturesDoNotVoteAndSkipHasNoWrite` |

La prueba de altura espera al final de la entrada visual antes de comparar skeleton y fotos. La comprobación offline espera la confirmación de deshacer antes de leer IndexedDB. La nueva prueba de botones falló primero por ausencia del recorrido animado, confirmando la regresión antes de implementar.

Revisión independiente focalizada: se corrigió una posible animación de entrada superpuesta al llegar contenido tardío. El revisor comprobó los cambios y no encontró bloqueos. También se distingue la pérdida de captura del hijo, que se produce al transferir la captura táctil a la tarjeta, de una cancelación real. No hay cambios de API, algoritmo, sincronización ni datos de inventario. Safari e iPhone físico siguen sin verificarse.
