# Mi Ropero de escritorio: nuevo diseño centrado en la galería

**Estado:** maqueta aprobada. Galería, miniaturas, arranque diferido, Hoy retenido, outfits visuales, Ajustes y compositor adaptable verificados. Rutas restantes, sesión compartida y aceptación final pendientes; no se ha activado una nueva versión instalada.

**Fecha:** 21 de octubre de 2026.
**Origen:** el usuario rechaza la carga lenta, la galería de una columna y una navegación que sigue pareciendo antigua. Pide un plan para que toda la aplicación sea visual, intuitiva, minimalista y sencilla.

## Qué sustituye esta propuesta

La galería vertical de la modernización anterior queda descartada como diseño. La versión `2026.10.21-desktop-modernization` no se activará como versión definitiva basándose en las verificaciones anteriores.

La sustitución se limita a la presentación y a la coordinación de carga que lo requiera. Las fotos, prendas, outfits y datos del usuario siguen siendo la fuente de verdad. Cachés, cancelación y otros componentes existentes solo se conservan si sirven al nuevo diseño y superan medidas y pruebas reales.

## Problemas confirmados y límites de la revisión

| Evidencia actual | Consecuencia | Decisión propuesta |
|---|---|---|
| `MainWindow.xaml`: `ItemsList` usa un `VirtualizingStackPanel` con tarjetas estiradas horizontalmente. | Una prenda ocupa una fila entera, desaprovechando el ancho. | Galería adaptable de varias columnas con virtualización por filas. |
| `MainWindow.Navigation.cs`: Armario abre primero `FamilyHome`; las categorías se presentan además en `FamilyNav` y `CategoryFilter`. | Hay rutas y niveles redundantes antes de ver ropa. | Armario abre directamente las prendas; las familias pasan a filtros compactos. |
| El constructor inicializa almacenamiento, importa semillas y carga el catálogo antes del primer `Loaded`. | La ventana depende de trabajo previo a su primer dibujo. | Mostrar primero la estructura y cargar el catálogo después, sin permitir escrituras antes de estar listo. |
| `LoadCatalog` vacía y reconstruye `_allRows`; `LeaveToday` elimina la vista y sus servicios. | Volver a una sección puede repetir lecturas, composición y preparación. | Mantener vistas y snapshots con invalidación explícita y memoria acotada. |
| `DesktopTodayController.RefreshAsync` llama a `catalog.Read()` antes del primer `await`; `Read` consulta tablas, serializa y calcula un hash. | Parte del trabajo de ideas puede ejecutarse en el hilo de interfaz. | Medirlo por separado y desplazar lectura/cálculo fuera del hilo UI, preservando las validaciones de perfil y versión. |
| El gate lee `StandardOutput.ReadToEnd()` y después stderr antes de aplicar `WaitForExit(timeout)`. | Su límite de dos minutos no cubre esas lecturas; no demuestra que toda la salida haya terminado. | Corregir el gate y registrar un resultado final verificable antes de instalar. |

La inspección confirma estas rutas de trabajo, no cuánto aporta cada una a la demora en el equipo real. No hay una comparación empaquetada completa de arranque y navegación que permita dar por resuelto el rendimiento.

## Enfoque recomendado

Reconstruir la presentación WPF alrededor de una galería de imágenes y mantener las funciones locales existentes. Es la opción que permite concentrarse en esta experiencia sin introducir a la vez una migración de almacenamiento y sincronización.

Alternativas consideradas: migrar a WinUI ampliaría la reescritura de controles y pruebas; alojar la web en un contenedor exigiría resolver el acceso local a datos, fotos y trabajo sin conexión. No son requisitos para conseguir la cuadrícula y la navegación solicitadas.

## Distribución principal

```text
┌──────────────────┬──────────────────────────────────────────────────────┐
│ MI ROPERO        │ Armario           Buscar prendas…       + Añadir    │
│                  │ Todas  Arriba  Pantalones  Calzado  Abrigos  ···     │
│ Hoy              │ 64 prendas         Tamaño de fotos     Filtros      │
│ Armario          │                                                      │
│ Mis outfits      │ [ FOTO ]  [ FOTO ]  [ FOTO ]  [ FOTO ]  [ FOTO ]     │
│ Estadísticas     │  Marca     Marca     Marca     Marca     Marca       │
│                  │  Color     Color     Color     Color     Color       │
│                  │                                                      │
│                  │ [ FOTO ]  [ FOTO ]  [ FOTO ]  [ FOTO ]  [ FOTO ]     │
│ Ajustes          │                                                      │
│ ● Al día         │                                                      │
└──────────────────┴──────────────────────────────────────────────────────┘
```

Los contadores del boceto son ilustrativos. El contenido real procede del catálogo.

### Armario

- Entrada directa a la galería completa, con búsqueda visible y familia activa reconocible.
- Objetivo de 4–6 columnas en ventanas habituales; adaptación a menos columnas cuando el espacio o la escala de texto lo exijan.
- En una ventana de 1280 × 800 unidades lógicas: al menos cuatro columnas y dos filas reconocibles, sin recortes horizontales.
- Fotos 4:5, sin cortar la prenda, con un tamaño uniforme. Una opción discreta permite elegir tarjetas pequeñas, medianas o grandes.
- Bajo la foto: marca o nombre y color/tipo en dos líneas como máximo. Estado de lavado o ficha incompleta solo cuando corresponda; sin repetir identificadores y datos técnicos en todas las tarjetas.
- Favorita y menú contextual como acciones secundarias. Un clic abre la ficha; cerrar devuelve al mismo filtro, selección y posición de desplazamiento.
- Filtros avanzados en un único panel derecho: color, marca, talla, temporada, ocasión y disponibilidad. Mostrar filtros activos y una acción para limpiarlos.
- «Favoritas» es un filtro del catálogo, no otro destino que repita el armario.

### Navegación y apariencia

- Un sidebar de aproximadamente 200 unidades lógicas, plegable a una banda de iconos de 64. Estado activo claro; etiquetas y tooltips accesibles.
- Hoy, Armario, Mis outfits y Estadísticas como destinos; Ajustes anclado abajo.
- Retirar el cambio global Usar/Gestionar: consultar y editar se resuelven desde cada ficha. Sincronización, copias, papelera y preferencias viven en Ajustes.
- Una cabecera por pantalla, una acción principal y un único scroll principal. El panel de ficha tiene su propio scroll cuando está abierto.
- Fondo marfil, superficies claras, texto oscuro y verde como acento. Espaciado de 8/16/24/32; tipografía legible; iconos coherentes y botones con un mismo sistema visual.
- Menos cajas, bordes, títulos repetidos y frases explicativas permanentes. Animaciones breves y discretas; respetar reducción de movimiento. No usar desenfoques por tarjeta ni animaciones continuas.

### Ficha y edición

- En ventanas anchas, ficha lateral con foto e Información | Conjunto | Actividad; en ventanas estrechas, modal interno ancho o casi completo.
- La galería permanece como contexto. Cambiar pestaña no reconstruye toda la ficha.
- Editar es una acción explícita. Formulario por secciones, autocompletado de marcas existente, color visual y campos pendientes resumidos.
- Elegir original o estudio y ampliar una foto siguen disponibles. Las imágenes existentes no se regeneran.
- Guardar y Cancelar permanecen accesibles. Cerrar una edición con cambios ofrece guardarlos o descartarlos.

### Hoy

- Cabecera corta, clima diario compacto y accesos rápidos sin botones duplicados.
- Hasta tres propuestas de outfit bien compuestas, con fotos proporcionadas y acciones Ponérmelo / Cambiar.
- Mostrar inmediatamente el contenido local disponible; clima, ideas e idea de compra se actualizan por separado.
- Lavandería y tareas de completar datos quedan plegadas y en posición secundaria.

### Mis outfits y creación

- Galería de conjuntos con composición fotográfica uniforme, búsqueda y acciones secundarias en menú.
- Editor con composición a un lado y selector de prendas al otro; preservar parte superior, capa intermedia, pantalón, calzado y abrigo opcional.
- Selector compacto Fácil/Tonal/Contraste, selección visible de qué piezas cambiar y barra de acciones accesible.
- Ponérmelo hoy funciona sin obligar a guardar el conjunto. Mantener editar, borrar y la política actual de lavado y disponibilidad.
- El rediseño no altera la puntuación ni las reglas de recomendación.

### Estadísticas y Ajustes

- Estadísticas con métricas compactas y gráficos visuales de paleta, categorías y marcas. Detalle ampliable sin listas largas por defecto.
- No descargar logotipos externos para completar marcas: usar texto o monograma consistente cuando no exista un recurso local adecuado.
- Ajustes agrupa Apariencia, Preferencias, Sincronización y Datos. La cola pendiente muestra prendas/outfits y miniaturas existentes.
- Un error de sincronización se ve donde corresponde y nunca bloquea explorar, editar localmente o crear borradores.

## Estrategia de rendimiento

1. Medir arranque, primer catálogo útil, primera foto, filtros, cambio de sección y apertura de ficha por separado.
2. Primer dibujo antes de la lectura completa del catálogo; progreso local acotado y acciones habilitadas según disponibilidad real.
3. Un snapshot de lectura por versión del catálogo. No compartir entidades mutables del editor con vistas de solo lectura ni mantener una conexión SQLite compartida entre tareas concurrentes.
4. Virtualizar filas de tarjetas: solo filas visibles y una franja de precarga. Cada fila contiene un número acotado de tarjetas; el modelo de selección sigue usando el identificador de prenda.
5. Miniaturas persistentes de varios tamaños, generadas a partir de la foto elegida. Clave de invalidación por identidad, versión/huella de foto, variante y tamaño; escritura atómica y regeneración si falta o se corrompe.
6. Preparar y decodificar miniaturas fuera del hilo UI; compartir resultados inmutables y aplicar imágenes congeladas. La caché de memoria tiene presupuesto y libera entradas fuera de uso.
7. Solicitudes visibles primero; deduplicación por foto/tamaño, cancelación por generación y concurrencia limitada. Medir si dos trabajadores mejoran la latencia frente a uno sin disparar memoria.
8. Cancelar cálculos abandonados y conservar resultados válidos entre visitas. Invalidar al cambiar prendas, fotos, perfil, uso, disponibilidad, día o clima según afecte a cada vista.
9. No calcular ideas, estadísticas completas o revisar todas las fotos por cada filtro o cambio de pestaña.

## Qué se considera terminado

- Comprobar la aplicación publicada, con el catálogo y fotos actuales, en el mismo equipo antes/después; medir cinco arranques fríos, diez reaperturas y treinta cambios de sección. Registrar mediana y peor caso; no confundir limpieza de caché con un arranque frío real.
- Metas iniciales a verificar: ventana visible ≤ 1 s, catálogo local utilizable ≤ 2,5 s, navegación ya cargada ≤ 200 ms y feedback de un clic ≤ 100 ms. Son metas, no resultados actuales; cualquier incumplimiento exige diagnóstico antes de activar la versión.
- Con miniaturas ya generadas, objetivo de primera pantalla de fotos ≤ 1 s. La primera generación muestra progreso y mantiene navegación disponible.
- Fluidez sin congelaciones sostenidas, sin imágenes equivocadas al reciclar filas, sin crecimiento continuo de memoria tras veinte recorridos y sin degradar respecto a la medición inicial.
- Revisar 1024 × 768, 1280 × 800 y 1440 × 900 unidades lógicas; escalas Windows 100/125/150/200 %, teclado y reducción de movimiento. Distinguir resolución física de espacio lógico.
- Validar conservar prenda, talla, marca, foto principal, outfit, historial, disponibilidad, borradores y cola de sincronización.
- La aceptación visual requiere capturas con ropa real de Armario, ficha, Hoy y creador. Un conjunto de tests que pasa no acredita por sí solo la calidad visual.

## Fuentes de diseño técnico

- [Microsoft: optimizar controles WPF](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/optimizing-performance-controls): crear y reciclar solo los contenedores necesarios.
- [Microsoft: listas y galerías](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/listview-and-gridview): una cuadrícula facilita colecciones donde predominan las fotos. Es una referencia de interacción de Windows; no propone usar controles WinUI directamente en WPF.
