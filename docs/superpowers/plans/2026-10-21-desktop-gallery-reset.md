# Nuevo Armario visual y carga de escritorio — plan de implementación

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** sustituir la presentación rechazada por una app de escritorio rápida, visual y sencilla, con varias prendas visibles simultáneamente.

**Architecture:** mantener WPF y SQLite; reemplazar la navegación de familias y la galería de una columna por una galería adaptable con filas virtualizadas. Mostrar primero la ventana y compartir snapshots de lectura con invalidación explícita, miniaturas persistentes y cargas cancelables.

**Tech Stack:** .NET 10, WPF, SQLite y componentes de imagen existentes. Ninguna dependencia gráfica nueva es un requisito previo.

**Spec:** `docs/superpowers/specs/2026-10-21-desktop-gallery-reset-design.md`.

**Estado:** plan y maqueta aprobados por el usuario el 21 de octubre; implementación nativa en curso. Sustituye el diseño de galería rechazado del plan del 20 de octubre. El paquete anterior no se activa automáticamente.

## Global Constraints

- Conservar prendas, fotos originales/de estudio, foto principal, outfits, historial y diario de sincronización.
- Mantener funcionamiento local sin red. Mostrar errores de sincronización sin impedir acciones locales.
- Mantener autocompletado de marcas, capas del outfit, uso sin guardar y política vigente de lavado.
- No modificar las reglas de recomendación ni regenerar fotografías durante el rediseño.
- Reducir trabajo y elementos visibles simultáneamente, no resolver el rendimiento mostrando una sola prenda.
- Preservar escala Windows, teclado, foco y reducción de movimiento.
- No activar una versión por haber compilado: exigir revisión visual y medidas del ejecutable empaquetado.

## Review Focus

- Reciclaje de filas: una tarjeta nunca muestra la foto ni acciones de otra prenda (tarea 4).
- Redimensionado/escala: mantener selección y prenda ancla visible al cambiar el número de columnas (tareas 3–4).
- Inicialización incompleta: navegación responde y ninguna escritura se ejecuta contra un catálogo aún no listo (tarea 2).
- Cambio de perfil, sincronización o lavado: invalidar snapshots y propuestas obsoletas sin perder borradores (tareas 2 y 6).
- Salida de un test colgado: el timeout debe abarcar la lectura de stdout/stderr y limpiar todo el árbol de procesos (tareas 1 y 7).

## Orden y entregas

| Entrega | Resultado revisable | Condición para avanzar |
|---|---|---|
| 1 | Maqueta de Armario y ficha con ropa real, más medidas iniciales. | Varias prendas legibles, controles claros y propuesta visual revisable. |
| 2 | Arranque rápido y galería funcional con miniaturas. | Medidas antes/después y scroll/selección correctos. |
| 3 | Hoy, creador y outfits con el mismo sistema visual. | Flujos cotidianos simples y funciones existentes conservadas. |
| 4 | Estadísticas, Ajustes e instalación reversible. | Capturas finales, gate terminado y prueba del acceso directo real. |

### Tarea 1: Medir el estado actual y concretar la maqueta

**Archivos:** `DesktopPerformanceProbe.cs`, `tests/Wardrobe.App.Smoke/DesktopReleaseGateChecks.cs`; crear `docs/superpowers/reports/2026-10-21-desktop-gallery-baseline.md` y un boceto de diseño separado del producto.

**Interfaces:** conservar `MainWindow.PerformanceSnapshot`; extender mediciones para distinguir shell visible, catálogo listo, primera miniatura y ruta lista. El informe contiene agregados y capturas, no datos privados del catálogo.

- [x] Corregir el gate: lectura concurrente asíncrona de stdout/stderr, timeout desde el arranque del hijo y limpieza del árbol en timeout/cancelación. No considerar PASS un proceso simplemente desaparecido.
- [x] Cubrir salida abundante por ambos canales, ejecución correcta, código distinto de cero y subproceso que no termina.
- [ ] Medir el ejecutable que realmente abre el usuario y la versión candidata usando el mismo catálogo y condiciones; registrar resolución/escala y estado de caché. Diagnóstico inicial de tres muestras por versión disponible; DPI y métricas visuales exactas pendientes para la comparación final.
- [x] Preparar una maqueta de Armario, filtros y ficha con imágenes reales; representar anchos 1024/1280/1440 y estados sin resultados/cargando.
- [x] Revisar la propuesta visual con el usuario antes de extender el estilo al resto de pantallas. Aprobada con «si»; ejecución nativa.

### Tarea 2: Separar primer dibujo, datos y cálculos

**Archivos:** `MainWindow.xaml.cs`, `MainWindow.Today.cs`, `Today/DesktopTodayCatalog.cs`, `Today/DesktopTodayController.cs`, `DesktopNavigationState.cs`; crear `DesktopCatalogSession.cs` y `DesktopStartupCoordinator.cs`.

**Interfaces propuestas:** `DesktopStartupCoordinator.InitializeAsync(CancellationToken)` publica estados Starting/Ready/Failed. `DesktopCatalogSession.ReadAsync(CancellationToken)` devuelve un snapshot inmutable con versión; `Invalidate()` marca datos de lectura obsoletos. No cambiar `WardrobeStore` en esta tarea salvo que su contrato de concurrencia lo requiera y quede probado.

- [x] Mostrar shell antes de ejecutar inicialización, semillas y lectura completa; habilitar escritura cuando la sesión esté lista. Estado de preparación y reintento; skeleton visual avanzado pendiente.
- [ ] Ejecutar lectura y cálculos fuera del hilo UI con conexiones y acceso al store acordes con su contrato; no compartir una conexión SQLite entre trabajadores por asumir que es thread-safe.
- [ ] Reutilizar datos de lectura entre Armario/Hoy/estadísticas, conservando la separación de objetos de editor y compositor.
- [ ] Mantener validaciones de perfil y versión antes de abrir o usar una propuesta; un snapshot rápido no debe aceptar datos antiguos.
- [ ] Probar navegación durante arranque, error recuperable de disco, cierre con tarea pendiente y cambio de catálogo/perfil durante cálculo. Medir primer dibujo y catálogo útil.

### Tarea 3: Sustituir sidebar y galería de una columna

**Archivos:** `MainWindow.xaml`, `MainWindow.Navigation.cs`, `MainWindow.Sidebar.cs`, `SidebarLayout.cs`, `App.xaml`; crear `WardrobeGalleryView.xaml(.cs)` y `GalleryLayout.cs`.

**Interfaces propuestas:** `GalleryLayout.Calculate(double viewportWidth, GalleryDensity density)` determina columnas y tamaño de tarjeta. La vista conserva selección por ID y ancla de scroll por ID, no por índice de fila.

- [x] Armario abre directamente Todas; familias arriba, subtipos cuando corresponda y búsqueda accesible. Eliminar la pantalla intermedia obligatoria de familias y filtros duplicados.
- [ ] Sidebar con Hoy/Armario/Mis outfits/Estadísticas, Ajustes abajo; sustituir Usar/Gestionar por acciones de ficha y edición explícitas.
- [x] Galería virtualizada por filas de tarjetas acotadas: 4–6 columnas habituales, adaptación por ancho y densidad. Comprobada con 1000 elementos sintéticos y capturas nativas 1024/1280/1440.
- [ ] Mantener atajos, favoritos, navegación por flechas entre filas, foco visible y acciones con nombre accesible.
- [ ] Comprobar selección/filtro al redimensionar, catálogo pequeño/grande, ventana estrecha y escala 200 %. Revisar capturas con prendas reales antes de avanzar.

### Tarea 4: Hacer que las fotos aparezcan rápido

**Archivos:** `PhotoBitmapLoader.cs`, `PhotoPresentationScheduler.cs`, `CatalogPresentationController.cs`, `PhotoPathConverter.cs`; crear `GalleryThumbnailStore.cs`. Pruebas dirigidas en `PhotoStartupChecks.cs`.

**Interfaces propuestas:** `GalleryThumbnailStore.GetOrCreateAsync(ThumbnailRequest request, CancellationToken)` devuelve una miniatura válida para foto/variante/tamaño. Las solicitudes no retienen entidades editables; el resultado se aplica solo si la tarjeta conserva ID y generación.

- [ ] Generar miniaturas persistentes, por ejemplo anchos 192/384/768 píxeles; elegir el tamaño según tarjeta y DPI, con caché acotada en memoria y disco.
- [ ] Invalidar por cambio de foto elegida, fuente o tamaño; escritura atómica; recuperar miniatura ausente/corrupta a partir de la fuente existente.
- [ ] Decodificar en segundo plano y entregar bitmaps congelados: evitar que un converter bloquee el hilo UI al abrir un archivo o convertir WebP.
- [ ] Priorizar filas visibles y una franja de precarga; deduplicar solicitudes y medir concurrencia uno frente a dos.
- [ ] Probar cambio de filtros rápido, reutilización de tarjeta, foto editada, cache corrupta y apertura a alta resolución. Ninguna fila invisible procesa originales completos.

### Tarea 5: Ficha y edición con contexto

**Archivos:** `MainWindow.DetailTabs.cs`, `MainWindow.xaml.cs`, archivos existentes de editor y foto principal; crear `GarmentDetailView.xaml(.cs)` y `GarmentEditorView.xaml(.cs)` según los límites actuales de código.

**Interfaces:** abrir/cerrar con ID de prenda y estado de galería; reutilizar servicios actuales de guardado, marcas y selección original/estudio. La ficha no es un segundo editor implícito.

- [ ] Panel derecho en ancho suficiente y modal interno en ancho reducido; Información/Conjunto/Actividad, foto protagonista y cerrar accesible.
- [ ] Editar abre formulario por secciones; pendiente/obligatorio visible sin saturar; Guardar/Cancelar siempre localizables.
- [ ] Cerrar vuelve al mismo scroll y filtros; resolver cambios sin guardar; conservar navegación por teclado y retorno del foco.
- [ ] Verificar original/estudio, foto ampliada, talla/marca/color, favoritos, uso y borrador ante un error de sincronización.

### Tarea 6: Unificar Hoy, outfits, estadísticas y Ajustes

**Archivos:** `TodayView.xaml(.cs)`, `WardrobeDashboard.xaml(.cs)` y sus parciales de creación, `StatisticsView.xaml(.cs)`, `PreferencesView.xaml(.cs)`, `MainWindow.Sync.cs`, `UiMotion.cs`.

**Interfaces:** conservar acciones y servicios existentes. Separar la carga visual de clima, ideas, lavandería y datos; reutilizar estilos de tarjeta, iconos, cabecera y estados vacíos.

- [ ] Hoy compacto: clima del día, accesos sin duplicados, propuestas fotográficas y acciones Ponérmelo/Cambiar; lavandería y tareas secundarias plegadas.
- [x] Mis outfits en cuadrícula; creador con composición y selector lado a lado y adaptación estrecha. Mantener capas, estrategias y cambio de prendas marcadas. Gate local ampliado y regresiones de borrador/teclado/fotos verificados; informe `2026-10-21-desktop-composer.md`. No equivale a aceptación DPI ni activación final.
- [ ] Estadísticas con gráficos simples y ampliación; Ajustes agrupa sincronización y datos, con miniaturas en pendientes y acciones locales operativas.
- [ ] Validar crear/editar/borrar outfits, ponérmelo sin guardar, lavado selectivo, conservación de borrador, clima no disponible y retorno entre secciones sin recálculos completos innecesarios.

### Tarea 7: Medir, revisar y activar la versión correcta

**Archivos:** `tests/Wardrobe.App.Smoke/*`, `docs/desktop-release-checklist.md` y el informe de rendimiento/capturas de la tarea 1.

**Interfaces:** gate con código de salida y resultado final completos; informe vincula commit, carpeta de publicación y acceso directo medido.

- [ ] Repetir medidas del ejecutable empaquetado: cinco arranques fríos, diez reaperturas y treinta cambios de sección. Comparar mediana y peor caso con la base.
- [ ] Validar metas de la especificación y memoria estable tras veinte recorridos; documentar cualquier presupuesto incumplido antes de activar.
- [ ] Ejecutar pruebas afectadas de UI, almacenamiento/cola, fotos, dominio y contratos. Usar fixtures sintéticos cuando no se necesite el catálogo real; no dar por verificado el rendimiento por el número de tests.
- [ ] Revisar capturas de las cuatro pantallas principales a escalas habituales, texto grande y reducción de movimiento.
- [ ] Publicar carpeta versionada, conservar la versión anterior y verificar ruta de datos; actualizar y abrir el acceso directo que usa el usuario solo tras completar estas comprobaciones.

## Exclusiones

No se añaden nuevas funciones de inventario, IA, OCR, reglas de combinación o infraestructura. No se borran datos ni se regeneran fotos para conseguir este rediseño. Fusionar GitHub y desplegar web no forma parte de este plan de escritorio.

## Autorrevisión

- La galería sustituye realmente la única columna y la selección obligatoria previa por familias.
- El rendimiento se trabaja antes de extender el nuevo estilo, con criterios del proceso publicado.
- Selección, fotos recicladas, escala, arranque incompleto y timeout tienen una tarea propietaria.
- Las nuevas cachés tienen invalidación definida y no comparten objetos de edición.
- La primera entrega revisable es la maqueta de Armario/ficha y la medición inicial, no otro paquete presentado como terminado.
