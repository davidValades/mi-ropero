# Ficha visual de prenda: Información y Conjunto

Fecha: 2026-10-05. Estado: especificación y plan aprobados por David. La primera entrega está escrita en la copia aislada con comprobaciones estáticas autorizadas; las pruebas funcionales, el empaquetado completo y la aceptación siguen pendientes. Evidencia y límites en `../plans/2026-10-05-garment-details-review.md`. No publicada.

## 1. Propósito y límites

David quiere una web más sencilla y visual, inspirada en las funciones concretas que utiliza en Acloset. No quiere replicar todas sus funciones. El primer bloque es una ficha de prenda con dos pestañas, datos completos, selección visual de colores y coste por uso. Debe conservar el armario real, sus fotos de estudio y la sincronización con escritorio.

El alcance global aprobado se divide en tres entregas:

1. Esta ficha: Información | Conjunto, edición de datos, colores y registro de uso.
2. Inicio «Hoy» y navegación: tiempo de una ciudad elegida, outfits adecuados y accesos funcionales para añadir prenda, crear outfit y consultar estadísticas. La navegación propuesta es Inicio, Armario, Outfits y Estadísticas, con Ajustes en un acceso secundario. El alta móvil será manual, sin reconocer ni recortar automáticamente imágenes. El último tiempo descargado se identificará como tal sin conexión.
3. Estadísticas visuales de colores, categorías, marcas y usos, y preferencias explícitas «Me gusta / No me lo pondría» para personalizar propuestas.

Esta especificación desarrolla solo la primera entrega. Las otras conservan su alcance aprobado, pero tendrán su propio diseño y plan antes de implementarse. No incluye calendario, viajes, lista de deseos, funciones sociales, OCR, recorte automático, probador virtual, estilista conversacional ni servicios de IA.

Las dos fotografías aportadas son referencias de interacción: selector Información | Conjunto y muestras de color con nombre. No se copiará la identidad visual de Acloset ni se añadirá su botón «Embellecer».

## 2. Punto de partida comprobado

- `GarmentDetailsModal.razor` muestra la foto frontal, un botón para crear outfit y datos dentro de un desplegable. Alterna hacia `GarmentOutfitPanel` con botones y booleanos, no con pestañas explícitas.
- `GarmentSnapshot` ya transmite categoría, subcategoría, marca, modelo, talla, tejido, corte, colores, estación, usos/ocasiones, precio, año, estado, disponibilidad, mangas, notas y perfil de estilo, además de fotos y versión.
- La web tiene copia local en IndexedDB y cola de operaciones. Actualmente `PwaWardrobeState` ofrece acciones de outfits, pero no una sesión de edición de datos de prenda ni la acción de registrar uso desde su ficha.
- El historial de usos ya se descarga como `WearSnapshot`. El escritorio registra como máximo una entrada por prenda y fecha y calcula precio dividido por número de entradas.
- La sincronización admite entidades Garment y Wear. La reaplicación local de operaciones pendientes tras una descarga actualmente está especializada en outfits: se debe cubrir explícitamente para las nuevas escrituras de esta ficha.
- El motor cromático utiliza `ColorFamily`. Las descripciones `Colors` y `SecondaryColors` permiten conservar tonos precisos sin introducir nuevos valores numéricos incompatibles con clientes existentes.

La copia de trabajo contiene mejoras anteriores de capas, portadas y eliminación de outfits, además de cambios nativos aún sin confirmar. Son contexto y dependencias que deben verificarse, no prueba de que estén publicadas. Este bloque no modifica esos cambios ni los incorpora silenciosamente a una publicación.

## 3. Interacción y presentación

Se conserva un único modal dentro de la web, sin abrir ventanas. En móvil ocupa el espacio útil de la pantalla y permite desplazamiento vertical; en escritorio queda centrado. La cabecera muestra título, cierre y selector Información | Conjunto. El selector permanece accesible al desplazarse, sin tapar el contenido ni la barra de acciones del conjunto.

Al abrir una nueva prenda se selecciona Información. Cambiar de pestaña no cierra la ficha, reinicia el compositor ni pierde piezas, bloqueos, modo cromático, nombre o cambios pendientes del outfit. La sesión del conjunto se crea al abrir por primera vez esa pestaña. Al cerrar el modal o cambiar de prenda se aplica la protección existente de cambios sin guardar.

La foto frontal de estudio sigue siendo protagonista en Información. Las fotos posteriores, de detalle y de etiqueta quedan como miniaturas secundarias con nombres claros. No se sustituye una frontal de estudio por una original. Si no está descargada, se usa el placeholder y estado de disponibilidad existentes, sin prometer una descarga sin conexión. Cambiar de pestaña no vuelve a descargar la misma foto.

Las pestañas tienen semántica `tablist`, `tab`, `tabpanel`, selección identificable sin depender del color y funcionamiento con teclado. Se mantienen cierre con Escape, foco dentro del modal y retorno de foco a la tarjeta de origen. Controles táctiles de al menos 44 px y presentación comprobada a 360, 390 y 768 px, sin desplazamiento horizontal.

## 4. Información de la prenda

La lectura no presenta un formulario permanente. Muestra grupos compactos:

- Identidad: marca, modelo, categoría, subcategoría y talla.
- Características: tejido, corte, mangas, perfil de estilo y colores.
- Cuándo usarla: estación y ocasión, distinguidas del número de veces utilizadas.
- Compra y conservación: precio, año, estado y disponibilidad.
- Uso: número de días registrados, último uso, coste por uso y acción «La he usado hoy».
- Notas y fotos adicionales en secciones expandibles.

Se muestran solo filas con datos y un acceso claro a «Completar datos» si faltan. Editar abre un formulario dentro de la misma ficha. No se cambia el identificador de la prenda ni sus fotos. Se permiten editar los campos de identidad y características existentes, estación, ocasión, precio, año, estado, disponibilidad y notas. Las fotos no se editan en esta entrega.

El estampado o detalles que no tienen campo estructurado propio se conservan en Notas, con una indicación de ayuda; no se inventa un nuevo atributo ni se extrae texto automáticamente.

Precio admite coma o punto decimal y euros, sin valores negativos; vacío significa desconocido y cero es un precio válido. El año sigue la validación del dominio, de 1900 al próximo año. Categoría es obligatoria. Los enumerados se validan y se traducen a etiquetas españolas. Los datos heredados no se truncan ni se descartan al editar otro campo.

Estación permite Primavera, Verano, Otoño e Invierno, seleccionables de forma múltiple, y «Todo el año» como alternativa excluyente. Ocasión permite Casual, Trabajo, Arreglado, Deporte y Playa/piscina, también múltiples. Se conservan en los campos de texto existentes, separados por comas. Valores anteriores no reconocidos permanecen visibles y editables como texto adicional: no se eliminan al abrir ni al guardar una modificación distinta.

El guardado se confirma solo después de persistir copia local y operación pendiente de forma atómica. Guardar actualiza lectura, tarjeta y datos usados para combinar. Cancelar no cambia nada. Salir con un formulario modificado ofrece seguir editando o descartar. El borrador de metadatos no se persiste automáticamente como cambio aplicado.

Si existe un outfit sin guardar, entrar en edición de metadatos requiere resolverlo mediante su protección de salida. Actualizar colores, categoría o disponibilidad no puede recalcular ni sustituir silenciosamente un outfit pendiente. Tras guardar metadatos, una futura sesión de conjunto utiliza el catálogo actualizado.

## 5. Colores visuales, precisos y compatibles

En lectura se muestran las muestras seleccionadas con sus nombres, diferenciando Principal y Secundarios. En edición se despliega una paleta de botones con muestra, etiqueta y estado seleccionado. Se elige como máximo un principal y varios secundarios; un tono no puede ocupar ambos papeles ni aparecer repetido. «Sin registrar» permite no atribuir un tono que se desconoce. Siempre hay nombre legible: las muestras son orientativas y no mediciones del tejido.

La paleta usa un catálogo compartido de identificador estable, nombre español, muestra sRGB y familia para el motor. Las familias actuales se mantienen. Correspondencia prevista:

| Familia existente | Tonos ofrecidos |
| --- | --- |
| White | Blanco |
| Cream | Marfil, Crema |
| Beige | Beige, Arena, Camel, Topo |
| Gray | Gris claro, Gris oscuro, Plata |
| Black | Negro |
| Yellow | Amarillo claro, Amarillo, Oro |
| Mustard | Mostaza |
| Orange | Naranja, Coral |
| Terracotta | Terracota |
| Red | Rojo |
| Burgundy | Burdeos |
| Pink | Rosa, Fucsia, Magenta |
| Green | Verde claro, Verde, Oliva, Oliva oscuro, Verde azulado, Caqui |
| LightBlue | Azul cielo, Cian |
| Blue | Azul |
| Navy | Azul marino |
| Purple | Lavanda, Violeta |
| Brown | Marrón, Marrón oscuro |

Oro y Plata representan tonos de prendas, no una nueva valoración de acabados metálicos. La precisión visual no implica introducir otro algoritmo de armonía en esta entrega: la búsqueda sigue trabajando con la familia asociada y sus reglas actuales.

No se añaden propiedades al contrato ni columnas a las bases de datos para estos tonos. Cuando el usuario cambia explícitamente los colores, `PrimaryColor` almacena la familia, `Colors` los nombres seleccionados ordenados principal primero y `SecondaryColors` los secundarios. Un registro con solo secundarios usa explícitamente `PrimaryColor = Unknown`, no `null`, para evitar que el detector heredado promueva un secundario automáticamente. Una ficha antigua se presenta con la familia y texto disponibles. Si el texto no permite distinguir un tono sin ambigüedad, se muestra el texto original, no una precisión inventada.

Abrir, cancelar o guardar otro campo conserva exactamente los campos cromáticos heredados. Las fotos nunca se usan para deducir o corregir el color. Web, API y escritorio deben soportar la ida y vuelta de estas descripciones sin perderlas.

## 6. Usos y coste por uso

Se cuentan registros no eliminados del identificador de la prenda, deduplicados por fecha. El último uso es la fecha máxima, no la posición en la lista recibida. Precio conocido y al menos un uso permiten calcular `precio / usos`, con formato español y dos decimales para presentación; no se guarda un coste derivado que pueda quedar obsoleto.

Con cero usos o precio desconocido se muestra «Sin calcular», con ayuda breve según el dato faltante. Un precio de cero con usos muestra 0,00 €. No se infieren usos desde outfits guardados, recomendaciones ni antigüedad de la compra.

«La he usado hoy» toma la fecha local del dispositivo en el momento de pulsarlo y solo está habilitado para una prenda disponible y no eliminada, igual que en escritorio. Se guarda una sola entrada por prenda y día mediante la identidad Wear existente. Pulsar dos veces, recargar o sincronizar desde dos dispositivos no debe duplicar el uso. Mientras se guarda se bloquea la acción; después muestra «Registrada hoy».

La identidad sincronizada del uso es `ItemId|yyyy-MM-dd`, como en escritorio. Se ofrece «Deshacer» en la ficha para retirar el registro de hoy mediante su operación de eliminación, conservando el resto del historial. No se introduce un calendario ni registro de fechas futuras. Si el historial ya contiene hoy, se reconoce y se puede retirar explícitamente. Los datos de uso no se editan como un contador manual.

## 7. Arquitectura, persistencia y errores

- El modal coordina pestañas, foco y protección de salida. Componentes separados presentan información, formulario y paleta; el panel de conjunto se reutiliza.
- Una sesión de edición captura la instantánea original y los campos realmente cambiados, además de un borrador. Guardar comprueba que la prenda actual sigue existiendo y coincide con la versión/contenido abiertos, incluyendo cambios locales aún sin versión nueva. Si ha cambiado, se pide revisar; no se guarda automáticamente encima.
- Un servicio de aplicación de la web persiste edición y uso con las operaciones Garment/Wear existentes, identificador de dispositivo autorizado y guardado local compare-and-swap. Se conserva la lista de fotos y todos los campos no editados.
- La presentación de estadísticas de una prenda y el catálogo de colores son funciones puras, comprobables sin navegador y reutilizables después por Estadísticas.
- La descarga de cambios remotos debe preservar la representación local de Garment/Wear pendientes, como ya hace para outfits. Reiniciar offline muestra los últimos cambios realmente guardados.
- Se mantiene la política de resolución de conflictos existente del servidor. Un rechazo no se presenta como sincronización terminada. La operación definitivamente rechazada se retiene en una lista local persistente de cambios que requieren revisión, fuera de la cola de envío: no se descarta su payload ni se reenvía indefinidamente. Este estado se añade de forma retrocompatible a la copia local y no altera los contratos remotos. La ficha indica que hay un cambio sin resolver y permite comparar lo guardado localmente con la versión remota. Descartar restaura la versión remota; reenviar requiere revisión explícita y crea una operación nueva sobre esa versión. Ninguna acción borra otras operaciones ni actualiza piezas silenciosamente.
- Validación servidor: payload de prenda y uso, identificadores coherentes, familia/estado válidos y pertenencia de la prenda al armario. La comprobación de fecha no futura usa la zona del armario, Europe/Madrid para David, y no la fecha UTC del servidor; la zona se configura sin ampliar el payload Wear. Así se evita rechazar un uso de hoy cerca de medianoche. No se relajan autenticación ni permisos, ni se suben fotos para un cambio solo de metadatos.
- Un error de IndexedDB no cierra el formulario ni afirma que se guardó. Un error de red mantiene el cambio local, marcado «Pendiente de sincronizar». Se conserva la distinción entre guardado local y sincronización completada.

No se sustituyen IndexedDB, SQLite, la API ni el esquema de autenticación. No se cambian credenciales, buckets, fotos originales o inventario real durante el desarrollo.

## 8. Conjunto: invariantes que deben conservarse

La pestaña reutiliza el editor, no otro recomendador. Fácil, Tonal y Contraste siguen disponibles en la barra de acciones existente. «Cambiar» varía únicamente las posiciones marcadas, conservando ancla, piezas no marcadas, posiciones opcionales vacías y modo seleccionado. Se mantienen selección manual, alternativas frescas, capas y Deshacer.

Un bañador no recibe automáticamente pantalón, jersey ni abrigo. Se mantienen las reglas de estilo/ocasión para evitar calzado deportivo incompatible con un conjunto arreglado. Prendas eliminadas o no disponibles no se proponen. Datos nuevos no justifican reemplazar silenciosamente piezas de un outfit guardado.

## 9. Verificación y aceptación

1. Abrir una prenda muestra Información con frontal de estudio; las pestañas funcionan con tacto y teclado dentro del mismo modal.
2. Ir y volver de Conjunto conserva exactamente la sesión; cerrar una edición pendiente solicita una decisión, y cancelar el cierre mantiene los datos.
3. Mostrar y editar todos los campos definidos sin perder fotos, campos no cambiados ni textos heredados desconocidos.
4. Seleccionar tonos principal/secundarios, impedir duplicados y comprobar round-trip web/API/escritorio sin nuevos valores de enum ni normalización automática.
5. Cubrir cero usos, precio desconocido, precio cero, 29,95 € dividido entre tres usos, fechas desordenadas, registros eliminados y duplicados heredados.
6. Registrar hoy, repetir, recargar offline, sincronizar dos dispositivos y Deshacer: un día cuenta una vez y el resto del historial se conserva.
7. Probar fallo de almacenamiento, concurrencia entre pestañas, actualización remota, pérdida de red y conflicto rechazado: no se pierde el borrador ni se anuncia un guardado/sincronización inexistente.
8. Repetir pruebas de cambio selectivo, modos, capas, bañador y foto de estudio; comprobar 360/390/768 px, foco y que las barras fijas no se solapan.
9. Ejecutar pruebas de dominio, contratos, web y API relevantes y la suite de regresión antes de entregar. Las modificaciones anteriores de escritorio se conservan sin incluirlas en un commit de este diseño.

## 10. Handoff

Esta especificación no es una implementación ni una autorización de publicación. Tras la aprobación escrita se preparará el plan de implementación de esta primera entrega y se elegirá su ejecución. El desarrollo se mantiene en una copia aislada; fusionar o publicar requerirá una decisión posterior basada en verificación. No se cambia la web actualmente utilizada por David al guardar este documento.
