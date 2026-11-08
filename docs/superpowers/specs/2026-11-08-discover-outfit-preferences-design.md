# Descubrir conjuntos y aprender preferencias

Estado: diseño aprobado por el usuario el 08-11-2026; implementación y comprobaciones documentadas en el informe de verificación. El usuario aprobó la idea y confirmó que rechazar un outfit debe afectar principalmente al conjunto; las preferencias sobre prendas se deducen con cautela. Este documento concreta las demás decisiones propuestas. No se ha autorizado todavía publicar esta función.

## Objetivo

Una experiencia de tarjetas que mezcla conjuntos usados, guardados y generados con la ropa real del usuario. Deslizar a derecha o izquierda expresa gusto y mejora el orden de las recomendaciones futuras, sin necesidad de guardar outfits ni registrar usos.

Plataforma inicial: web adaptable, priorizando iPhone. El aprendizaje reside en el dominio compartido para que el escritorio pueda consumirlo; no se rediseña el escritorio ni se le añade el gesto de tarjetas en esta entrega.

## Decisiones ya expresadas por el usuario

- Tarjetas con conjuntos usados, guardados y propuestos por la app.
- Preferencias mediante gesto de derecha/izquierda y persistencia para recomendaciones futuras.
- No exigir 100/100 para presentar un outfit.
- Dar prioridad a la valoración del conjunto. Un rechazo no equivale a rechazar todas sus prendas.

## Enfoques considerados

1. Guardar únicamente la preferencia exacta: aprovecha lo actual, pero no aprende sobre conjuntos nuevos.
2. Sumar o restar puntos a todas las prendas de cada tarjeta: simple, pero un mal emparejamiento castiga ropa que sí gusta y puede crear ciclos de repetición.
3. Preferencia exacta más inferencias limitadas y reconstruibles: elegido como propuesta y coherente con la cautela confirmada. Combina reglas de calidad existentes con patrones de parejas/prendas. No necesita servicios externos, modelos de IA ni nuevos campos de puntuación en cada prenda.

## Experiencia propuesta

- Actualización solicitada por el usuario después de publicar la primera entrega: «Descubrir» pasa al centro de la barra principal, entre Armario y Mis outfits, con icono de brújula. La navegación tiene cinco opciones: Inicio, Armario, Descubrir, Mis outfits y Ajustes. Se elimina el acceso duplicado de Inicio; la ruta sigue siendo `/descubrir`.
- Tarjeta con las fotos de las prendas reales, composición del conjunto y origen («Ya lo has usado», «Guardado» o «Una idea nueva»). El orden de prioridad del rótulo, si coincide en varias fuentes, es usado, guardado y generado.
- Derecha y botón con corazón: «Me gusta». Izquierda y botón de descarte: «No me gusta». «Saltar» no guarda valoración; «Deshacer» recupera la anterior.
- La puntuación queda oculta antes de votar, para no condicionar el gusto. Después se puede consultar la valoración orientativa existente; no se presenta una probabilidad de que vaya a gustar.
- Una explicación breve al comenzar: «Desliza para enseñarnos qué conjuntos te gustan». Las acciones tienen texto accesible y funcionan con teclado y pulsación, además del gesto.
- La tarjeta siguiente solo se convierte en activa cuando se ha guardado la reacción local. Mientras se guarda, se bloquean votos repetidos. Si falla, la tarjeta y el voto elegido se conservan para reintentar.
- Un gesto cancelado o por debajo del umbral vuelve al centro sin votar. El scroll vertical y el gesto del menú inferior siguen funcionando. Respeta movimiento reducido.
- Mejora visual solicitada después de publicar: el arrastre sigue al dedo con giro y rótulo proporcional al desplazamiento. Al votar, la tarjeta continúa desde su posición y sale hacia el lado elegido; botones y teclado usan la misma salida. Como ajuste del constructor, la salida dura 340 ms y la siguiente tarjeta entra en 220 ms; con movimiento reducido se usa un fundido breve sin desplazamiento ni giro. El guardado local sigue siendo necesario para avanzar, y un error recupera la tarjeta. No se modifica el algoritmo ni el significado de los votos.
- Consultar, generar, saltar, arrastrar o valorar nunca guarda un outfit, registra uso ni activa lavado. La valoración sí crea su operación de preferencia pendiente cuando corresponde.

### Disponibilidad, época y ocasión

«Descubrir» aprende estilo en general: admite prendas activas aunque estén lavándose y muestra su estado cuando sea pertinente; no ofrece «Me lo pongo hoy» en la tarjeta. La generación evalúa la ocasión elegida (Diario por defecto; Arreglado y Deportivo opcionales), sin tratar el tiempo de hoy como requisito de gusto permanente.

Hoy, calendario y compositor conservan sus reglas de ocasión, fecha, tiempo, lavado y bloqueos. Una preferencia nunca habilita una prenda no disponible ni mueve una prenda fijada.

## Construcción del mazo

1. Historial de conjuntos realmente registrados, usando `WearLook` o las referencias explícitas existentes. No reconstruir un outfit agrupando todos los usos individuales de una fecha.
2. Outfits guardados vigentes.
3. Combinaciones nuevas generadas mediante búsqueda conjunta existente y presupuesto acotado.

Se deduplica por `OutfitPreferenceKey` de las identidades únicas ordenadas, independientemente del origen, nombre o orden visual. Se descartan referencias borradas/ajenas, piezas repetidas por hueco y conjuntos incompletos o incompatibles.

La primera entrega admite para el mazo solo conjuntos completos con `RecommendationTier.Compatible` en la ocasión seleccionada. No aplica un corte ciego a la media numérica: una media alta no oculta incompatibilidades. Se acepta variedad dentro de lo compatible sin exigir 100/100; la falta de datos se identifica y no aporta puntos inventados. Las propuestas no dependen de la puntuación meteorológica.

La sesión mantiene firmas mostradas y saltadas para no repetirse. Las combinaciones con preferencia activa previa se omiten del mazo normal en nuevas sesiones; un acceso «Revisar valoraciones» permite volver a ellas y cambiar de opinión. Estas tarjetas de revisión conservan su reacción visible, sin registrarla de nuevo por abrirlas.

Se alternan fuentes y prendas cuando hay alternativas. Como decisión inicial del constructor, un turno de cada cuatro prioriza novedad dentro del mismo nivel de calidad; no se inventan porcentajes de acierto. Si alguna fuente está vacía se continúa con las otras. Un catálogo agotado muestra un final claro; no gira en bucle. La diversidad tiene prioridad sobre mantener cuotas imposibles.

No hay enumeración ilimitada de combinaciones ni regeneración del armario entero por cada voto: se genera un lote pequeño cancelable, se reordena y se renueva cuando haga falta. Los límites se ajustan midiendo con los catálogos de prueba existentes.

Las fotos usan los componentes de estudio y su preparación por lote. Se precarga solo la siguiente tarjeta; durante la carga hay un skeleton con el tamaño definitivo. Un fallo de foto permite reintentar o saltar, sin voto implícito ni espera infinita. Una prenda desaparecida invalida la tarjeta y cancela el gesto pendiente antes de guardar una reacción.

## Persistencia y sincronización

Se reutiliza `OutfitPreferenceSnapshot`: una reacción vigente por combinación exacta y propietario, con versión, operación única y borrado lógico para retirar la reacción. Se utiliza IndexedDB y el outbox existentes. Las reacciones canónicas siguen siendo legibles por los clientes actuales mediante el protocolo 1; los gestos y deshacer del nuevo módulo se habilitan con `RecommendationProtocol >= 2`, cuya extensión condicional se detalla abajo.

No se almacenan contadores incrementales ni pesos derivados en las prendas. El perfil se reconstruye a partir del catálogo efectivo de preferencias (canónico más proyección pendiente), cada firma una sola vez. Los reintentos, recargas, cambios de orden, apertura de tarjetas, coincidencia entre fuentes y sincronización no suman evidencia.

No se crea otra tabla de preferencias ni se guardan pesos derivados. Sí se amplía el contrato de operaciones y la capacidad anunciada para garantizar dependencias y deshacer seguros. Las preferencias anteriores cuentan como señales exactas y como la misma evidencia limitada que una reacción nueva; no se inventa cuándo se valoraron ni en qué ocasión. El historial de uso sirve como fuente de tarjetas y para la rotación existente, pero no se convierte por sí solo en un «me gusta».

Para deshacer se conserva en la sesión la reacción efectiva previa y el identificador de operación de la última acción. Se restaura el valor anterior, o se retira si no existía, mediante una operación condicional que referencia expresamente ese voto, nunca mediante otro upsert/delete normal sin dependencia. Las modificaciones de una reacción todavía pendiente dependen igualmente de su operación previa. El servidor valida ambas cosas en la misma transacción: el voto referenciado pertenece al propietario y a esa combinación, fue aplicado y sigue siendo la última escritura vigente. Una coincidencia de número de versión por sí sola no basta. Los reintentos conservan identificadores y comprobación idempotente.

Si el voto original se rechaza o otra escritura lo sustituye, su inversa/dependiente no se aplica: se refresca la reacción canónica y se ofrece revisar, sin eliminar una reacción ajena. Si aún no hay recibo, el deshacer queda pendiente de esa dependencia; la vista puede proyectar la intención local hasta resolverla. Un rechazo retira de la proyección el voto y todos sus dependientes inválidos, con aviso visual y sin efectos en outfits/usos. No se renuevan automáticamente sus IDs ni se rebasan contra versiones ajenas. Esta garantía exige ampliar el servicio de escritura y los validadores API existentes: el setter actual no la cumple por sí solo.

### Activación y servidores incompatibles

- Con API compatible comprobada, se habilitan votos/deshacer y se guarda esa capacidad por identidad de dispositivo/propietario.
- Sin red se permite votar si ese mismo acceso ya comprobó protocolo 2; no se extrapola la capacidad de otra cuenta. Un dispositivo nuevo sin comprobación puede explorar y saltar, pero se pide conectarse antes de valorar.
- Una respuesta actual que anuncie protocolo inferior deshabilita las nuevas escrituras del módulo y muestra «Actualiza la conexión para guardar tus valoraciones». No convierte operaciones condicionales a escrituras inseguras de protocolo 1.
- Si existen operaciones de protocolo 2 y la API es temporalmente incompatible, se conservan identificadas como pendientes, excluidas del lote enviado. Los cambios compatibles de prendas, outfits y usos continúan sincronizando. El orden y las dependencias de las preferencias se conservan para el siguiente intento compatible.
- Las capacidades cacheadas se retiran al cambiar/revocar identidad o cerrar sesión. Una API compatible nueva conserva lectura y escritura de preferencias de los clientes de protocolo 1.

La ampliación debe ser aditiva y comprobarse con las pruebas PostgreSQL existentes; no se modifica la política de ejecuciones de GitHub Actions. No se requiere una migración de datos para el perfil, aunque el constructor debe verificar índices y soporte transaccional para consultar el último voto aplicado.

«Saltar» y las firmas de exposición viven solo en sesión, no necesitan outbox ni sincronización. No se guarda una lista indefinida de gestos. La revisión de valoraciones permite retirar o cambiar cada reacción; no se incluye un reinicio masivo irreversible en esta fase.

## Aprendizaje propuesto

Dos resultados distintos:

- Coherencia: reglas actuales de estructura, armonía, estilo, capas y tiempo cuando proceda.
- Afinidad personal: señal derivada de las reacciones; ordena candidatos ya admisibles, sin cambiar la nota de coherencia ni presentarse como certeza.

Modelo inicial determinista y verificable:

1. Reacción exacta: preferidos por delante de neutros y rechazados detrás, dentro del mismo nivel de calidad y contexto admisible. Cambiar de opinión sustituye la señal previa.
2. Parejas de prendas: contribución positiva pequeña de los conjuntos que gustan. Se normaliza por el número de parejas para que añadir capas no multiplique el peso total de un voto.
3. Prendas individuales: afinidad positiva todavía menor y solo con apoyo de al menos tres combinaciones distintas con acompañantes diferentes. Una única prenda repetida en una tarjeta no cuenta como evidencia repetida.
4. Colores y estilos conocidos: patrones positivos débiles y normalizados, con apoyo de varias combinaciones. Los atributos desconocidos se excluyen. No inferir composición, corte, talla, ocasión de la reacción o intención tonal a partir de datos inexistentes.
5. Un descarte genérico penaliza solo esa combinación exacta. En esta primera versión no se propagan penalizaciones a sus parejas, prendas o colores: no se sabe qué elemento causó el rechazo. Explicar el motivo o señalar una pieza queda como posible ampliación.

Estas reglas son una propuesta técnica, no parámetros aprobados individualmente. Las constantes de normalización, el suavizado para pocas muestras y los topes son responsabilidad del constructor; deben ser explícitos, cubiertos por pruebas y comunes a todos los consumidores. No se entrenan ni recalibran en producción sin visibilidad. Los refuerzos indirectos tienen un límite que impide imponerse a una preferencia exacta o a una incompatibilidad.

El apoyo se calcula por combinaciones únicas, no por pulsaciones o apariciones. Se suavizan las señales con pocas observaciones y se limita su contribución: que unas zapatillas blancas aparezcan en muchos outfits no debe hacer que ocupen todas las recomendaciones.

El mazo usa el perfil para ofrecer ejemplos cercanos a lo que gusta y alternativas compatibles; no ordena únicamente por afinidad. Se conserva diversidad y posibilidad de aprender otros estilos. La rotación del día y las restricciones de lavado siguen participando en las recomendaciones de uso.

## Integración

- `Wardrobe.Domain`: servicio puro para perfil/afinidad; identidad estable de combinación; orden común reutilizable por `RecommendationSearch` y el mazo.
- `Wardrobe.Today`: incorporar la misma afinidad al ordenar candidatos en `TodayOutfitService`; mantener diversidad de las tres ideas, adecuación climática y límites de búsqueda. La web de cuatro días lo consume mediante sus servicios actuales.
- `Wardrobe.Web`: servicio de sesión para mazo/fuentes/deshacer; página adaptable; usar `PwaWardrobeState` para escribir preferencias y reaccionar a cambios de propietario, catálogo y sincronización.
- `OutfitComposer`: afinidad en propuestas iniciales, alternativas y selectores que ya reciben contexto; respetar la estrategia Fácil/Tonal/Contraste, huecos y prendas fijadas. No reescribir silenciosamente un borrador al llegar un voto.
- Escritorio: consume las preferencias existentes y el nuevo orden mediante dominio/Today compartidos cuando se actualice su binario. Este despliegue web no cambia por sí solo la aplicación instalada.

El perfil se calcula una vez por revisión efectiva de preferencias/atributos del catálogo y se reutiliza entre candidatos; no por cada nodo de búsqueda. Se invalida con cambio de propietario, reacción, borrado de prenda o metadatos relevantes. No se comparte estado entre propietarios ni se mantiene un perfil del anterior tras cerrar sesión.

Cambiar talla, precio o nombre no crea un conjunto nuevo ni elimina su reacción exacta. Al cambiar colores o estilo se reconstruyen los patrones con los atributos actuales: no hay snapshot histórico de esos atributos en el contrato vigente. Una prenda borrada deja de participar en patrones y candidatos, aunque se conserven tombstones de preferencias para sincronizar.

## Comprobaciones de aceptación

1. La misma combinación procedente de las tres fuentes aparece una sola vez.
2. Like/dislike funcionan con gesto, botones y teclado; arrastre cancelado y scroll vertical no votan.
3. Abrir, saltar o generar no escribe outbox, outfits, usos o lavado; votar escribe solo preferencia.
4. Votos rápidos/dobles, reintentos y recarga no suman evidencia duplicada. Error al guardar no avanza la tarjeta.
5. Cambiar una reacción y Deshacer reconstruyen el perfil; deshacer no pisa otro cambio concurrente.
6. Rechazar un conjunto no reduce el valor de sus prendas/colores/parejas; un like aislado no produce una preferencia fuerte por una prenda.
7. Perfil sin votos conserva la lógica actual; datos desconocidos y perfiles pequeños no presentan falsa confianza.
8. Ningún like habilita incompatibilidades, ropa borrada o ropa lavándose en recomendaciones para ponerse. Explorar ropa lavándose no cambia su estado.
9. Hoy, calendario y compositor aprovechan la misma afinidad y conservan diversidad, armonía seleccionada, fecha, prendas bloqueadas y simulación del lavado.
10. Preferencias offline sincronizan una vez y mantienen aislamiento de propietario. Cerrar sesión invalida mazo y gesto en curso. Conflictos no se convierten en sobreescritura automática. Caso obligatorio en PostgreSQL: voto base 0 y deshacer base 1 pendientes; otro dispositivo gana versión 1; se rechazan voto/inversa sin borrar la reacción ganadora.
11. Evidencia de aprendizaje con fixtures controladas: preferencia exacta domina indirecta; inferencias positivas solo con apoyo suficiente; retirar votos elimina el efecto.
12. Comprobación táctil a 390 × 844 con Playwright: tarjeta sin desbordamiento, fotos preparadas en lote, skeleton estable y movimiento reducido. Safari/iPhone físico se declaran pendientes hasta probarlos realmente.
13. Medir carga inicial y regeneración del mazo; no ejecutar búsquedas en cada frame del gesto. Registrar resultados reales sin prometer tiempos todavía no medidos.
14. Offline sin capacidad conocida no escribe reacciones. Capacidad incompatible no impide sincronizar otras entidades ni degrada deshacer a un delete normal. Clientes de protocolo 1 siguen funcionando con la API ampliada.

## Revisión independiente del diseño

Un revisor identificó dos decisiones que faltaban: deshacer no puede basarse solo en números de versión, y la incompatibilidad de preferencias no debe bloquear la sincronización completa. Se incorporaron dependencias explícitas con validación transaccional, activación por capacidad y lotes que permiten continuar con los demás cambios. Estas modificaciones son propuestas del constructor para cumplir la intención del usuario; requieren su aprobación junto con el documento.

## Límites y siguiente paso

Diseño local sin commit. No se cambian todavía código de producto, API, workflows ni datos reales. Tras la aprobación del documento se prepara el plan de implementación por tareas, incluyendo la ampliación de seguridad de preferencias y sus regresiones de concurrencia. Se implementa y verifica antes de pedir la publicación de esta función. La autorización de publicación del punto azul no se extiende automáticamente a este módulo nuevo.
