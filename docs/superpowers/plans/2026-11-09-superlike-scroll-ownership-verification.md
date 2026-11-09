# Superlike sin desplazar la página durante el arrastre

El usuario confirmó que la página se mueve mientras arrastra la tarjeta hacia arriba. Se conserva el gesto aprobado: mantener 320 ms, tolerar 16 px y subir al menos 80 px. No cambian los pesos, API, sincronización ni inventario.

## Causas reproducidas

1. Los primeros movimientos menores de 16 px después de armar la estrella no prevenían el scroll. Cuatro casos Chromium/WebKit fallaron antes de la corrección (`superlike-scroll-ownership-red.trx`). Ahora el gesto armado consume también esos primeros movimientos y suelta los recursos al terminar.
2. Si la foto sustituía al skeleton durante la pulsación, los eventos seguían dirigidos al elemento original, ya desconectado. Los listeners delegados en la página perdían el resto del gesto. `SuperLikeHoldSurvivesPhotoReplacingTheOriginalTouchTarget` reprodujo el fallo con entrada táctil nativa CDP antes del cambio (`superlike-photo-touch-red.trx`) y pasó después (`superlike-photo-touch-green.trx`). Los listeners del gesto se vinculan al target original y se liberan con AbortController al soltar, cancelar, retirar la tarjeta o navegar.

La preparación del fixture WebKit espera el inicio autenticado después de la recarga, antes de navegar a Descubrir. Evita cancelar la carga del runtime; no se amplían los timeouts de las aserciones del gesto. Se retiró la instrumentación temporal de diagnóstico.

## Verificación

Comando final: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~PublishedPwaOfflineTests.SuperLike|FullyQualifiedName~DiscoverTouchSwipe|FullyQualifiedName~DiscoverHeldTouch|FullyQualifiedName~DiscoverVerticalAnd|FullyQualifiedName~DiscoverHorizontalSwipe' --nologo -v quiet --logger 'trx;LogFileName=superlike-scroll-ownership-verified.trx' --results-directory artifacts/discover`.

Resultado final: **22 correctas, 0 fallos, 0 omitidas**, 3 min 21 s. TRX: `artifacts/discover/superlike-scroll-ownership-verified.trx`.

La cobertura incluye: página previamente desplazada que permanece quieta durante el gesto, scroll normal disponible después, sustitución de skeleton por foto, primeros movimientos pequeños en Chromium y WebKit, cancelar sin votar, arrastre lateral, botón/teclado, movimiento reducido y deshacer. Chromium usa entrada nativa CDP; WebKit usa replay DOM de los eventos entregados. No se ha probado un iPhone físico.

Revisión independiente estática: sin hallazgos concretos de regresión respecto a `76890e4`; revisó liberación de listeners, navegación, retirada de tarjeta, ratón, gesto lateral y scroll normal.

La publicación se valida comparando el módulo servido por `mi-ropero.vercel.app` con la fuente del commit probado, además de verificar la rama main. Recibo local excluido de Git: `artifacts/discover/superlike-scroll-ownership-release.json`.
