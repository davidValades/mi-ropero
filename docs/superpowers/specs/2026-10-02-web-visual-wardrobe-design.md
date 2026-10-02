# Rediseño visual de la app web de Mi Ropero

Fecha: 2026-10-02

Estado: especificación revisada y aprobada por el usuario. Autoriza preparar el plan; la implementación espera la revisión de ese plan y la selección de ejecución. La publicación se confirma por separado.

## 1. Objetivo y alcance

Hacer más fácil consultar el armario y crear conjuntos, especialmente desde el móvil: menos navegación duplicada, menos texto permanente y más selección mediante fotografías. El usuario ha aprobado una navegación única, familias visuales, una propuesta de outfit protagonista, un editor compartido y una galería de conjuntos con edición y duplicación.

El resultado debe permitir encontrar una prenda, ver qué combina con ella, sustituir una pieza y guardar el conjunto sin aprender términos de teoría cromática ni pasar por varios editores distintos.

Se conservan las fotografías de estudio aprobadas, el catálogo privado, la autenticación existente, la aplicación de escritorio y la sincronización actual. La consulta y el guardado local seguirán funcionando sin conexión en dispositivos previamente autorizados y con los datos descargados. No se promete que una fotografía nunca descargada pueda verse sin conexión.

Fuera de alcance: nuevas imágenes o retoques, cámara móvil, OCR, cambios de credenciales o proveedores, migraciones de base de datos, funciones sociales, nuevas reglas de color y rediseño de la app de escritorio. Tampoco se añade eliminación de outfits en esta entrega.

## 2. Base técnica comprobada

La web es una PWA Blazor WebAssembly. `MainLayout` contiene navegación superior y varias páginas repiten la navegación. `Armario` muestra todas las categorías simultáneamente. `CrearOutfit` y `GarmentOutfitPanel` implementan dos interfaces distintas para componer conjuntos.

`PwaWardrobeState.SaveOutfitAsync` siempre crea un identificador nuevo. Los conjuntos ya están almacenados en `LocalWardrobeState.Outfits`, pero no tienen una galería propia. `OutfitSnapshot` ya incluye identificador, nombre, prendas, eliminación lógica y versión: no hace falta añadir campos al contrato para esta entrega.

El compositor de dominio distingue conjuntos normales y de baño. La recomendación contextual para bañadores está activada solo por los consumidores web, para mantener la compatibilidad con escritorio.

La API procesa operaciones ordenadas e idempotentes. Ante versiones distintas, conserva historial y aplica la política existente por fecha del cambio, con desempate por identificador de operación. Esta entrega no sustituye esa política.

## 3. Navegación y familias

### Navegación principal

Una sola navegación: **Armario · Mis outfits · Ajustes**. Será inferior en móvil, con iconos acompañados de texto y estado activo. En pantallas grandes se adapta al encabezado, sin mostrar una segunda navegación simultánea. El contenido y las acciones tendrán espacio para no quedar ocultos por la barra ni por el área segura del teléfono.

Rutas: `/armario`, `/outfits` y `/ajustes`. `/crear-outfit` conserva su acceso directo al editor. `/seguridad` conserva los enlaces de emparejamiento y gestión de dispositivos; se accede desde Ajustes. Seguridad deja de ser un destino principal, pero no se eliminan sus avisos ni confirmaciones.

### Entrada al armario

La vista inicial ofrece familias con fotografía representativa de estudio, nombre y número de prendas: **Arriba, Pantalones, Calzado, Abrigos y Baño**. Si existen accesorios o prendas sin clasificación, aparece **Otros** para que ninguna prenda quede oculta. Las familias vacías no ocupan una tarjeta. Una familia sin foto muestra un marcador reconocible, nunca otra fotografía ajena.

Dentro de una familia se muestran sus prendas y solo sus categorías específicas. Un control visible **Todas las familias** vuelve al nivel inicial. También existe **Ver todo** para consultar el catálogo completo.

La búsqueda global por marca, color o tipo muestra prendas directamente, incluso desde la vista inicial de familias. Si se inicia dentro de una familia, se mantiene ese alcance hasta volver a todas. Borrar la búsqueda restaura la vista anterior. Los resultados vacíos ofrecen borrar filtros o volver a las familias.

Los recuentos incluyen todas las prendas no eliminadas; las no disponibles siguen siendo consultables, con su estado visible, pero no pueden añadirse a un conjunto nuevo. La agrupación reutiliza `GarmentTaxonomy` sin cambiar la clasificación persistida.

## 4. Prenda y propuesta protagonista

Al abrir una prenda disponible se conserva un modal dentro de la app. En la parte superior se ve la fotografía de estudio y el nombre. La acción principal **Crear outfit** abre el editor dentro del mismo modal, sin otra ventana ni modales encadenados. Los detalles de la prenda, fotografías de etiqueta y trasera quedan en un apartado desplegable.

El editor presenta **un solo conjunto**, no tres propuestas completas seguidas más un borrador adicional. Las opciones **Fácil · Tonal · Contraste** seleccionan una propuesta sobre ese mismo conjunto. La ayuda cromática queda detrás de **Cómo combinar**, con una explicación breve por opción.

La prenda de origen aparece como **Base** y permanece fijada. Tocar otra pieza abre un selector visual dentro del editor. La pieza muestra su fotografía y nombre; no lleva una explicación de armonía bajo cada tarjeta. El selector permite filtrar por Fácil, Tonal, Contraste o Todas, con secciones expandibles. Las prendas sin color reconocido se mantienen en **Sin guía de color**, accesibles manualmente y sin presentarlas como una recomendación cromática comprobada.

Fácil se corresponde con la propuesta equilibrada del motor; Tonal con la análoga; Contraste con el acento medido. Si falta una propuesta de un estilo, no se sustituye silenciosamente por otro: se muestra que faltan prendas y se permite completar el conjunto manualmente. Al personalizarlo, se identifica como **Personalizado** en lugar de mantener una etiqueta de armonía que ya no representa la selección.

Cambiar de estilo es una acción explícita que reemplaza las piezas no fijadas del borrador; no guarda ni altera un outfit existente hasta pulsar Guardar. Cambiar entre datos y editor no reinicia el borrador.

Un bañador pide parte de arriba y calzado apropiado, sin pantalón ni abrigo. Un pantalón o una parte de arriba pide la pieza correspondiente y calzado; el abrigo es opcional. Si la base es un abrigo, no puede desaparecer del conjunto aunque normalmente esa pieza sea opcional. Se conservan las restricciones contextuales y de disponibilidad existentes.

Una prenda no disponible se puede consultar, pero la creación muestra su estado y queda deshabilitada. Accesorios o categorías no admitidas como base mantienen acceso a sus detalles y explican brevemente que debe elegirse otra base; no se generan piezas inexistentes.

## 5. Editor compartido y ciclo de vida

El modal y `/crear-outfit` utilizan el mismo componente visual y la misma lógica de sesión de edición. Las páginas anfitrionas solo deciden cómo abrirlo y dónde volver después de guardar o cancelar.

Cada sesión contiene: modo Crear/Editar/Duplicar, compositor local, prenda base, nombre, outfit de origen y su versión/selección inicial cuando corresponde, estilo activo, selector abierto, cambios sin guardar y estado de guardado. Los borradores de distintas aperturas no comparten un compositor mutable global.

Crear desde la galería empieza con un selector de base por familias, reutilizando la selección visual del armario. Elegir la base abre el mismo editor que el modal. No se enseña un identificador técnico como resumen de la base.

Una barra de acciones mantiene el nombre y **Guardar outfit** o **Guardar cambios** accesibles. En móvil se mantiene visible sin solaparse con la navegación; al abrir un selector, este incluye una salida clara al conjunto. Los botones distinguen guardar, volver y cancelar. Guardar se deshabilita durante la operación y si faltan piezas obligatorias o un nombre válido.

Cerrar o navegar fuera con cambios pregunta **Seguir editando / Descartar cambios**. Un selector abierto o la consulta de detalles no descarta el borrador. Tras guardar, se confirma el resultado local y se actualiza la galería o el contador de cambios pendientes sin navegar inesperadamente. No se añade recuperación automática de borradores sin guardar tras cerrar el navegador; la protección persistente empieza al guardar.

## 6. Mis outfits: consulta, edición y duplicación

La galería muestra los outfits no eliminados del almacenamiento local, con nombre y una composición de las fotografías de sus prendas. La composición es una cuadrícula de imágenes existentes, no una imagen generada ni un nuevo archivo persistido. Una tarjeta abre la vista del conjunto y ofrece **Editar** y **Duplicar**. El botón **Crear outfit** permanece visible también en la galería vacía. Se añade búsqueda por nombre y orden alfabético estable, ya que el contrato no contiene una fecha de creación.

Editar precarga exactamente las prendas y el nombre guardados. No rellena huecos ni cambia la combinación al abrir. Conserva el identificador del outfit. La base de una edición se elige de forma determinista entre sus prendas admitidas: bañador primero, después parte de arriba, pantalón, calzado o abrigo. Se muestra cuál está fijada; cambiar de base requiere iniciar un conjunto nuevo, no cambiar implícitamente el contexto de baño.

Duplicar abre un borrador independiente con el nombre inicial **[nombre] — copia**. No crea datos al pulsar Duplicar: solo al guardar, con un identificador nuevo. El original nunca se modifica.

Los outfits antiguos pueden contener prendas ausentes, eliminadas o no disponibles. La vista conserva sus referencias y muestra el problema. Al editar, los huecos se señalan y deben resolverse explícitamente antes de guardar; nunca se sustituyen automáticamente. Si la base ya no está disponible, se pide elegir una base válida para reparar el borrador. Si contiene varias prendas para una misma pieza o categorías no admitidas por el compositor, no se descartan silenciosamente: la vista sigue disponible y se ofrece crear otro conjunto; la edición directa queda bloqueada con un motivo breve.

## 7. Persistencia, sincronización y conflictos

Se reutilizan IndexedDB, `OutfitSnapshot`, las operaciones Upsert y los endpoints actuales. No hay cambios de esquema ni escrituras de prendas o imágenes por abrir, cambiar propuestas, editar o duplicar.

Guardar vuelve a leer el estado persistido y valida dispositivo, disponibilidad, base y piezas obligatorias. Crear/Duplicar generan un identificador nuevo con versión base cero. Editar conserva el identificador y usa la última versión de servidor conocida del outfit como `BaseVersion`; no inventa una versión de servidor local.

La instantánea local y la operación pendiente se guardan juntas mediante el almacén existente. Cada guardado usa un identificador de operación nuevo. Las operaciones anteriores no se modifican ni se eliminan para compactar cambios que podrían haber llegado al servidor sin respuesta. Las sucesivas ediciones locales de un mismo outfit conservan el orden de la cola y usan fechas estrictamente crecientes respecto a sus operaciones pendientes para que el desempate no revierta la edición más reciente.

Si el mismo outfit cambió localmente desde que se abrió el editor, guardar no sobrescribe esa selección silenciosamente. Se mantiene el borrador y se ofrece volver a cargar el conjunto o guardarlo como copia. La comprobación compara contenido además de versión, porque varias ediciones sin conexión pueden compartir la última versión de servidor conocida.

Mientras haya operaciones pendientes de outfits, la proyección local debe conservar la última selección pendiente aunque un pull traiga una instantánea anterior. El ajuste queda limitado a la proyección de outfits y debe conservar las garantías del almacén y de las otras entidades. La confirmación de una operación elimina solo los identificadores aplicados/reconocidos, sin borrar operaciones guardadas mientras la sincronización estaba en curso.

Se distingue **Guardado en este dispositivo** de **Sincronizado**. La falta de conexión deja los cambios pendientes. Un fallo de autenticación conduce al acceso existente sin borrar los datos locales.

La política de conflicto remoto sigue siendo la actual. Una operación rechazada permanece recuperable en la cola y el estado debe mostrar que hay cambios pendientes/no sincronizados; no se presenta como éxito. La galería permite abrir esa selección local y guardarla como copia si el usuario quiere conservarla. No se añade una nueva política de fusión ni se elimina automáticamente el historial o un cambio rechazado. La creación de una copia no resuelve ni descarta por sí sola la operación anterior.

## 8. Ajustes, fotografías y presentación

Ajustes reúne el estado y la acción de sincronización, la descarga para uso sin conexión y el acceso a seguridad/dispositivos. No se ocultan confirmaciones de revocación ni de liberación de espacio. Liberar espacio continúa limitado a fotografías bajo demanda, conservando las fotos de estudio y los datos locales.

Se mantiene el fondo crema, fotografías verticales 4:5 centradas y sin recortar la prenda, tipografía legible y acentos discretos. Las miniaturas representan siempre la prenda correspondiente; si falta su imagen se limpia cualquier foto anterior y se muestra un marcador. No se recuperan originales como sustituto de las fotografías de estudio aprobadas.

Las imágenes del catálogo, selector, modal y galería reutilizan el proveedor de medios y su caché. No se suben nuevos archivos por este rediseño. Los textos de descarga mencionan solo los medios realmente disponibles, sin prometer originales que la API ya no distribuye.

La simplificación reduce títulos e instrucciones redundantes, no las etiquetas ni los estados de error. Habrá foco visible, nombres accesibles, controles táctiles amplios, estado seleccionado identificable sin depender solo del color y navegación de teclado. El modal tendrá contención de foco, cierre accesible, bloqueo del fondo y devolución del foco al elemento de apertura; la confirmación de descarte no debe crear un segundo modal superpuesto.

## 9. Límites de componentes

- **Navegación del layout:** destinos principales y ruta activa; no posee datos ni borradores.
- **Selector de familias/prendas:** agrupación y búsqueda del catálogo, reutilizable para consultar y elegir base.
- **Sesión de outfit:** estado aislado del borrador, carga exacta de conjuntos existentes y validación previa al guardado. Reutiliza el motor de dominio; no duplica sus reglas.
- **Editor visual y selector de piezas:** presentan y modifican esa sesión; no implementan autenticación ni llamadas directas a la API.
- **Galería/vista de outfit:** lee la proyección local, resuelve imágenes existentes y abre sesiones Crear/Editar/Duplicar.
- **Estado y almacén web:** persistencia y cola transaccional para crear o actualizar outfits. Los anfitriones reciben el resultado del guardado para refrescarse.
- **Ajustes:** agrupa controles existentes; la seguridad sigue usando su servicio y rutas actuales.

Los cambios compartidos de dominio, si fueran necesarios, mantienen compatibilidad con las llamadas actuales del escritorio, especialmente con su opción de propuestas de baño desactivada por defecto.

## 10. Criterios de aceptación y verificación

1. A 390 px de ancho y en escritorio se muestra una sola navegación principal, sin desbordamiento horizontal ni acciones tapadas. También se comprueba orientación horizontal y contenido con texto ampliado.
2. Todas las prendas no eliminadas aparecen en alguna familia; búsqueda, Ver todo y retorno a familias funcionan. La categoría específica no aparece como una barra global abrumadora.
3. El modal ofrece un solo conjunto. Las tres opciones de estilo actúan sobre él, mantienen la base y explican las propuestas incompletas. Los candidatos se eligen mediante fotos y las prendas sin guía de color siguen accesibles manualmente.
4. Crear desde galería y desde prenda utiliza el mismo editor. Ninguna sesión cambia el borrador de otra. Alternar datos y combinación conserva la selección; salir con cambios pide confirmación.
5. Los conjuntos normales y de baño conservan sus reglas, y una base abrigo no se pierde. No se puede guardar un conjunto incompleto, sin nombre o con prendas que dejaron de estar disponibles.
6. La galería muestra los conjuntos existentes, busca por nombre y ofrece crear, editar y duplicar. Editar conserva el identificador; duplicar solo genera uno nuevo al guardar y deja intacto el original.
7. Abrir un conjunto antiguo no altera su selección. Las prendas perdidas y las combinaciones no representables se muestran sin sustituciones ni descartes silenciosos.
8. Crear y editar varias veces sin conexión persiste tras recargar. Al volver la conexión, las operaciones se procesan en orden y no generan outfits duplicados. Un guardado simultáneo a un pull no desaparece de la cola ni de la vista local.
9. Los conflictos, rechazos y errores de autenticación no se presentan como éxito ni borran el borrador o la operación. Se prueba recargar/guardar como copia ante una edición local que quedó obsoleta.
10. La galería, el editor y las prendas usan fotos de estudio, con marcador cuando faltan. Ninguna operación de este rediseño cambia archivos fotográficos, fuentes originales o referencias del catálogo.
11. Se prueban teclado, foco del modal, Escape, cierre con cambios y restauración del foco. Se verifica que las funciones de seguridad y descarga siguen accesibles desde Ajustes y sus rutas existentes.
12. Se ejecutan pruebas de dominio, estado web, sincronización y E2E de la PWA publicada localmente. Las pruebas existentes se adaptan a la nueva interacción sin eliminar sus garantías de disponibilidad, caché, uso sin conexión y compatibilidad con escritorio.

## 11. Entrega y decisiones fijadas

Primero se revisa esta especificación. Después se prepara y revisa el plan de implementación y se selecciona cómo ejecutarlo. La implementación debe incluir verificaciones y revisión del flujo completo, no solo una captura visual.

La publicación de esta entrega en la web actual requiere confirmar la publicación tras las verificaciones; este documento no crea recursos externos ni modifica producción. Se conservarán los cambios y documentos ajenos ya presentes en el repositorio, y no se sobrescribirá la app de escritorio abierta para comprobar una mejora web.

Decisiones fijadas: un único editor, edición por identificador existente, duplicación como borrador, familias basadas en taxonomía actual, estilos con nombres cotidianos, sin nuevos contratos ni esquema de base de datos, y protección de cambios pendientes sin cambiar la política de conflicto del servidor.
