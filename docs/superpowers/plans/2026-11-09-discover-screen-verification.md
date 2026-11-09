# Verificación de Descubrir en una pantalla

## Cambio aprobado

Vista fija de la web: conjunto entero con fotos de estudio sin recortar, votos visibles, saltar/deshacer/ocasión compactos y ayuda/última valoración en un diálogo. Se conserva la navegación y la semántica de los votos; no se escriben usos, outfits ni cambios de inventario al navegar.

La ruta acota el shell con `100dvh` y safe areas. El collage dispone el pantalón a la derecha en conjuntos de tres prendas y admite hasta doce fotos. La carga por lotes existente no cambia. El scroll se bloquea solo mientras está montada esta ruta; el diálogo permanece fuera del contenedor CSS y conserva su scroll, cierre y foco.

## Decisiones de ajuste

- En horizontal con poca altura, acciones a la derecha de la tarjeta para que las fotos mantengan un área útil. La navegación se presenta con iconos y sus nombres accesibles se conservan.
- Texto al 200 %: controles con mínimo de 44 px y modo compacto por tamaño de contenedor; se conservan fotos y acceso a ayuda/navegación.
- Los votos permanecen en el DOM durante carga/vacío y se deshabilitan. Así el skeleton no ocupa temporalmente el espacio de las acciones.
- Ayuda reutiliza la gestión de foco/inert de `wardrobeUi`, mediante un módulo collocated y wrapper tipado.
- Los tests que forzaban scroll como guarda contra movimiento externo lo habilitan explícitamente; la pantalla real ya no ofrece scroll. La prueba de sustitución de skeleton deja de imponer 2200 px, que trasladaban el punto táctil fuera del viewport, y comprueba la coordenada antes de enviar la entrada.

## Evidencia

| Requirement | Evidence |
| --- | --- |
| Conjunto y votos completos, sin scroll ni solapamiento | `DiscoverEntireLookAndVoteControlsFitTheViewport`: Chromium 320×568, 375×667, 390×844, 844×390, 1280×800 y WebKit 390×844. Rojo observado en la geometría antigua de Chromium; el primer fallo WebKit fue de preparación y se documenta aparte. |
| Fotos y controles quietos mientras llega el lote | `DiscoverPhotoBatchKeepsFramesAndControlsStillUntilEveryPhotoIsReady`, posiciones x/y/anchura/altura con tolerancia de 1 px. |
| Texto ampliado y ayuda accesible | `DiscoverVoteControlsRemainReachableWithLargeText`, raíz a 32 px en 320×568 y 844×390; verifica votos, fotos, enlaces y cierre del diálogo. Rojo reproducido en la fila anterior. |
| Carga del mazo mantiene votos deshabilitados en su sitio | `DiscoverVoteControlsKeepTheirPlaceWhileDeckIsLoading`, 160 accesorios de fixture provocan los yields reales de búsqueda y MutationObserver registra la transición al cambiar ocasión. Al restaurar temporalmente el markup anterior observó 0 votos donde se requerían 3; restaurado el cambio después del rojo. |
| Diálogo y navegación posterior | `DiscoverHelpReturnsFocusAndLeavingRestoresPageScrolling`: Escape, retorno de foco y scroll normal en Armario. |
| Arrastre, cancelación, preferencias y deshacer | Regresión publicada de todos los casos `PublishedPwaOfflineTests.Discover` y `.SuperLike`; incluye entrada táctil nativa CDP y movimiento reducido. |

Se observaron y corrigieron dos problemas del harness: mobile WebKit no admite Mouse.Wheel y usa PageDown para la comprobación del scroll; bloquear la sincronización inicial impide terminar la autenticación y no representa la carga del mazo. Esa prueba se sustituyó por la transición real de ocasión, comprobada roja con el markup anterior.

Revisión independiente: collage separado de la página; revisión de pantalla y cierre de los hallazgos P2 de controles/carga/texto ampliado. No quedan hallazgos P1/P2 en el alcance revisado tras sus correcciones.

## Resultado final

**40 casos distintos verificados, sin fallos pendientes.** La pasada completa `discover-screen-final-verified.trx` terminó con 39 correctas y un fallo de preparación WebKit (seguía en «Abriendo tu armario…» antes de enviar el gesto). Sin cambiar producción, se añadió la espera de disponibilidad de la pantalla a los replays WebKit, conservando los timeouts/aserciones del gesto. La repetición focalizada de 6 casos terminó con 6 correctas, 0 fallos y 0 omitidas (`discover-screen-webkit-readiness-verified.trx`, 1 min 27 s). Su unión cubre los 40 casos de la pasada completa; resumen parseado en `artifacts/discover-screen/verification-summary.json`.

Pasada completa: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~PublishedPwaOfflineTests.Discover|FullyQualifiedName~PublishedPwaOfflineTests.SuperLike' --nologo -v quiet --logger 'trx;LogFileName=discover-screen-final-verified.trx' --results-directory artifacts/discover-screen`.

Repetición focalizada: mismo comando con filtro `FullyQualifiedName~SuperLikeSmallDeliveredTouchDriftDoesNotPermanentlyDisarmHold|FullyQualifiedName~SuperLikeOwnsFirstSmallMoveAfterArmingAndSuppressesReleaseClick` y log `discover-screen-webkit-readiness-verified.trx`.

No se repite la batería completa después de corregir únicamente la preparación de esas pruebas. Producción es la misma fuente verificada en la pasada de 40 casos.

Capturas locales excluidas de Git en `artifacts/discover-screen/`. Son fixtures de imagen sintéticos para medir geometría. WebKit de escritorio emula el viewport móvil; no se afirma prueba en un iPhone físico, su barra del navegador o sus safe areas reales.

No se modifican API, dependencias, workflows ni datos reales. La publicación, si se realiza, se verifica por la rama main, el módulo servido, la hoja de estilos y el manifiesto de la PWA.
