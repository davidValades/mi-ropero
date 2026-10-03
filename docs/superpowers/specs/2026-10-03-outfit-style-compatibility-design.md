# Conjuntos coherentes por estilo y ocasión

Fecha: 2026-10-03

Estado: especificación aprobada por el usuario el 2026-10-03. Autoriza preparar el plan; la implementación espera la revisión del plan y la selección de ejecución. La publicación se confirma por separado.

## 1. Resultado esperado

Evitar que Mi Ropero recomiende automáticamente ropa de vestir o chinos con zapatillas de entrenamiento solo porque sus colores combinan. La app debe proponer conjuntos coherentes, fáciles de explorar mediante fotografías, sin exigir conocimientos de teoría cromática. El motor será determinista y local, sin IA ni servicios externos.

Se conserva la libertad de elegir prendas manualmente y de consultar, editar o duplicar conjuntos existentes. Las nuevas reglas no reescriben outfits guardados. La clasificación se conserva y sincroniza entre escritorio y web; las recomendaciones funcionan sin conexión con el catálogo descargado.

La mejora principal es web. El dominio compartido y los datos del escritorio se actualizan para no mantener dos motores contradictorios. No se rediseña el escritorio completo.

## 2. Base comprobada y alternativas

`OutfitComposer.RecommendedCandidates` ordena por suma de puntuaciones cromáticas. Su filtro contextual solo añade restricciones a conjuntos de baño. `StyledOutfitEngine` genera Fácil, Tonal y Contraste a partir de candidatos, sin comprobar la coherencia estilística del conjunto completo. `Choose` y la reconstrucción de un outfit guardado reutilizan esos candidatos: no basta con añadirles un filtro, porque bloquearía elecciones manuales y podría perder selecciones antiguas.

`ClothingItem` tiene categoría, subcategoría y usos libres, pero ningún perfil de estilo estructurado. `GarmentSnapshot` transporta el catálogo, SQLite conserva las prendas y la API almacena instantáneas JSON. No se ha revisado todavía el perfil de cada prenda real.

Alternativas consideradas:

1. **Perfil explícito y reglas compartidas, elegido:** clasificación corregible, límites claros y la misma respuesta en ambos clientes. Requiere ampliar datos y proteger los clientes antiguos durante la sincronización.
2. **Deducirlo todo de marca, categoría y texto:** menos cambios de datos, pero no distingue de forma fiable unas Adidas urbanas de unas de entrenamiento. No se elige; solo se admitirán pistas inequívocas como apoyo a la revisión inicial.
3. **Dejar que el usuario filtre cada búsqueda:** evita parte de las mezclas, pero traslada la clasificación al usuario en cada elección y no arregla las propuestas automáticas. El selector de ocasión complementa el motor, no lo sustituye.

## 3. Clasificación de prendas

Añadir `GarmentStyleProfile` con valores estables: `Unknown=0`, `Training=1`, `Casual=2`, `SmartCasual=3`, `Dress=4`, `Beach=5`. Añadir `StyleProfile` a `ClothingItem` y como propiedad opcional de valor predeterminado Unknown al final de `GarmentSnapshot`, para conservar constructores y datos antiguos.

Es un perfil práctico para combinar, no una afirmación sobre la marca o el precio. Una zapatilla de entrenamiento es Training; una urbana, Casual; una minimalista puede ser SmartCasual si su diseño lo justifica. Un chino corriente suele ser SmartCasual, no equivale necesariamente a un pantalón de traje Dress. Las categorías actuales y los textos de usos, corte y tejido se conservan.

El escritorio permite seleccionar y corregir este perfil dentro del registro de la prenda, con etiquetas humanas y una explicación breve. La web lo muestra en los datos de la prenda, sin introducir un editor general de prendas que todavía no forma parte de su alcance. Un valor inválido se rechaza al guardar o sincronizar; ausencia significa Unknown.

Unknown no se inventa como Casual ni se presenta como compatibilidad comprobada. Es consultable y elegible manualmente, pero no completa automáticamente una propuesta. Cuando falten piezas revisadas, el editor indica que faltan prendas clasificadas y ofrece Ver todas.

## 4. Ocasión y reglas

El editor ofrece un control compacto **Diario · Arreglado · Deportivo**, independiente de **Fácil · Tonal · Contraste**. La ocasión inicial procede del perfil de la base: Training → Deportivo; SmartCasual o Dress → Arreglado; Casual, Beach o Unknown → Diario. El contexto de baño sigue activo cuando la base es un bañador y añade sus restricciones actuales de piezas y estación.

Perfiles admitidos en las propuestas:

| Ocasión | Perfiles admitidos | Preferencia antes del color |
| --- | --- | --- |
| Diario | Casual, SmartCasual, Dress, Training, Beach | Perfil igual al de la base; luego Casual y SmartCasual; luego el resto permitido |
| Arreglado | SmartCasual, Dress | Perfil igual al de la base; luego el otro admitido |
| Deportivo | Training | Prendas clasificadas como entrenamiento |

La pertenencia a la lista no basta: todas las parejas del conjunto deben cumplir los límites siguientes. Training con SmartCasual o Dress se excluye de recomendación automática; Beach con Dress también. Las demás parejas conocidas son admisibles, siempre sujetas a las restricciones de baño y disponibilidad existentes. Estas son reglas del producto para sugerencias, no prohibiciones de cómo vestir.

Así, unos chinos SmartCasual y unas zapatillas Training no aparecen juntos automáticamente ni siquiera en Diario; unos vaqueros Casual pueden admitir zapatillas urbanas o Training en Diario; Deportivo no supone que una zapatilla urbana sirva para entrenar. En Arreglado, un zapato Dress y unas zapatillas minimalistas revisadas como SmartCasual son alternativas válidas, ordenadas por afinidad antes que por color.

La base nunca se reemplaza. Si el usuario cambia a una ocasión incompatible con ella, se explica que esa base no encaja y no se genera una propuesta que afirme lo contrario. Puede volver a otra ocasión o mantener un outfit personalizado.

La ocasión es una preferencia del borrador, no un nuevo campo de `OutfitSnapshot`. Cambiarla actualiza las alternativas y avisos, sin sustituir las piezas ya elegidas: la acción explícita de aplicar Fácil/Tonal/Contraste o pedir Otra combinación genera nuevas piezas. No constituye por sí sola una modificación persistible del outfit.

## 5. Motor y elección manual

Separar tres responsabilidades:

- **Catálogo elegible:** prendas disponibles de un tipo permitido por las piezas activas y las restricciones contextuales existentes. Alimenta Ver todas, la selección manual y la reconstrucción de conjuntos guardados. No filtra por las nuevas reglas de estilo.
- **Evaluación de compatibilidad:** recibe ocasión, base y todas las piezas seleccionadas o propuestas. Devuelve admisibilidad, motivo y prioridad de afinidad de estilo. No depende de la UI, la base de datos ni la marca.
- **Orden cromático:** se aplica después de la compatibilidad y afinidad de estilo, reutilizando las reglas actuales. Desempate estable por armonía e identificador; no mezclar ambas prioridades en una suma que permita compensar una incompatibilidad con color.

El selector normal muestra Recomendadas agrupadas por Fácil, Tonal, Contraste y Sin guía de color. **Todas las armonías** significa todos los grupos cromáticos compatibles; no debe confundirse con **Ver todas las prendas**, una acción manual independiente que incluye perfiles desconocidos o incompatibles con la ocasión.

Una elección manual discordante se permite y se conserva. Se muestra un aviso breve junto al resumen del conjunto, no bajo cada tarjeta: por ejemplo, “Mezcla deportiva y arreglada. Puedes mantenerla o ver alternativas”. No invalida el guardado si las piezas siguen disponibles y el conjunto está completo. Unknown muestra “Estilo pendiente de revisar”, sin afirmar que combina o que no combina.

`Choose` debe validar elegibilidad, no pertenencia a Recomendadas. La reconstrucción y el refresco no eliminan prendas por las reglas nuevas. Los bloqueos anteriores de disponibilidad, piezas repetidas y contexto de baño se conservan; esta mejora no amplía esos límites.

## 6. Propuestas completas

`StyledOutfitEngine` y el compositor comparten la evaluación. Cada propuesta se valida contra todas sus piezas, incluido el abrigo si se incorpora expresamente; no basta con comprobar cada candidato contra la base ni usar el conjunto inicial del compositor como filtro inmutable.

Para las tres propuestas se busca una selección consistente en los tipos obligatorios con orden estable y poda temprana de parejas incompatibles. Se prioriza completar el conjunto dentro de la armonía solicitada; después afinidad estilística, puntuación cromática y desempate por identificadores. No habrá un recorte arbitrario de candidatos que oculte una solución válida: la búsqueda debe comprobarse con catálogos sintéticos de mayor tamaño y evitar trabajo repetido en cada render.

Si no existe solución completa, se muestran únicamente piezas compatibles y se explican los huecos. No se introducen prendas desconocidas ni ajenas a la ocasión como relleno. La disponibilidad de la armonía cromática y la integridad del outfit siguen siendo conceptos distintos, con sus estados explícitos.

La generación no incorpora abrigo por defecto. Una base abrigo se mantiene fijada; un bañador requiere parte de arriba y calzado, sin pantalón ni abrigo. Las llamadas existentes de escritorio mantienen su opción de baño desactivada salvo activación explícita.

### Aclaración solicitada durante la ejecución

«Otra combinación» conserva Fácil/Tonal/Contraste si hay una estrategia activa, además de la ocasión y base/fijadas. Puede variar solo una pieza o varias; no exige cambiar todos los tipos. No cambia a otra armonía ni rebaja un conjunto completo a parcial para variar. Si no existe alternativa, conserva la selección y lo indica. En selección Personalizada, mantiene la búsqueda estilística sin imponer armonía. Petición directa del usuario, 2026-10-03.

## 7. Persistencia y compatibilidad

SQLite añade una columna de perfil con valor predeterminado cero mediante la migración incremental existente. Se extienden lectura, guardado, mapeadores, copias de seguridad y pruebas de ida y vuelta, sin modificar las fotografías ni referencias de prendas.

La API transporta el nuevo campo dentro de sus instantáneas existentes, sin crear otra tabla PostgreSQL. Las instantáneas antiguas se leen como Unknown. En un Upsert de cliente antiguo que **omite** el campo, el servidor conserva el perfil existente en vez de borrarlo. Un cliente nuevo puede enviar Unknown explícitamente para restablecerlo. Esto exige distinguir presencia del campo en el JSON, no solo su valor deserializado.

La conservación ocurre solo tras la validación de propietario y resolución de la operación ganadora, dentro de la transacción actual. El estado y la revisión entregada en pull contienen el mismo payload efectivo; el historial conserva el cambio anterior y el registro de operación mantiene su identidad/idempotencia. Una operación perdida, repetida o rechazada no modifica el perfil. Se prueban también borrado/restauración y operaciones antiguas ya pendientes.

IndexedDB no se vacía: el nuevo campo viaja con la instantánea, y las entradas antiguas se interpretan como Unknown. Se conserva la cola, versiones y política actual de conflictos. Publicar primero la API compatible, después clientes y por último la clasificación inicial evita que clientes antiguos la eliminen. No se cambian autenticación, credenciales, almacenamiento de fotos ni proveedores.

## 8. Revisión inicial del armario

La entrega incluye revisar los datos y fotografías existentes para que las reglas no dejen todo el armario sin propuestas. Preparar un manifiesto por identificador con perfil propuesto y evidencia breve. Los casos inequívocos se clasifican; los dudosos permanecen Unknown, identificados para revisión. No clasificar unas Adidas como deportivas solo por la marca ni atribuir prestaciones técnicas por una foto.

Aplicar el manifiesto mediante el flujo normal del almacén y su cola de sincronización, con copia previa de la base y sin sobrescribir la app abierta. No editar directamente tablas de producción, archivos fotográficos ni outfits. El proceso es repetible sin operaciones duplicadas y no sobreescribe una corrección hecha después de preparar el manifiesto: verifica los datos de partida antes de cada cambio y señala los divergentes.

Tras sincronizar, comprobar perfiles y propuestas sobre una muestra real que incluya chinos, pantalón de vestir, vaqueros, zapatillas urbanas/minimalistas/de entrenamiento cuando existan y bañador. Si no se puede determinar el tipo de una zapatilla, se informa del caso pendiente.

## 9. Verificación y entrega

Pruebas de aceptación:

1. Chino o pantalón de vestir con zapatilla Training del color perfecto: no recomendado; sí elegible mediante Ver todas, con aviso no bloqueante.
2. Arreglado prioriza calzado compatible; cambiar la marca sin cambiar perfil no cambia la evaluación. Deportivo no recomienda zapatillas urbanas desconocidas como calzado de entrenamiento.
3. Todas las parejas de cada propuesta respetan los límites; repetir la evaluación o reordenar el catálogo no cambia resultados. La afinidad estilística precede al color.
4. Sin alternativa compatible, queda un hueco explícito, sin relleno arbitrario. Unknown se consulta y elige manualmente, pero no se recomienda automáticamente.
5. Diario/Arreglado/Deportivo y Fácil/Tonal/Contraste son controles distintos, accesibles y compactos; fotos, grupos expandibles y retorno al editor funcionan en móvil y escritorio.
6. Abrir, refrescar, editar o duplicar un outfit antiguo conserva su selección manual, aunque mezcle estilos. Cambiar ocasión no reemplaza piezas ni marca datos no persistidos como un cambio guardable.
7. Se conservan reglas de baño, base fijada, abrigo opcional, disponibilidad y protección de borradores durante guardado/sincronización.
8. Perfil sobrevive a guardado, copia de seguridad, sincronización, recarga y uso sin conexión. Cliente antiguo sin campo no lo elimina; Unknown explícito lo restablece; duplicados y conflictos no alteran esa garantía.
9. Migración de SQLite se prueba sobre copia, nunca sobre la única base real. Revisión inicial verificable, sin cambios a fotos ni outfits, y sin sobrescribir perfiles corregidos posteriormente.
10. Pruebas de dominio, contratos, persistencia, API, estado web y flujo visual pasan; comprobar latencia de generación con catálogos sintéticos y evitar recomputar propuestas por cada control renderizado.

La especificación se revisa primero; después se redacta el plan, se revisa y se elige su ejecución. Implementación y publicación son etapas posteriores: este documento no modifica la app instalada ni la web actual. Se reutilizará una copia de trabajo aislada, preservando cambios ajenos. La publicación y cualquier actualización que requiera cerrar la aplicación se coordinan explícitamente.
