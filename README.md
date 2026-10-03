# Mi Ropero

Primera versión local de la aplicación de escritorio del ropero digital.

## Qué incluye

- Catálogo local con la primera batería del iPhone y nuevas compras; los dos pantalones Nike están registrados por separado.
- Fotos organizadas en `data/wardrobe/photos/Wxxx` con nombres `front.jpg`, `back.jpg`, `label-01.jpg` y `detail-01.jpg`.
- Copias de presentación en `data/wardrobe/photos/Wxxx/studio`: las fotos preparadas son 1200×1500 (4:5), centradas y con fondo crema. Las fotos que ya son de catálogo se conservan sin retoques a su resolución original; la galería las encaja completas, sin deformarlas ni recortarlas.
- Informe `data/wardrobe/photos/studio-review.md` para las fotos que requieren comprobación manual; las fuentes originales se conservan hasta aprobarlas.
- Ventana de revisión lado a lado con acciones separadas para aprobar o eliminar solo la copia local.
- Base de datos SQLite en `data/wardrobe/wardrobe.db`.
- Inicio por familias: parte superior, pantalones y shorts, calzado, chaquetas y abrigos; «Otros» aparece solo si hay prendas de otros tipos. Una galería central permite elegir por foto; los subtipos aparecen al entrar en cada familia. Volver de la ficha conserva la selección y el filtro.
- Búsqueda dentro de la familia elegida, acceso a todas las prendas y filtros adicionales desplegables.
- Dos vistas: **Armario** para consultar fotos, colores, combinaciones, favoritos, usos y lavado; **Gestionar** para altas, edición, revisión fotográfica, papelera y copias.
- **Editar esta prenda** abre un modal dentro de la app con marca, modelo, estado, año, color y otros datos. Guardar y cancelar conservan la selección y los filtros. Una prenda guardada que deje de cumplir los filtros permanece visible con un aviso hasta cambiar los filtros.
- **Talla, tejido / composición y corte / ajuste** se muestran en la ficha diaria y se editan en ese mismo modal. Los campos son opcionales; las tallas ya registradas se conservan y no se inventan tejidos ni cortes a partir de fotos.
- **Gestionar → Añadir prenda** abre un borrador. La ficha y las fotos pendientes se registran al guardar, no antes. Si cierras con cambios, puedes guardar, descartar o seguir editando.
- Importación de varias fotos con asignación por nombre (`front`, `back`, `label`, `detail`) y nombres locales estables.
- Recomendaciones deterministas por familia cromática y tipo de prenda, sin IA.
- Fotos ampliables desde la imagen principal, las miniaturas y las recomendaciones en un modal dentro del catálogo, con fondo oscurecido. Zoom (rueda o botones), navegación entre fotos y cierre con Escape, botón o clic fuera de la foto.
- Las combinaciones muestran la foto de estudio de cada prenda recomendada.
- **Combinar esta prenda → Inspiración** presenta tres propuestas visuales: discreta (neutros), tonal (familias cercanas con apoyo neutro) y con contraste (un acento). Explica el criterio y señala estilos o piezas sin opciones disponibles. **Personalizar por piezas** carga exactamente las prendas mostradas en el editor, con la base fijada; no guarda nada hasta elegir Guardar. Las reglas son locales, orientativas y sin IA.
- **Ver colores que combinan** muestra una paleta contextual para la prenda seleccionada: combinaciones equilibradas, misma familia/tonos cercanos y acentos. Cada color indica cuántas prendas disponibles y de un tipo compatible tienes. Al pulsarlo filtras las recomendaciones, no el catálogo ni la prenda base.
- **Color principal** permite sustituir la detección automática basada en el texto, sin IA. **Colores secundarios / detalles** conserva los colores de logos, rayas o estampados sin convertirlos en el principal. Guarda los cambios para aplicarlos. El modo «Sin identificar» no inventa una paleta.
- Conjuntos de parte superior, pantalón/short y calzado, con chaqueta si hay una disponible. Se indican las piezas que faltan; nunca se inventa ropa.
- **Ver conjuntos con esta prenda → Tu conjunto por piezas** permite elegir manualmente parte superior, pantalón/short, calzado y chaqueta opcional. La prenda inicial queda fijada; puedes desfijarla, fijar otras piezas, cambiar solo una o pedir alternativas para todas las no fijadas. Las fotos se amplían en el visor interno y el borrador se conserva al volver.
- **+ Crear outfit**, visible en la cabecera, ofrece **Desde cero** o **A partir de una prenda**. El nombre y **Guardar mi conjunto** permanecen al pie del editor. Cambiar de pestaña o ampliar una foto conserva el borrador; cerrar o empezar otro solicita confirmación si hay cambios sin guardar.
- **Guardar mi conjunto** registra exactamente las piezas elegidas en **Mis outfits**. Puedes guardar conjuntos parciales, indicados como tales; no se añaden piezas para rellenarlos. Las alternativas se ordenan por color y tipo, no por IA ni por tejido/corte. Si una prenda deja de estar disponible antes de guardar, se avisa y no se registra el conjunto.
- **Elegir prenda** abre un selector visual dentro de Conjuntos: fotos, subtipos disponibles, color y búsqueda por marca/modelo/color. Solo cambia la pieza elegida; cancelar conserva el borrador y las piezas fijadas no se pueden sustituir. Puedes ampliar una foto y volver al selector sin perderlo.
- **Mis outfits** reúne los conjuntos guardados, separados de las sugerencias de **Inspiración**, y ofrece otro botón **Crear outfit**.
- La estrella de cada tarjeta o ficha marca **prendas favoritas**. **Mis favoritas** las reúne y el selector de piezas permite filtrarlas. Quitar la estrella nunca elimina una prenda; enviarla a papelera oculta su favorita y restaurarla la recupera.
- Interfaz clara con superficies suaves, acentos verde salvia, acciones principales destacadas y controles redondeados.
- Botón **Me la he puesto hoy**, sin duplicados por día, con opción de deshacer. Historial, prendas más/menos utilizadas y coste por uso registrado.
- Disponibilidad editable: en el armario, para lavar, en reparación o retirada. Las recomendaciones excluyen las no disponibles.
- **Más filtros** combina tipo, estado, color principal, temporada, manga y ocasión/uso. Los campos nuevos sin datos quedan sin indicar.
- Selector **Estudio / Original** dentro del visor, con zoom y navegación. Conserva las fotos originales existentes; no genera nuevas imágenes con IA.
- **Gestionar → Enviar a papelera** conserva ficha guardada, fotos, favoritos e historial. **Gestionar → Papelera y copias → Restaurar** devuelve la prenda al catálogo.
- **Crear copia completa** genera un ZIP en `data/wardrobe/backups`, con SQLite y todas las fotos, incluidas las de la papelera. El ZIP solo se publica al completarse; incluye instrucciones de recuperación manual. Copia este archivo a otro disco para protegerte de averías.
- Sin IA, sin llamadas de red y sin modificar el iPhone.

Las combinaciones son orientativas: usan el color principal y el tipo de prenda, no analizan estampados, tejidos, clima ni formalidad. El precio por uso utiliza únicamente los usos que registres. Temporada y ocasión son filtros del catálogo, no criterios adicionales de las propuestas.

## Base privada de sincronización web

### Crear un outfit desde una prenda en la web

En **Armario**, abre una prenda y pulsa **Combinar** (o **Crear outfit con esta prenda**). El mismo modal muestra propuestas desplegables **Fácil y equilibrada**, **Tonal y análoga** y **Contraste medido**, con fotografías de estudio de tu ropa disponible. **Usar esta propuesta** carga exactamente esas piezas; **Cambiar** abre alternativas con fotos, ordenadas por color y agrupadas por armonía. **Otra combinación** cambia las piezas no fijadas sin añadir un abrigo que no hayas elegido.

La prenda abierta permanece fijada. Un bañador se completa con parte de arriba y zapatillas o sandalias, sin otro pantalón ni abrigo; se excluyen prendas declaradas exclusivamente de invierno y usos formales. En los demás conjuntos se usan parte de arriba, pantalón y calzado, con capa exterior opcional. No se inventan prendas, colores ni estilos ausentes. Estas orientaciones cromáticas no sustituyen tu criterio sobre tejidos, estampados u ocasión.

En el creador y en los modales, la barra inferior permanece visible al recorrer las prendas y sus alternativas. Pulsa su botón **Fácil / Tonal / Contraste** para abrir el desplegable y preparar el modo del próximo cambio; elegirlo no sustituye ninguna prenda. Marca **Cambiar** en las piezas que quieras variar: al principio no hay ninguna marcada. El botón principal indica qué cambiará, por ejemplo **Cambiar solo calzado** o **Cambiar 2 prendas**. La base, las piezas sin marcar y «Sin abrigo» se conservan. **Seleccionar todas / Desmarcar todas** excluye la base y los huecos; **Deshacer** recupera el último cambio automático sin borrar el nombre escrito. Si no hay alternativa en ese modo, se avisa sin cambiar las prendas. Tocar una foto permite seguir eligiendo manualmente. El formulario de guardar está al final del editor, separado de esta barra.

**Guardar outfit** guarda el nombre y las piezas elegidas en la copia local y añade el cambio a la cola de sincronización, incluso sin conexión. Al volver a abrir el armario o el creador con internet, se sincroniza con la API. Las fotos solo se ven sin conexión si se han descargado previamente. El borrador de este modal es independiente del creador de outfits; alternar **Fotos y datos / Combinar** lo conserva, y cerrar el modal lo descarta si no lo has guardado.

El cambio automático recorre alternativas compatibles antes de repetirlas, incluso cuando varias prendas tienen el mismo color y estilo. Si una pieza ya agotó sus opciones, puede mantenerse o reutilizarse para permitir una alternativa nueva en otra pieza marcada. El recorrido es temporal y conserva el modo de color, la ocasión y las piezas fijadas.

Además de la aplicación WPF local, el repositorio prepara `Wardrobe.Api`: una API privada para la futura PWA y para sincronizar dispositivos sin compartir directamente `wardrobe.db` ni las carpetas de fotos. Esta base todavía no está desplegada, no crea una cuenta cloud y no cambia el funcionamiento local de la aplicación de escritorio.

La API usa passkeys para que Face ID, Touch ID o Windows Hello se ejecuten en el dispositivo; solo conserva identificador de credencial, clave pública y contador. El emparejamiento usa un QR temporal de diez minutos y la recuperación rota un código de un solo uso. Las fotografías se guardan como objetos privados por propietario y checksum, sin URL pública.

Consulta [la configuración privada de la API](docs/cloud-configuration.md) antes de preparar un entorno remoto. No pongas nunca una conexión de base de datos, un token de arranque, una sesión, un código de recuperación ni credenciales S3 en archivos versionados.

La sincronización no sincroniza directamente `wardrobe.db` ni el diario de SQLite: envía cambios y fotos verificadas mediante la API privada. Es voluntaria, requiere que tú configures y autorices un entorno remoto compatible, y no se inicia al abrir la aplicación. Consulta [cómo activar y recuperar la sincronización de escritorio](docs/desktop-sync-activation.md) antes de conectarla.

## Ejecutar

Desde la carpeta del repositorio:

### Aplicación de escritorio local

```powershell
dotnet run --project src/Wardrobe.App/Wardrobe.App.csproj
```

### API privada de desarrollo

Antes de arrancar `Wardrobe.Api`, define fuera del repositorio `ConnectionStrings__Wardrobe`, `Passkeys__Domain`, `Passkeys__Origin` y `Security__BootstrapTokenHash`. El detalle de esos valores y del almacenamiento privado está en `docs/cloud-configuration.md`.

```powershell
dotnet tool restore
dotnet run --project src/Wardrobe.Api/Wardrobe.Api.csproj --launch-profile Wardrobe.Api
```

## Verificar

```powershell
dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj --no-restore
dotnet test tests/Wardrobe.Api.Tests/Wardrobe.Api.Tests.csproj --no-restore
dotnet build src/Wardrobe.Api/Wardrobe.Api.csproj --no-restore
dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj --no-restore
dotnet build src/Wardrobe.App/Wardrobe.App.csproj --no-restore
dotnet run --project tests/Wardrobe.App.Smoke -- "RUTA_ABSOLUTA_DEL_REPOSITORIO"
```
