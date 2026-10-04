# Outfits por capas y escaparate renovable

Fecha: 2026-10-04. Estado: aprobado por el usuario, con eliminación de outfits añadida. Prioridad: app web.

## Objetivo

Permitir combinar una camisa con un jersey sin sustituir una por otro, manteniendo sencilla la creación de outfits. Dar variedad a las fotos de las familias del armario sin cambiar la ubicación de las prendas ni introducir un carrusel automático.

## 1. Outfits por capas

El creador distinguirá cinco posiciones: base (camisa, camiseta o polo), capa intermedia (jersey o sudadera), pantalón, calzado y abrigo opcional. Una posición admite como máximo una prenda. El catálogo conservará sus familias actuales: no es necesario dividir la navegación de «Arriba».

La capa intermedia vacía se presenta como «+ Añadir jersey o sudadera», no como una tarjeta vacía permanente. Al añadirla aparece su foto y se puede sustituir, fijar o quitar. Si la prenda principal es un jersey o sudadera, puede usarse sola: la base es opcional y se ofrece como «+ Añadir camisa o camiseta». Para completar un outfit normal se necesita al menos una de estas dos posiciones superiores, pantalón y calzado. El abrigo sigue siendo opcional. Se permite guardar un borrador incompleto, diferenciándolo de una propuesta completa.

Al activar una capa opcional, el selector muestra opciones compatibles; no se añade ropa automáticamente a una posición opcional vacía durante «Cambiar». No se infieren grosor, ajuste ni características físicas que no estén registradas.

Las propuestas valoran la paleta, estilo, ocasión y temporada de todas las piezas seleccionadas. Se mantiene Fácil, Tonal y Contraste. «Cambiar» solo varía posiciones marcadas: conserva la prenda principal, las piezas no marcadas, las posiciones opcionales vacías y el modo elegido. El historial de alternativas incluye la capa intermedia y continúa buscando opciones frescas antes de repetir. Deshacer restaura piezas, posiciones activadas y selección de cambios.

Para un bañador se conserva el flujo específico: bañador, base ligera y calzado adecuado; no se ofrecen automáticamente jersey, sudadera, abrigo ni pantalón adicional.

## 2. Arquitectura y compatibilidad

Actualmente `CategoryGroup.Tops` incluye tanto camisas como jerseys, y el creador y el editor usan ese grupo como clave única. El editor también rechaza dos prendas de ese grupo. Añadir otra tarjeta visual no resuelve esa limitación.

Se introduce un concepto compartido de posición de outfit y un resolutor categoría → posición, independiente de las familias del catálogo. Compositor, búsqueda, filtros, bloqueos, historial y editor utilizarán esas posiciones; las reglas de completitud distinguirán las capas opcionales. Se limitará la refactorización a consumidores de estas interfaces.

Los outfits persistidos y sincronizados siguen siendo listas de `ItemIds`: la posición se deduce de la categoría de cada prenda. No se cambian los identificadores existentes ni el contrato de sincronización, y no se requiere migración de base de datos para representar cinco piezas. Los outfits antiguos se abren con la misma selección, sin autocompletar ni eliminar piezas.

Dos camisas o dos jerseys en el mismo outfit son un conflicto de posición: se informa al usuario y se conserva la lista original hasta que lo resuelva explícitamente. Las prendas desconocidas o eliminadas tampoco se descartan silenciosamente. Los adaptadores de escritorio afectados deben conservar y representar las capas al editar y guardar; si un editor heredado no puede hacerlo, debe impedir esa edición con un aviso explícito en vez de perder la prenda. La verificación cubrirá escritorio, web y sincronización.

## 3. Escaparate del armario

Las fotos que rotan son las portadas de las familias en `/armario`, no el orden de la cuadrícula ni la página pública de entrada.

Cada familia recorre sus prendas disponibles, no eliminadas y con foto frontal de estudio identificada. No se usa una foto original como sustituto. Si no hay candidatas, se muestra una portada neutra; el contador de prendas no cambia por este filtro de portadas.

La portada permanece estable al navegar, renderizar y recargar durante el mismo día. Se avanza al abrir el armario en una nueva fecha local. Si una sesión cruza medianoche, no se cambia la imagen mientras el usuario está navegando: el avance ocurre en la siguiente apertura. «Renovar escaparate» avanza manualmente las familias que tengan más de una candidata, sin repetir hasta recorrer sus candidatas. Con una sola candidata se conserva esa foto.

El estado de rotación es una preferencia local por dispositivo en el almacenamiento privado existente: fecha, identificadores y recorrido por familia; no duplica fotos ni se sincroniza con el servidor. Si una candidata desaparece o deja de estar disponible, se selecciona la siguiente válida. Un error al guardar esta preferencia no bloquea el armario: se mantiene estable en memoria durante la sesión.

No hay animación automática ni cambios temporizados. Sin internet funciona con los datos y fotos ya disponibles localmente; una foto no descargada muestra el placeholder existente, sin prometer descargarla offline.

## 4. Verificación y criterios de aceptación

- Crear, guardar, reabrir y sincronizar camisa + jersey + pantalón + calzado + abrigo sin perder piezas.
- Usar un jersey solo y un outfit antiguo con una única parte superior.
- Añadir y quitar capa intermedia; mantener vacías las capas opcionales en «Cambiar».
- Comprobar los tres modos cromáticos, todas las piezas como ancla, cambios de una sola posición y rotación con muchas alternativas compatibles.
- Preservar bloqueos, deshacer, propuestas de bañador y compatibilidad de estilo y ocasión.
- Detectar duplicados de posición sin eliminar datos; comprobar ida y vuelta local/API/web/escritorio de cinco identificadores.
- Probar portadas con cero, una y varias candidatas, cambios de fecha, recarga, renovación manual, altas/bajas y fallos de almacenamiento.
- Verificar en móvil que añadir una capa no hace confusa la selección, y que la barra de cambio sigue accesible.

## 5. Eliminar outfits

El detalle de un outfit guardado tendrá «Eliminar» en su menú de acciones. Pedirá confirmación con el nombre del conjunto y el texto «Las prendas y sus fotos se conservarán», con botones «Cancelar» y «Eliminar outfit». Cancelar no cambia datos. Confirmar persiste localmente la marca de eliminación y su operación de sincronización de forma atómica; solo entonces se cierra el detalle y desaparece de la lista.

Sin conexión, la eliminación queda pendiente en la cola existente. Se reutilizan el contrato `IsDeleted` y `SyncOperationKind.Delete` y la política de conflictos ya aceptada. Nunca se elimina una prenda, foto ni fichero remoto. Un error de persistencia mantiene el outfit visible y permite reintentar; se impiden envíos duplicados. Si otra sesión ha modificado el outfit después de abrirlo, se informa y se exige revisar la versión actual antes de borrar. Un borrado ya aplicado es idempotente.

Se verificará cancelar, confirmar, recargar offline, sincronizar con escritorio, fallo de guardado y concurrencia. Esta acción es independiente de las capas y de las portadas.

## 6. Entrega y límites

Primero se implementarán y verificarán las capas; después la rotación de portadas, como módulo de presentación independiente. No incluye reconocimiento de ropa, cámara, cambios en las fotos, clima ni nuevos servicios. El trabajo se mantiene aislado de la app instalada. Este documento no autoriza publicar, fusionar ramas ni modificar el inventario real; tras su revisión se preparará el plan de implementación.
