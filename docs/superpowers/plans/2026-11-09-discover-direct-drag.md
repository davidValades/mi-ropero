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
