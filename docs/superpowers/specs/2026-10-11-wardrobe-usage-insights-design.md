# Uso, rotación e información útil del armario

## Objetivo

Hacer que Mi Ropero ayude a decidir qué ponerse y a entender el armario sin añadir pantallas densas. El historial debe representar lo que realmente se llevó, las recomendaciones deben rotar y las estadísticas, compras y tareas de datos deben derivar de la misma información.

## Alcance

- Registrar el uso de una prenda o de un outfit mediante un único flujo.
- Crear lavado temporal de cuatro días para cada prenda efectivamente usada.
- Conservar una instantánea inmutable del look usado por fecha.
- Añadir un calendario mensual de looks en Outfits.
- Diversificar Ideas para hoy según uso reciente y combinaciones ya propuestas.
- Mostrar estadísticas visuales y una cola de fichas que conviene completar.
- Explicar el impacto de una idea de compra sin recomendar duplicados.

No se añaden compras reales, avisos automáticos, red social, IA ni geolocalización adicional.

## Modelo de datos y sincronización

Se añadirá `WearLookSnapshot`: identificador, fecha local, lista ordenada de prendas usadas, identificador opcional del outfit de origen, nombre opcional y versión. Es una fotografía de la selección realizada al confirmar el uso; no referencia de forma viva al outfit editable.

El registro de uso de outfit ya genera usos por prenda y bloqueos de lavado. Ese flujo pasará a escribir además una única instantánea de look. El uso desde la ficha de una prenda usará el mismo motor con una lista de una pieza, por lo que también inicia el lavado temporal. Deshacer un uso eliminará únicamente la instantánea asociada a esa operación si no existe un uso posterior que deba conservarse.

La operación de sincronización será idempotente y conservará compatibilidad con los registros de uso existentes. Los datos antiguos seguirán apareciendo como usos individuales; solo los usos nuevos tendrán una instantánea de look. Los conflictos nunca reconstruirán un look a partir de un outfit editado.

## Experiencia web

### Inicio

Ideas para hoy conservará tres propuestas, pero priorizará prendas menos usadas recientemente y descartará propuestas con la misma firma de prendas. Cada tarjeta indicará discretamente cuándo se usó por última vez su pieza más repetida. La cesta de lavado permanece plegada y secundaria.

La cola de calidad aparece como un widget compacto: número de fichas por completar y la siguiente ficha recomendada. Prioriza, por este orden, color/estilo desconocidos, temporada/ocasión, precio y composición. Abrirla lleva a la ficha correspondiente.

Las ideas de compra siguen siendo solo lectura. Cada una mostrará cobertura de combinaciones, motivo (`esencial`, `versátil` o `prescindible`) y nunca duplicará el mismo tipo y color.

### Outfits

Outfits incorpora dos pestañas: `Guardados` y `Calendario`. Calendario muestra el mes actual, indicadores por día con uso y un detalle del look al tocarlo. Si no existe instantánea histórica, muestra los usos de prendas disponibles sin inventar un outfit.

### Estadísticas

Se añade una vista visual accesible desde Inicio y Armario. Muestra total de prendas, distribución por tipo, colores, marcas, prendas sin uso, las más usadas y coste por uso. No usa gráficos que oculten la lectura: barras, chips y listados breves con texto alternativo.

## Escritorio

El escritorio recibe el mismo flujo de uso/lavado, calendario y datos sincronizados. Las estadísticas pueden comenzar como resumen equivalente al web. Las vistas de fotos mantendrán la carga diferida y miniaturas reducidas.

## Errores y estados sin conexión

Confirmar un uso se guarda localmente primero. Si no hay conexión, el calendario y el lavado se actualizan de inmediato y muestran estado pendiente. Si la sincronización rechaza el cambio, se conserva una revisión visible; no se borra silenciosamente ni el uso ni la instantánea. El botón de deshacer conserva usos o lavados posteriores.

## Pruebas

- Uso individual crea historial, bloqueo de cuatro días e instantánea de una prenda.
- Uso de outfit crea una sola instantánea ordenada y no se duplica al reintentar.
- Editar/eliminar el outfit de origen no altera el calendario histórico.
- Deshacer respeta lavados y usos posteriores.
- Rotación evita firmas repetidas y favorece prendas menos recientes de manera determinista.
- Estadísticas y cola de calidad ignoran prendas retiradas y reflejan cambios pendientes locales.
- Sincronización conserva instantáneas y se recupera de rechazo o reintento idempotente.
