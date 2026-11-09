# Arrastre directo en Descubrir

Petición del usuario tras aprobar la pantalla sin scroll: tomar la tarjeta al pulsar y poder subirla directamente. Se sustituye la pulsación de 320 ms por arrastre inmediato, manteniendo los votos laterales, los 80 px mínimos para confirmar superlike al soltar y la tolerancia de 16 px para elegir dirección. La tarjeta sigue también los primeros píxeles; tocar, cancelar, bajar o soltar bajo umbral no vota. Dos dedos cancelan el arrastre y conservan el zoom.

Implementación focalizada en `Descubrir.razor.js`: captura inmediata para ratón y seguimiento del target original para touch; feedback de agarre y estrella solo al identificar subida; sin temporizador de armado. Se actualiza la ayuda y las pruebas cuyo contrato era mantener pulsado. No se cambia la valoración, sus pesos, API, sincronización ni inventario.

- [x] Reproducir rojo: gesto completo sin dar tiempo a temporizadores, primer movimiento de 6 px, Chromium y WebKit; captura de ratón al pulsar.
- [x] Cambiar start/move/end, conservar cancelación, foto sustituida y captura/liberación.
- [x] Adaptar ayuda y comprobar toque corto, bajada, cancelación y capacidad antigua sin superlike.
- [x] Revisar y ejecutar las regresiones táctiles necesarias.
- [ ] Integrar y comprobar la versión publicada.

Verificación inicial: las tres pruebas positivas fallaban con el gesto anterior; las cinco pruebas nuevas pasan tras quitar el temporizador (Chromium y WebKit, arrastre inmediato de 6 px, captura de ratón, rechazo de toque corto, bajada, diagonal ambigua, cancelación, dos dedos, pérdida de foco y capacidad antigua). La revisión independiente no encontró fallos bloqueantes. Pruebas con datos sintéticos locales; iPhone físico no probado.

Verificación final local: 24 regresiones publicadas correctas, además de las cinco nuevas (29 casos distintos). Incluyen touch nativo de Chromium, movimiento reducido, botones/teclado y deshacer, fallo de almacenamiento, reemplazo de la foto durante el arrastre, ayuda y recuperación del scroll al abandonar Descubrir. Resultados TRX en `artifacts/discover-direct-drag/`. El recibo de publicación con commit, árbol y hashes públicos se conserva en `publication-verification.json` de esa misma carpeta una vez comprobado el despliegue; ese archivo no se versiona.

## Corrección posterior: cambiar de dirección sin soltar

El usuario reprodujo que empezar hacia un lado impedía terminar hacia arriba. La prueba touch nativa confirmó el fallo: el atributo de dirección permanecía en `right` cuando debía ser `up`. Causa: los indicadores `horizontal` y `up` quedaban fijados por el primer movimiento.

Se recalcula la dirección a partir del desplazamiento actual y de nuevo al soltar, manteniendo distancias y predominio de dirección. La tarjeta sigue el dedo en ambos ejes; cambiar de sentido o volver al centro actualiza también los indicadores y elimina la estrella anterior. Bajar o quedar en diagonal ambigua no confirma ningún voto. Cancelación explícita, scroll externo y capacidad de superlike mantienen sus protecciones. No cambian API, almacenamiento ni puntuación de las valoraciones.

Pruebas de regresión y recibo de despliegue de esta corrección: `artifacts/discover-direction-change/`. Incluyen los dos sentidos laterales hacia arriba, subida hacia ambos lados, inversión lateral, vuelta al centro, diagonal ambigua y última posición de liberación; además, un gesto touch nativo verifica que solo se guarda el superlike al soltar.

La revisión independiente detectó un borde azul obsoleto cuando la liberación aportaba una dirección distinta del último movimiento. Se aplica también esa posición final al feedback antes de votar; los casos de liberación hacia arriba, derecha e izquierda comprueban el indicador durante la llamada de voto.

Verificación final de esta corrección: 17 casos correctos en la app compilada (Chromium y WebKit). `DiscoverSidewaysTouchCanTurnUpAndSaveOnlySuperLike` reproduce el fallo original y verifica un único superlike guardado; `DiscoverDragUsesCurrentDirectionAndOnlyVotesOnRelease` comprueba diez recorridos por motor. También pasan las regresiones de movimiento reducido, primer movimiento, ratón, cancelación, gesto lateral, foto sustituida, scroll externo y navegación posterior. Revisión independiente final sin observaciones pendientes. Sin validación en iPhone físico.
