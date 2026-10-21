# Primera entrega: Armario visual y diagnóstico de escritorio

Fecha: 21 de octubre de 2026. Rama: `codex/desktop-modernization`, base anterior `f16d485`.

## Alcance de esta entrega

Maqueta interactiva local de Armario, filtros y ficha, con 65 fotos frontales de estudio existentes. SQLite se abre en solo lectura para generar la muestra. Los derivados WebP se guardan bajo `artifacts/desktop-gallery-preview/photos`; no se modifican fotos ni registros del inventario.

El diseño se revisa en un navegador, pero es una maqueta de la futura interfaz WPF: no sustituye la aplicación, no enlaza sincronización y no demuestra el rendimiento de la implementación final. Añadir, editar, otras secciones y recomendaciones se identifican expresamente como pendientes de conectar. Favoritas y filtros solo cambian el estado temporal de la muestra.

## Abrir y reproducir la maqueta

- Entrada generada: `artifacts/desktop-gallery-preview/index.html`.
- Capturas: `artifacts/desktop-gallery-preview/captures/armario-1024.png`, `armario-1280.png`, `armario-1440.png`, `ficha-1440.png`, `filtros-1440.png`, `sin-resultados.png` y `cargando.png`.
- Fuentes reproducibles: `tools/desktop-gallery-preview/`.
- Preparación: `prepare.mjs <dataRoot> <outputRoot> <nodeModules>`; solo exporta los metadatos necesarios y miniaturas de estudio.
- Validación: `review.mjs <previewRoot> <nodeModules>` utiliza Playwright sobre el archivo local.

La revisión automática rechazó iniciar el servidor local de previsualización. Se sustituyó por un archivo HTML autocontenido en cuanto a datos, con recursos locales, sin iniciar ese servidor por otra vía.

## Resultado de revisión con Playwright

| Ventana de navegador | Columnas | Tarjetas al menos parcialmente visibles | Desbordamiento horizontal |
|---|---:|---:|---|
| 1024 × 800 | 4 | 8 | No |
| 1280 × 800 | 5 | 10 | No |
| 1440 × 900 | 6 | 18 | No |

Los tamaños son píxeles CSS, escala de captura 1. Se comprobó abrir/cerrar ficha, abrir/cerrar filtros, filtrar categoría (17 pantalones), búsqueda sin resultados, favorita + filtro de favoritas, cambio de densidad y plegado del sidebar. No hubo errores JavaScript. Esto no sustituye una revisión de escala, teclado y accesibilidad de la futura vista nativa.

## Qué ejecutable abre realmente el usuario

El escritorio y la barra de tareas apuntan a:

`C:\Users\David\AppData\Local\MiRopero\releases\animated-icons-2026-10-15\Wardrobe.App.exe`

Ambos conservan el directorio de trabajo del proyecto principal. No apuntan al paquete del 21 de octubre generado anteriormente. No se modificaron los accesos directos en esta entrega.

## Medición del proceso publicado

Se ejecutaron ambas versiones tres veces, una tras otra, usando copias temporales del mismo catálogo, fotos y preferencias. Se deshabilitó la configuración API del hijo para evitar heredar la conexión de sincronización. Se cerraron únicamente los procesos iniciados por el instrumento.

| Medida | Versión que abre el icono (15/oct) | Candidata anterior (21/oct) |
|---|---:|---:|
| Ventana detectada, mediana | 3000 ms | 715 ms |
| Ventana detectada, peor muestra | 3050 ms | 771 ms |
| Memoria de trabajo tras navegar, mediana | 481,9 MiB | 1874,1 MiB |
| Memoria de trabajo tras navegar, peor muestra | 531,4 MiB | 1910,7 MiB |
| Memoria privada tras navegar, mediana | 412,2 MiB | 1832,4 MiB |

La candidata aparece antes pero consume aproximadamente 3,9 veces la memoria de trabajo de la versión instalada en la mediana de esta muestra. **No cumple el criterio para activarse.** La fase de rendimiento debe investigar la ruta de imágenes y vistas que permanece tras pasar por Armario y Mis outfits.

### Qué significan y qué no significan estos tiempos

- Caché del sistema de archivos caliente; no son cinco arranques fríos ni una batería final de aceptación.
- La ventana detectada y `WaitForInputIdle` no demuestran que ya se haya dibujado la primera foto o terminado las ideas del día.
- La memoria se registra tras abrir Armario y Mis outfits y esperar 1,5 s; no es la memoria mínima de arranque ni necesariamente el máximo absoluto de la sesión.
- Las llamadas de navegación incluyen el viaje de UI Automation, 100 ms de espera y el retorno a input-idle. Sus valores (~2,1–2,6 s) no se presentan como latencia pura de una ruta WPF.
- Se usó el tamaño de ventana predeterminado de cada paquete; no se capturó DPI en esta pasada. La comparación es un diagnóstico inicial, no la validación de layout a igual viewport requerida para la salida final.
- No se midió aún el primer contenido útil, primera miniatura ni latencia visual exacta de la sección. Se instrumentarán por separado al cambiar el arranque.

Resultados completos: `artifacts/desktop-gallery-preview/baseline-installed.json` y `baseline-candidate.json`. Instrumento: `tools/desktop-gallery-preview/measure-startup.ps1`.

## Corrección del comprobador de salida

`ReleaseProcessRunner` lee stdout/stderr concurrentemente y aplica el mismo plazo a espera de proceso y lectura de ambos canales. Ante cancelación/timeout termina el árbol de procesos propio.

Validación dirigida: `Wardrobe.App.Smoke.exe --release-process-check`, salida 0 y seis afirmaciones correctas:

1. `Release runner preserves successful output and diagnostics`.
2. `Release runner drains both saturated pipes without deadlocking` (512 KiB por canal).
3. `Release runner reports a failing exit code without swallowing diagnostics` (código 17 literal).
4. `Release timeout covers inherited open output pipes`.
5. `Release timeout terminates the entire child process tree`.
6. `Release cancellation cleans up the running process`.

La compilación conserva los avisos existentes de ImageSharp 3.1.12 y el aviso nullable de `TodayChecks`. La corrección de este instrumento no implica haber corregido la lentitud de la app.

### Resultado previo del gate (antes de las correcciones posteriores)

El gate ahora propaga un fallo real con código de salida 1: pasaron captura de procesos, fotos, movimiento, sidebar, shell, Hoy y navegación; el grupo de ficha/outfits encontró un selector antiguo ambiguo de `FavoriteChecks` (dos checkboxes con el mismo slot). Se corrigió el selector para distinguir fijar pieza de cambiar pieza.

La repetición dirigida de `--details-builder-check` completó los checks de favoritos y llegó al creador, donde falló `OutfitCreationChecks` en la línea que presupone que abrir la foto ya ha sustituido el dashboard por `PhotoViewer` (`InvalidCastException`, línea 34). El origen exacto de esa segunda regresión queda por investigar; no se presenta como un problema únicamente del test ni como resuelto. El último grupo de sincronización del gate no llegó a ejecutarse en esta pasada.

**Estado de aquella pasada: el gate no estaba verde y la candidata no era activable.** El resultado posterior y vigente aparece al final de este informe.

## Siguiente paso

La maqueta ya está aprobada y la galería nativa está implementada. Completar las pantallas restantes y la aceptación de escala antes de sustituir el acceso directo instalado.

## Avance tras aprobar la maqueta

El usuario aprobó la maqueta y la implementación sigue siendo WPF nativa. La galería abre directamente todas las prendas, con 4/5/6 columnas comprobadas a 1024/1280/1440 unidades lógicas, fotos 4:5, búsqueda visible, familias superiores y tamaño de tarjeta seleccionable. La ficha aparece dentro de la app sin destruir el scroll de la galería.

Las cargas de metadatos fotográficos quedan serializadas y las tiras fuera del viewport no inician su preparación. Para la galería se resuelve únicamente la foto principal; las otras fotos originales, traseras y etiquetas se preparan al abrir el visor. Las miniaturas derivadas se almacenan atómicamente en una caché local separada, con 48 entradas de memoria y presupuesto de 128 MiB de disco. No se cambian fuentes ni preferencias original/estudio.

Una prueba descartó la primera hipótesis de memoria: los PNG intermedios de WebP ya contenían píxeles reducidos (160×200); no se aplicó una corrección especulativa al decoder.

### Comparación intermedia del ejecutable

Mismas condiciones y herramienta que la base, tres muestras de caché caliente, copia temporal del catálogo, API deshabilitada:

| Versión | Ventana: mediana | Memoria tras navegación: mediana |
|---|---:|---:|
| Acceso directo instalado de 15 de octubre | 3000 ms | 481,9 MiB |
| Candidata anterior de 21 de octubre, descartada | 715 ms | 1874,1 MiB |
| Nueva galería, compilación local intermedia | 754 ms | 228,4 MiB |

Datos completos: `artifacts/desktop-gallery-preview/baseline-gallery.json`. La nueva galería tuvo muestras de ventana 1998/754/658 ms y memoria 410,2/228,4/224,4 MiB. La primera muestra no cumple la meta de 1 s. Esta medida precede a la incorporación posterior del coordinador de arranque: no se atribuye ese resultado al coordinador aún sin remedir.

No son medidas de arranque frío del sistema ni latencia visual exacta: UI Automation incluye su propia espera. Quedan pendientes la comparación final del paquete, navegación prolongada, escalas y primera foto. **No se ha cambiado el acceso directo ni se declara finalizada toda la modernización.**

## Resultado vigente: implementación nativa verificada

Paquete local: `artifacts/desktop-gallery-release-verified`. SHA-256 de `Wardrobe.App.dll`: `BB91376A95EEB3C671F9494E3067F5BCC988675F57A006E7E686AE6E3081D1EE`. La base de Git sigue siendo `f16d485` con cambios locales sin commit; el hash identifica el binario medido y no se atribuye ese binario solo al commit base.

### Gate y revisión independiente

`Wardrobe.App.Smoke.exe <repositorio-real> --desktop-release-gate` terminó con código 0 y el mensaje final completo de PASS. Sus 17 grupos incluyen captura de procesos, coordinador y ventana real de arranque, galería virtualizada, caché, carreras de imágenes, restauración de tiras, movimiento, sidebar, shell, Hoy, navegación, galería nativa, fichas/outfits, editor contextual y sincronización. Registro: `artifacts/desktop-gallery-preview/release-gate-final.log`.

La revisión independiente identificó ocho asuntos; se comprobaron y corrigieron en una pasada:

- Perfil/clima: una barrera reproduce el cambio antes de la primera lectura del trabajador; se conserva el propietario inicial y se valida el clima mediante el lease existente.
- Fotos al restaurar vista: `Loaded` rearma la detección de viewport y una carga no ejecutada puede reintentarse.
- Apertura tardía: generación de navegación, solicitud y vida de ventana impiden abrir una foto abandonada.
- Teclado: las flechas mueven el foco al contenedor seleccionado.
- Arranque: el informe opcional de revisión fotográfica no convierte un catálogo Ready en un falso fallo de inicialización.
- Procesos: un Job Object de Windows conserva la propiedad de descendientes aunque termine el padre; ocho afirmaciones de proceso correctas, incluyendo el caso huérfano.
- Pruebas de fotos: doce solicitudes frías solapadas generan una sola imagen; cancelar un consumidor no cancela el resto. A→B rechaza la finalización tardía de A, incluso con un cargador que ignora cancelación.
- Editor: expectativas actualizadas al diseño sin modo global; guardar, descartar, alta, validación y borradores están incluidos en el gate.

También se corrigieron dos defectos observados durante esta entrega: ficha abierta sin ninguna pestaña seleccionada y presentación fotográfica antigua aplicada después de cambiar la elección de foto. Ambos tuvieron una prueba fallida y una repetición satisfactoria tras la corrección.

### Diez reaperturas del paquete actualizado

Misma herramienta, copia desechable del catálogo real, API deshabilitada, caché del sistema caliente; ninguna sincronización real ni modificación del inventario original:

| Medida | Resultado |
|---|---:|
| Ventana visible: mediana | 537,5 ms |
| Ventana visible: peor muestra | 1154 ms |
| Memoria de trabajo tras navegar: mediana | 196,2 MiB |
| Memoria de trabajo: peor muestra | 212,4 MiB |

Registro completo: `baseline-gallery-verified.json`. El peor arranque supera la meta de 1 s; no se presenta como cumplida en todas las muestras. No se ha medido un arranque frío real del sistema.

### Navegación repetida en un mismo proceso

`measure-navigation.ps1` completó 60 recorridos por Armario, Mis outfits y Hoy, cerrando el overlay entre recorridos. Cada sección siguió respondiendo. Memoria de trabajo al recorrido 20: 279,8 MiB; al 40: 312,4 MiB; al 60: 286,5 MiB. Los últimos veinte recorridos oscilaron entre 277,7 y 313,2 MiB; tras esperar tres segundos, 292,4 MiB / 208 MiB privados. En esta muestra se observa calentamiento seguido de oscilación, no un crecimiento continuo hasta los 1,8 GiB de la candidata descartada.

Registro: `navigation-60-verified.json`; también se conserva una pasada de veinte recorridos. Los tiempos de Invoke/WaitForInputIdle incluyen el transporte de UI Automation y no sustituyen una medida de renderizado visual exacta. La solicitud de tamaño fue limitada por el entorno de escritorio: se registró un rectángulo físico de 1044×788; no se declara una escala DPI concreta ni una comparación de viewports idénticos contra la instalación antigua.

Capturas nativas exportadas: `artifacts/desktop-gallery-preview/native-gallery-verified.png` y `native-detail-verified.png`. Las comprobaciones visuales forzadas a 1024/1280/1440 unidades lógicas acreditan 4/5/6 columnas; son distintas de la geometría del proceso externo medida arriba.

### Pendiente antes de activar como versión definitiva

Completar el aspecto y retención de las demás vistas (Hoy, creador/Mis outfits, Ajustes), ampliar la revisión de DPI/texto grande y medir primera foto/arranque frío real. Conservar los avisos de dependencias existentes como deuda identificada; no se han silenciado ni actualizado paquetes fuera de alcance.

No se ha sustituido el acceso directo del escritorio o de la barra de tareas. No se han hecho commits, push, merge ni despliegues web.
