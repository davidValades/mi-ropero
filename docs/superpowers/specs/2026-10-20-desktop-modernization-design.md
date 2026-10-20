# Modernización de Mi Ropero para escritorio

**Estado:** propuesta técnica para revisión  
**Ámbito:** `src/Wardrobe.App` (WPF) y sus pruebas de humo.  
**No modifica:** modelo de prendas, base SQLite, protocolo de sincronización, API ni fotografías existentes.

## Propósito

Convertir la aplicación de escritorio en una experiencia moderna, rápida y coherente con la web, manteniendo su ventaja principal: funcionar localmente con fotografías y datos disponibles sin conexión.

El resultado debe permitir consultar, combinar y gestionar el armario sin bloqueos perceptibles, con navegación clara y fotografías como contenido principal. La edición, sincronización, papelera y revisión de imágenes se mantienen disponibles, pero agrupadas fuera del flujo diario.

## Decisiones aprobadas

- Se conserva WPF; no se migra a Electron, MAUI ni a un contenedor web.
- Se conserva SQLite local y el diario de sincronización actual.
- Se conservan las fotos de estudio y originales existentes; las miniaturas siguen usando las fotos de estudio aprobadas.
- La apariencia se alinea con la web: fondo crema cálido, verde oscuro, superficies limpias, iconos lineales y movimiento breve nativo.
- La primera entrega prioriza velocidad y navegación antes de ampliar funciones.

## Estado actual y problema

La aplicación ya cuenta con caché de miniaturas, presentación diferida de imágenes, carga en segundo plano para algunas operaciones, vistas de Hoy, Armario, Outfits, Estadísticas y un sidebar persistente. Sin embargo, la ventana principal todavía coordina demasiados flujos y varias vistas recalculan o reconstruyen estado al cambiar de pestaña.

Esto crea tres riesgos:

1. Un cambio visual puede tocar accidentalmente carga, filtros, sincronización y selección a la vez.
2. Una navegación rápida puede disparar trabajo que ya no es visible.
3. La densidad de controles, textos y botones hace que la aplicación parezca más antigua que la web aunque sus datos sean los mismos.

## Principios de diseño

- **La foto primero:** cada vista debe priorizar la prenda, el outfit o la decisión siguiente antes que los metadatos.
- **Una acción principal:** las acciones secundarias se colocan en menús, paneles contextuales o modo Gestionar.
- **Progresivo:** los filtros, detalles largos, lavandería y sincronización se abren cuando hacen falta.
- **Rápido por defecto:** ninguna imagen completa se decodifica para una galería o al cambiar de vista.
- **Determinista:** un cambio de navegación cancela o invalida cargas que ya no pertenecen a la vista activa.
- **Accesible:** teclado, foco visible, lector de pantalla y reducción de movimiento siguen funcionando.

## Arquitectura objetivo

### Shell y coordinación

`MainWindow` se limita a alojar el shell, conservar la sesión local y enrutar acciones. Cada superficie obtiene un controlador o view-model pequeño con una responsabilidad:

- `DesktopNavigationController`: sección activa, modo Usar/Gestionar, estado del sidebar y restauración de selección.
- `CatalogPresentationController`: filtros, filas visibles, virtualización y generación de carga fotográfica.
- `TodayPresentationController`: resumen diario, meteorología, ideas y acciones rápidas.
- `OutfitPresentationController`: borrador, propuestas, piezas fijadas y acción persistente.
- `StatisticsPresentationController`: indicadores y distribuciones calculadas desde el snapshot ya cargado.
- `SyncPresentationController`: estado compacto, cola y detalle de conflictos solo en Gestionar.

Los controladores no acceden a controles WPF directamente. Publican un snapshot inmutable o colecciones acotadas; la vista aplica ese resultado en el `Dispatcher` solo si sigue siendo la generación activa.

### Datos y trabajo en segundo plano

- La aplicación lee un snapshot de catálogo al inicio y no vuelve a llamar a `GetAll()` por cada control o cambio visual.
- Un guardado, cambio de disponibilidad o sincronización invalida únicamente los snapshots afectados.
- El trabajo de SQLite, cálculo de propuestas, gráficos y decodificación de imagen se realiza fuera del hilo UI.
- Cada vista mantiene una generación y un `CancellationTokenSource`. Al cambiar de sección, las tareas previas pierden validez y no pueden actualizar controles nuevos.
- Las imágenes de galería usan miniatura acotada y caché LRU; el visor usa la resolución alta solo al abrirlo.

### Fotos y estabilidad visual

- Toda tarjeta de prenda reserva un hueco 4:5 antes de recibir la imagen.
- La foto de estudio aprobada es la predeterminada; la original se abre solo mediante el selector explícito del visor o de Gestionar.
- Los placeholders y el contenido final comparten tamaño, radio y margen para impedir saltos de diseño.
- Una carga fallida muestra un estado claro y reutilizable, sin reemplazar la prenda por texto técnico.

## Navegación y sistema visual

### Sidebar

Dos estados persistentes:

- **Expandido:** icono, etiqueta, contador de cambios cuando corresponde.
- **Compacto:** rail de iconos con tooltip, nombre accesible y misma cobertura funcional.

Grupos:

1. Principal: Hoy, Armario, Outfits y Favoritas.
2. Contexto: búsqueda y familias, únicamente cuando Armario está activo.
3. Gestionar: Añadir prenda, fotos, sincronización, papelera y copias; visible solo en modo Gestionar.

La cabecera contiene el título de la vista, una línea contextual corta, la acción primaria única y el selector discreto Usar/Gestionar. El estado de sincronización aparece como indicador compacto y no como bloque fijo.

### Movimiento nativo

Las transiciones se implementan con `Storyboard` y `DoubleAnimation`, nunca con una dependencia CSS:

- 120–180 ms para revelar paneles, cambiar sección y confirmar interacción.
- Sin rebotes ni animaciones en bucle.
- Estado final instantáneo cuando `SystemParameters.ClientAreaAnimation` esté desactivado.
- Movimiento de iconos solo en acciones confirmadas, no como coste permanente de renderizado.

## Experiencia por pantalla

### Hoy

- Tarjeta de clima diario compacta: zona, mínimo/máximo y una recomendación breve.
- Ideas visuales variadas, sin repetir la misma combinación completa.
- Acciones rápidas: Armario, Crear outfit y Estadísticas.
- Cesta de lavado como acordeón secundario, con tiempo restante y acción Disponible ahora.
- Insights de uso, huecos de color y compra como tarjetas breves; no como texto explicativo largo.

### Armario

- Barra fija con búsqueda, familia, disponibilidad y un único botón de filtros.
- Galería virtualizada con tarjetas de foto, marca/modelo, color y estado.
- Filtros avanzados en panel temporal; no permanentes en el sidebar.
- Estados vacíos con una acción concreta para limpiar filtros o añadir una prenda.

### Ficha de prenda

Tres pestañas:

1. **Información:** talla, materiales, compra, estación, ocasión, estado, usos, coste por uso y paleta visual.
2. **Combinar:** propuestas Fácil, Tonal y Contraste, con fotos, motivo breve y acción para crear/usar un outfit.
3. **Actividad:** historial, disponibilidad/lavado y outfits guardados que contienen la prenda.

La edición, selección Original/Estudio, papelera y revisión aparecen solo en Gestionar. La acción de pedir otra combinación permanece visible sin tapar el contenido.

### Outfits

- Editor basado en piezas, con estrategia de color clara y barra inferior fija para guardar o registrar uso inmediato.
- Las propuestas solo cambian piezas marcadas y nunca sustituyen las fijadas.
- Los outfits guardados son composiciones de fotos, no filas de texto.
- Registrar uso aplica las reglas actuales de lavado selectivo, sin cambiar su semántica.

### Estadísticas

- Cuatro métricas iniciales: prendas, valor registrado, usos del mes y coste por uso.
- Tarjetas visuales de paleta, categorías y marcas; el detalle se expande bajo demanda.
- Acciones "Ponérmela hoy" desde prendas poco usadas cuando sean compatibles y disponibles.

## Plan de ejecución

### Fase 0 — Línea base y presupuesto

Medir la versión publicada con el armario real:

- tiempo hasta shell interactivo;
- tiempo de cambio Hoy/Armario/Outfits;
- número de decodificaciones de miniatura durante arranque y cambio de vista;
- memoria de proceso tras el arranque y tras navegar por todas las secciones;
- bloqueos del hilo UI superiores a 100 ms.

Los objetivos exactos se fijan contra esta línea base. Como límite preventivo, el rediseño no puede superar el consumo de memoria estabilizado actual y no puede introducir decodificación completa de fotos durante navegación.

### Fase 1 — Base de fluidez

Extraer snapshots de catálogo, cancelar trabajo visual obsoleto, evitar reconstrucciones de galería y habilitar virtualización con reciclado. Añadir instrumentación y pruebas de regresión para carga diferida.

### Fase 2 — Shell y navegación

Introducir el sidebar expandido/compacto, los grupos Usar/Gestionar, cabecera unificada, estilos globales, iconos vectoriales y política de movimiento.

### Fase 3 — Armario y ficha de prenda

Rediseñar galería, filtros contextuales, placeholders, visor y pestañas Información/Combinar/Actividad sin modificar los datos ni las reglas actuales.

### Fase 4 — Hoy, outfits y estadísticas

Aplicar la misma jerarquía visual a dashboard diario, creador, outfits guardados, cesta de lavado y métricas.

### Fase 5 — Verificación y publicación

Ejecutar pruebas de humo, pruebas de sincronización afectadas, compilación Release y medición del proceso publicado. Crear una carpeta de release versionada, actualizar el acceso existente tras validación y conservar la versión anterior para volver atrás.

## Verificación

- Pruebas de humo para sidebar, foco, navegación, filtros, detalle, edición, outfits, lavado y estadísticas.
- Pruebas de que cambiar rápidamente de sección no muestra una foto de una vista anterior.
- Pruebas de que la galería no solicita resolución completa y de que los placeholders no cambian geometría al cargar.
- Medición de la aplicación empaquetada, no solo del ejecutable de pruebas.
- Comprobación manual con teclado, alto contraste, escala de Windows y animaciones reducidas.
- Prueba de sincronización que confirme que solo se envían fotos de estudio aprobadas.

## Riesgos y mitigación

| Riesgo | Mitigación |
|---|---|
| Regresión de sincronización al reorganizar vistas | No se modifica el protocolo ni el diario; se prueban rutas de cola y fotos aprobadas. |
| Mayor consumo por efectos visuales | Animaciones breves, opcionales y sin sombras o blur costosos en listas. |
| Navegación rápida con fotos desfasadas | Generación de vista, cancelación y comprobación antes de actualizar bindings. |
| Rediseño visual sin mejora percibida | Fase 0 establece métricas y la Fase 1 se entrega antes de los cambios estéticos grandes. |
| Actualización rota en el equipo | Release versionada, copia anterior conservada y acceso existente actualizado solo al final. |

## Fuera de alcance

- Nuevas funciones de IA, OCR o clasificación.
- Cambiar el algoritmo de recomendaciones web.
- Cambiar credenciales, passkeys o infraestructura cloud.
- Migrar los datos o eliminar originales.
