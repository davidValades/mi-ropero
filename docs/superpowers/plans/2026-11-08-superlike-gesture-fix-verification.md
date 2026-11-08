# Corrección del gesto superior de superlike

El usuario informó de que el gesto superior no funciona. Se verificó que el módulo publicado coincidía con el commit instalado en producción y que `/health` anunciaba `superLikeProtocol=1`.

## Causa reproducida y cambio

El código cancelaba el temporizador al superar 8 px, aunque no reconocía una intención hasta superar 12 px. Un touchmove de 10 px entregado durante la pulsación impedía armar el superlike aunque se continuara manteniendo el dedo. La reproducción falló tanto en Chromium como en WebKit antes del cambio.

Se unificó la tolerancia en 16 px y se mantuvieron la pulsación de 320 ms y la subida mínima de 80 px. Se impide armar/confirmar el superlike si la página se ha desplazado. Esa protección solo cancela intención vertical, conservando los votos laterales ante un pequeño desplazamiento de página. Se aclaró la instrucción para esperar la estrella azul.

No hay cambios de API, sincronización, pesos ni datos reales.

## Verificación final

Comando: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~PublishedPwaOfflineTests.SuperLike|FullyQualifiedName~DiscoverTouchSwipe|FullyQualifiedName~DiscoverHeldTouch|FullyQualifiedName~DiscoverVerticalAnd|FullyQualifiedName~DiscoverHorizontalSwipeStill' --nologo -v quiet --logger 'trx;LogFileName=superlike-gesture-fix-final.trx' --results-directory artifacts/discover`.

Resultado: **15 correctas, 0 fallos, 0 omitidas**, 1 min 46 s. TRX: `artifacts/discover/superlike-gesture-fix-final.trx`.

| Requisito | Evidencia |
| --- | --- |
| Pequeño movimiento entregado durante la pulsación | `SuperLikeSmallDeliveredTouchDriftDoesNotPermanentlyDisarmHold`, Chromium y WebKit; rojo antes del cambio |
| Mantener sobre fotos cargadas y registrar una única reacción | `SuperLikeHoldToleratesSmallFingerDriftOverLoadedPhoto`, entrada CDP táctil real de Chromium |
| La página desplazándose no arma el superlike | `SuperLikePageScrollDuringHoldCannotArmOrVote`; rojo antes de la protección |
| Los votos laterales toleran un pequeño desplazamiento de página | `DiscoverHorizontalSwipeStillWorksAfterSmallPageMovement`; rojo antes de limitar la protección a la intención vertical |
| Botón/teclado, offline, deshacer, movimiento reducido y cancelación | Flujos SuperLike publicados existentes, incluidos en la pasada final |
| Mantener y cancelar, retorno bajo umbral y salida lateral | `DiscoverHeldTouchShowsGradualFeedbackAndSpringsBackWithoutVoting`, `DiscoverVerticalAndCancelledGesturesDoNotVoteAndSkipHasNoWrite`, `DiscoverTouchSwipeFliesFromTheFingerAndSavesOnce` |

Se detectó una posible carrera preexistente en la prueba lateral: esperaba visibilidad, no registro de los eventos. Las entradas táctiles esperan ahora la señal existente `data-arrived=true`, que se fija al inicializar el módulo o su observador. La prueba lateral aislada también pasó en ambas direcciones; no se atribuye su fallo intermitente exclusivamente a esa carrera.

Revisión independiente estática: sin bloqueos P1/P2. Chromium cubre entrada nativa CDP; WebKit reproduce el flujo de pequeños eventos entregados con un replay DOM, ya que su constructor Touch no está disponible en esta plataforma. No se afirma validación sobre un iPhone físico. El usuario aún no había respondido a la pregunta opcional sobre la fase exacta que falla; se corrigió independientemente el caso reproducido.

La publicación se verifica con Vercel READY, SHA de main y comparación del módulo público contra la fuente probada. Recibo local excluido de Git: `artifacts/discover/superlike-gesture-fix-release.json`.
