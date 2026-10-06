# Inicio Hoy: tiempo local, outfits y colores que completan el armario

Fecha: 2026-10-05. Base de entrega comprobada: `main`, `7eddb3b`. La copia aislada conserva el diseño previo y la misma corrección de pruebas; los cambios nativos preexistentes quedan fuera.

Estado: David aprobó el diseño conversacional mediante «adelante»: actualización de ubicación al abrir Hoy después de activarla, ciudad manual como alternativa, tiempo, dos o tres propuestas visuales y funcionamiento offline honesto. Después de publicar la corrección técnica pidió implementar Hoy y añadir sugerencias de compra de colores que ayuden a combinar. Aprobó esta especificación escrita mediante «sí» el 2026-10-05. Las ideas de compra son de tipo de prenda/color, no productos de tiendas. La ejecución nativa elegida previamente se conserva. No hay implementación, nuevas pruebas funcionales ni publicación de Hoy.

## 1. Intención y alcance

David quiere abrir la web en el móvil y encontrar rápidamente qué ponerse según el tiempo de la zona en la que está. El inicio debe ser visual, breve y útil, sin repetir formularios ni explicaciones largas. Utilizará su armario real, fotos de estudio y reglas actuales de estilo/color. La recomendación meteorológica será orientativa, no una medición del aislamiento o impermeabilidad de una prenda.

También quiere descubrir qué compra podría aportar combinaciones a su ropa actual. El éxito no es completar todos los colores de una rueda: una idea debe explicar con qué prendas registradas encaja y evitar recomendar duplicados o tratar la falta de datos como una carencia real. La decisión de comprar siempre es del usuario. Las recomendaciones son reglas de estilismo, no una valoración objetiva o científica del gusto.

Este bloque introduce:

- Inicio Hoy para un dispositivo con acceso al armario, conservando la bienvenida y el acceso actuales para quien no está conectado.
- Tiempo de la ubicación actual aproximada, después de activarlo, o de una ciudad elegida manualmente.
- Temperatura, sensación térmica, mínima/máxima y riesgo de lluvia del día, con iconos y nombres comprensibles.
- Hasta tres outfits visuales, priorizados para ese contexto, que se puedan abrir y ajustar en el editor existente.
- Una sección secundaria «Para completar tu armario», con hasta dos ideas opcionales de tipo de prenda y familia de color, justificadas con prendas propias.
- Accesos funcionales a Armario, Crear outfit y Mis outfits, más Inicio en la navegación.
- Última previsión descargada y copia local del armario utilizables sin conexión, con estados y fechas explícitos.

Se mantiene el alcance global anterior, pero alta móvil de prendas, estadísticas generales y preferencias de estilo se desarrollarán después, con sus propios bloques. Aquí no se crean accesos que aparenten realizar esas funciones todavía inexistentes. Tampoco se añaden calendario, seguimiento de viajes, OCR, recorte, IA, probador, alertas meteorológicas de seguridad ni servicios de pago.

## 2. Punto de partida verificado

- `Pages/Home.razor` contiene una bienvenida pública en `/`, no un panel personal. La PWA ya tiene `start_url: /`.
- `AppNavigation.razor` enlaza Armario, Mis outfits y Ajustes. Las rutas `/armario`, `/outfits` y `/crear-outfit` están operativas.
- `WebAuthenticationState.GetAvailabilityAsync` reconoce el acceso offline de un dispositivo conectado. No se sustituye ese modelo ni se relajan passkeys, emparejamiento o validación de sesiones.
- `PwaWardrobeState` carga el catálogo local, sincroniza y guarda outfits mediante compare-and-swap y las operaciones existentes. Los datos meteorológicos no pertenecen a esa cola.
- `OutfitProposalSearch` ya busca conjuntos por estilo y armonía, sin limitar candidatos por posición. La capa intermedia y el abrigo son opcionales; la búsqueda puede incluir abrigo explícitamente.
- `OutfitEditorSession` conserva selección, base, piezas marcadas, modos, Deshacer y protección de salida. No tiene aún una entrada que cargue una propuesta de Hoy sin autorrellenarla de nuevo.
- No existe servicio de ubicación, previsión o caché meteorológica en esta web. Por eso es una nueva integración, no una variación de una pantalla meteorológica existente.

El trabajo permanece en la copia aislada actual. Los retoques nativos sin commit y el informe de mejoras anterior son preexistentes: no se editan, incorporan ni limpian con este bloque.

## 3. Pantalla y navegación

En `/`, un dispositivo conectado ve Hoy. Sin acceso válido se mantiene la bienvenida con passkey y emparejamiento; no se consulta ubicación, previsión ni prendas privadas. La comprobación de acceso y el catálogo local tienen estados de carga distintos: un catálogo todavía cargando no se presenta como vacío.

La pantalla tiene cuatro grupos:

1. **Hoy y tiempo:** fecha, zona o ciudad, icono, temperatura principal y datos secundarios compactos. Incluye Cambiar zona y Actualizar. Antes de configurar ubicación ofrece Usar mi ubicación y Elegir ciudad.
2. **Qué puedes ponerte:** hasta tres tarjetas con collage de fotos de estudio, una breve razón contextual —por ejemplo «Con una capa para el fresco»— y una acción para abrir la idea. La ocasión Diario, Arreglado o Deportivo reutiliza las etiquetas existentes y se puede cambiar; Diario es el valor inicial.
3. **Accesos:** Armario, Crear outfit y Mis outfits, sin contadores inventados ni widgets sin destino funcional.
4. **Para completar tu armario:** hasta dos tarjetas compactas, después de las ideas para vestirse con lo que ya existe. Cada tarjeta muestra tipo de prenda, muestra y nombre del color, ocasión, una explicación breve y hasta tres fotos de prendas propias. «Ver por qué» abre los ejemplos; «Ocultar por ahora» retira esa idea durante la sesión actual de Hoy. No se presenta una prenda hipotética como si estuviera registrada.

No se exige tener tres propuestas: una propuesta válida vale más que repetirla o presentar huecos como un outfit completo. Si no hay suficientes piezas compatibles se explica en una frase y se ofrece crear manualmente. Las prendas sin una foto descargada utilizan el estado y placeholder de `StudioPhoto`, nunca una foto original como sustituto.

Se añade Inicio a la navegación actual. En móvil se presentan los cuatro destinos Inicio, Armario, Outfits y Ajustes con icono y texto, sin añadir menús de categorías. En escritorio se conserva la navegación compacta. La barra móvil respeta safe-area y teclado, no tapa acciones o el final del contenido y queda detrás de los modales. El acceso a Ajustes no se esconde ni se sustituye por una sección de estadísticas aún pendiente.

Se mantiene la lógica de autenticación. Puede añadirse un acceso Ver Hoy tras un inicio de sesión normal, conservando Abrir mi armario; no se alteran las redirecciones o callbacks de emparejamiento/recovery.

Controles táctiles de al menos 44 px, textos visibles sin depender solo de iconos o colores, foco y navegación con teclado. Se verifican 360, 390 y 768 px, apaisado, texto 200 %, teclado abierto y ausencia de desbordamiento horizontal.

## 4. Ubicación y privacidad

### Activación

Sin una preferencia previa de Hoy para el dispositivo conectado, el modo inicial es Sin ubicación, incluso si el navegador ya conserva un permiso de geolocalización. La aplicación no pide ubicación por el mero hecho de visitar la web. Una preferencia Automática activada y guardada por el usuario sí se recupera en posteriores aperturas del mismo dispositivo.

Usar mi ubicación informa de que Hoy consultará la ubicación al abrirse y enviará a Open-Meteo una zona aproximada para obtener el tiempo. La activación es una acción explícita; después se solicita el permiso normal del navegador. Solo tras recibir una posición válida se conserva la preferencia Automática.

Con Automática activada, entrar de nuevo en Hoy realiza una única lectura de posición. Actualizar también permite repetir esa lectura. No se utiliza `watchPosition`, seguimiento continuo, actividad en segundo plano ni peticiones de ubicación desde otras pantallas. Desactivar el modo o elegir ciudad detiene el uso automático; no se afirma haber revocado el permiso del navegador, que se administra en sus ajustes.

### Precisión y almacenamiento

- Validar coordenadas finitas y dentro de los límites geográficos. Redondear latitud/longitud a una décima de grado en el adaptador de geolocalización antes de devolverlas a C#, persistirlas o construir una petición meteorológica.
- No guardar coordenadas GPS exactas, precisión exacta, altitud, rumbo, velocidad ni historial de posiciones. La única previsión guardada puede contener la celda aproximada necesaria para identificar su zona.
- Automática se muestra como «Mi zona · ubicación aproximada». No se inventa un nombre de ciudad ni se añade otro proveedor de geocodificación inversa.
- Ciudad manual permite buscar por nombre, mostrar país/región para distinguir resultados y seleccionar explícitamente uno. No elegir automáticamente el primero de varias ciudades homónimas. Redondear también el centro de la ciudad usado para consultar el tiempo.
- La elección y caché son locales a este dispositivo. No se sincronizan ubicaciones entre móvil y escritorio ni se envían al backend del armario.
- Las consultas externas llevan solo la búsqueda de ciudad o la celda meteorológica y variables necesarias. Nunca prendas, fotos, IDs de armario, datos de compra, tokens, cookies de sesión o cabeceras de autenticación. No registrar posiciones/URL meteorológicas en logs o analítica.

Denegación, timeout, posición no disponible o geolocalización no soportada dejan accesible Elegir ciudad, Armario y el creador. Una denegación suspende Automática hasta una nueva activación explícita: no solicitar permiso otra vez al reabrir la pantalla. Timeout o falta temporal de posición no provocan reintentos durante esa apertura. Se permite reintentar por una acción explícita y se presenta el estado sin prometer que se está usando la ubicación actual.

Se ofrece Olvidar zona para borrar las preferencias de zona y la previsión de Hoy. Cerrar sesión también las elimina y retira las ideas de compra y ocultaciones transitorias de la sesión. No borra el armario fuera del flujo de cierre de sesión ya establecido.

## 5. Previsión y proveedor

Se elige Open-Meteo con peticiones directas desde el navegador, separadas del cliente HTTP autenticado del armario. Así no hacen falta una cuenta, una clave nueva, endpoints meteorológicos en Render ni cambios en Supabase para este bloque. Las peticiones utilizan HTTPS, credenciales omitidas y sin referencia de página ni cabeceras privadas. El comportamiento CORS y la respuesta real se verificarán con coordenadas públicas sintéticas, nunca solicitando la ubicación física de David durante las pruebas.

Alternativas consideradas:

- **Proxy en la API:** centralizaría caché y límites, pero añadiría rutas, procesamiento de ubicación en el backend y dependencia del arranque de Render. Se reserva para necesidades futuras justificadas.
- **Solo ciudad manual:** evita el permiso de posición y simplifica el flujo, pero no satisface la actualización al viajar aprobada por David. Se conserva como alternativa, no como único modo.

La previsión solicita solo un día, con `timezone=auto`, grados Celsius y viento en km/h. Variables actuales: temperatura, sensación térmica, código meteorológico y viento; variables diarias: mínima, máxima y probabilidad máxima de precipitación. El dato mostrado como riesgo de lluvia hoy es el máximo diario, no una probabilidad de lluvia en este mismo instante.

El proveedor devuelve condiciones calculadas por modelos. La interfaz identifica la previsión y su hora de consulta, sin afirmar que es una lectura de una estación local o que está garantizada. Se incluye atribución visible discreta a Open-Meteo.

Se mantiene el uso personal no comercial, sin publicidad o afiliación, sujeto a las condiciones del proveedor. La explicación de ubicación no promete anonimato frente al proveedor: este recibe la zona aproximada y la conexión del navegador, y sus condiciones contemplan registros técnicos. Elegir ciudad permite no compartir una lectura GPS. No se amplía esta integración a una actividad comercial sin revisar las condiciones.

Validar estructura, unidades, zona horaria, fechas y valores finitos. Un campo ausente se presenta como no disponible, nunca como 0 °C o 0 % de lluvia. Un fallo HTTP, límite 429, timeout o JSON no válido no sustituye una previsión buena por un valor vacío. Cancelar peticiones al salir de la pantalla o cambiar zona; una respuesta antigua no puede reemplazar la última elección.

La fecha meteorológica corresponde a la zona horaria devuelta para la zona consultada. No se obtiene recortando un timestamp UTC ni se fija Europe/Madrid para quien está en otra zona. Se utiliza una conversión de fecha comprobable basada en la zona del proveedor. La fecha de Hoy sin previsión utiliza el dispositivo. Esto no modifica el contrato ni la zona de validación del historial Wear existente.

## 6. Caché y funcionamiento offline

Guardar una única última previsión correcta y la configuración en un almacén local separado de la instantánea/cola del armario, con formato versionado y asociado al DeviceId conectado. Guardar solo después de validar la respuesta; errores de almacenamiento se comunican y no se confirman como configuración persistida. No ampliar el contrato remoto ni el esquema cloud.

- Con red, la previsión para la misma celda y fecha se reutiliza hasta 30 minutos; volver a Hoy no dispara una descarga meteorológica idéntica si sigue vigente, aunque sí verifica posición cuando Automática está activada.
- Actualizar permite una descarga explícita; no polling ni reintentos automáticos ilimitados. Una búsqueda manual de ciudad se envía al pulsar Buscar, no por cada letra.
- Sin red, mostrar la última previsión con «Última previsión descargada», zona y fecha/hora de consulta. Una misma fecha con menos de 24 horas puede orientar propuestas, que indican que usan tiempo guardado.
- Si la fecha meteorológica ya no es hoy, tiene más de 24 horas, no puede comprobarse o corresponde a una zona distinta de la seleccionada, no se utiliza para recomendar clima actual. La tarjeta puede mostrarla claramente como antigua/de otra zona; las ideas pasan a no tener contexto meteorológico.
- En modo Automática sin poder localizarse offline no se afirma conocer la posición actual: «Última zona consultada». El tiempo guardado sigue visible, pero no se utiliza como clima actual sin confirmar que corresponde a la zona seleccionada. La ciudad manual sí puede seguir siendo una elección explícita válida offline.
- Sin previsión anterior, mostrar «Tiempo no disponible sin conexión»; el catálogo y las combinaciones locales siguen funcionando.

El almacén mantiene una generación local no sensible. Guardar una respuesta exige que DeviceId, generación y selección coincidan dentro de la misma transacción del almacén de Hoy, no solo una comprobación anterior a la escritura. Cambiar selección, olvidar zona y cerrar sesión incrementan esa generación y retiran las preferencias/datos correspondientes de forma atómica. La generación no contiene una ubicación ni un historial.

Así, una respuesta tardía no puede recrear el estado borrado, también al cerrar sesión desde otra pestaña. Se comprueba además el acceso del dispositivo antes de iniciar consultas y antes de persistir resultados. Una conexión nueva después de un cierre de sesión comienza sin configuración meteorológica, aunque reutilice DeviceId. Si falla una limpieza no se anuncia como completada y se ofrece reintentar; nunca se reactiva automáticamente una preferencia de un dispositivo sin acceso. Un almacén no disponible no debe bloquear la lectura del armario.

Una lectura puntual de geolocalización ya iniciada puede completarse en el navegador aunque se abandone la pantalla: se descarta su resultado por generación/ciclo de vida. No se inicia después ninguna consulta meteorológica ni guardado desde ese callback obsoleto.

## 7. Criterio de ropa según el tiempo

El contexto se deriva de sensación térmica actual válida; si falta, de temperatura actual válida. Si ambas faltan no se inventa una banda a partir de datos ausentes. Mínima/máxima sirven para advertir cambios del día, no para presentar una mínima nocturna como temperatura actual.

Reglas orientativas iniciales, aisladas y comprobables:

| Sensación o temperatura actual | Prioridad orientativa |
| --- | --- |
| Menos de 12 °C | Pantalón largo y jersey/sudadera o abrigo compatibles, si existen. Advertir si faltan capas registradas. |
| De 12 a menos de 20 °C | Pantalón largo; una capa intermedia o chaqueta como alternativa. |
| De 20 a menos de 27 °C | Propuestas sin abrigo de invierno; capa opcional para después si la mínima del día baja de 14 °C. |
| 27 °C o más | Propuestas sin abrigo ni capa intermedia; priorizar mangas cortas y prendas registradas para verano, sin exigir que existan pantalones cortos. |

Datos explícitos de estación y mangas ayudan a ordenar. Campos desconocidos permanecen desconocidos: no se infiere grosor, transpirabilidad, protección térmica o impermeabilidad desde una foto, marca, nombre o tejido ambiguo. Las prendas «Todo el año» no se descartan por la estación del calendario; se prioriza el tiempo real, también fuera del hemisferio norte.

Riesgo de lluvia de al menos 60 % permite un aviso breve «Puede llover; tenlo en cuenta al elegir calzado». No se etiqueta una zapatilla como impermeable ni se garantiza protección. Viento actual de al menos 35 km/h añade un aviso, y favorece una capa en las bandas frescas, no un abrigo pesado en un día de calor. La ausencia de esos datos no genera un aviso basado en cero.

Esta primera versión no registra propiedades técnicas nuevas en las prendas. No es una aplicación de avisos meteorológicos ni guía para condiciones extremas.

## 8. Propuestas y editor

Un servicio puro evalúa el catálogo disponible y outfits guardados completos contra ocasión, estilo y contexto. Solo prendas no eliminadas y disponibles; un outfit guardado que ya tiene piezas ausentes/no disponibles no se presenta como completo ni se repara automáticamente. Un bañador no se recomienda para Diario solo porque hace calor: se mantienen sus reglas al abrirlo desde Armario.

Para generar nuevas ideas se reutiliza `OutfitProposalSearch` con el catálogo y restricciones contextuales de Hoy, sin modificar las reglas del compositor general. El orden de evaluación es elegibilidad y coherencia de estilo, adecuación orientativa al clima, armonía y diversidad. No compensar una incompatibilidad de estilo con una buena puntuación cromática.

Se usan Fácil como punto de partida y los roles existentes Base, MidLayer, Bottoms, Footwear y Outerwear. En bandas frescas se permite la búsqueda con abrigo y bases de jersey/sudadera; con calor se omiten capas en las propuestas nuevas. No se llena una capa con la primera prenda sin revisar compatibilidad de todo el conjunto.

La generación usa como máximo doce bases iniciales de la familia Arriba (Base o MidLayer), priorizadas por ocasión/clima y rotadas de forma determinista según el día entre alternativas equivalentes. Es un muestreo de ideas, no una garantía de encontrar toda combinación del armario. Dentro de cada búsqueda los candidatos de las otras posiciones no se recortan a doce ni se alteran las reglas de equivalencia/variación existentes. Outfits guardados elegibles se evalúan antes de limitar bases nuevas. Se obtienen hasta tres firmas de prendas distintas; no se duplica una propuesta con otro título o cambiando el orden de sus IDs. Los desempates no dependientes de la rotación diaria usan identificadores ordenados de forma ordinal.

No se recomienda una combinación incompleta como lista para llevar. Si solo hay ideas no adecuadas al contexto, se identifican como ideas sin ajuste meteorológico y se ofrece completar datos/crear manualmente, sin afirmar que protegen del frío. Generar recomendaciones nunca guarda un outfit ni registra usos.

Una tarjeta se abre como nueva sesión independiente del editor, inicializada con exactamente sus piezas, base y ocasión. No ejecutar de nuevo el autorrelleno al abrirla. Una propuesta procedente de un outfit guardado crea una copia editable, no modifica el original. La sesión utiliza el catálogo actual: si una pieza cambió o dejó de estar disponible se informa y se mantiene la reparación explícita, sin reemplazarla en silencio.

El editor conserva selección manual, nombre, base y bloqueo de piezas. Fácil/Tonal/Contraste, cambio solo de prendas marcadas, opcionales vacías, alternativas frescas y Deshacer mantienen su contrato. Guardar pasa por `PwaWardrobeState` y sus operaciones habituales; no se guarda un contexto meteorológico dentro de OutfitSnapshot. Abrir/cerrar sin editar no fabrica una modificación pendiente. Cerrar o salir con cambios utiliza la protección existente.

Una nueva previsión o sincronización puede actualizar las tarjetas de Hoy, pero nunca la selección de un editor abierto. No se toma una sugerencia aceptada, un outfit abierto o la temperatura como un uso real de las prendas.

## 9. Ideas de compra basadas en huecos cromáticos

### Enfoque y alternativas

Se consideran tres enfoques: contar colores ausentes es sencillo y sirve como resumen, pero no prueba utilidad; simular encaje con las prendas propias permite justificar cada idea y exige más comprobaciones; recomendar productos concretos añadiría catálogos externos, precios cambiantes y condiciones comerciales. Se recomienda el segundo, de alcance acotado. No se implementan tiendas, enlaces de afiliado, anuncios, marcas recomendadas, precios inventados, carrito, lista de deseos ni compras automáticas.

El análisis es local, independiente de la red, y responde a la ocasión Diario/Arreglado/Deportivo seleccionada en Hoy. La lluvia o el frío de una sola consulta no convierten una compra en necesaria. No se recomienda un impermeable basándose únicamente en su color ni se infieren talla, tejido, presupuesto o gustos no registrados.

### Elegibilidad y duplicados

- Usar prendas no eliminadas con rol reconocido, color principal conocido y estilo revisado; las prendas que sirven como ejemplos deben estar disponibles y no marcadas como dañadas. El color se resuelve mediante `GarmentColor.For`, conservando el soporte de los datos anteriores.
- Para comprobar si ya se posee una alternativa equivalente se examinan todas las prendas no eliminadas, incluidas lavandería, reparación y retiradas. Un duplicado equivale al mismo rol, familia principal y un estilo compatible con la ocasión/candidato. No distinguir azul cielo y cian para proponer dos compras redundantes de la misma familia.
- Si una prenda del rol candidato tiene color o estilo pendiente y podría ser la alternativa equivalente, no afirmar que el color falta: suspender la idea afectada y ofrecer completar/revisar datos. No hace falta completar todo el armario para analizar los demás roles con datos suficientes.
- No interpretar catálogo cargando, sesión caducada, falta de conexión o foto no descargada como ropa ausente. La evaluación usa la instantánea local y, offline, lo identifica brevemente como «Según tu armario guardado».
- Limitar esta primera versión a roles Base, Bottoms y Footwear. Jersey y abrigo siguen en los outfits, pero no generan compras por capas o accesorios en este bloque. Una base sugerida se rotula como parte de arriba; no prometer un corte concreto si las reglas no lo distinguen.

### Beneficio comprobable

Un candidato contiene solo rol, familia y perfil de estilo ilustrativo compatible con la ocasión, sin identidad de una prenda real. Los colores candidatos proceden de la paleta contextual existente, con prioridad Fácil/neutros, seguida de Tonal y Contraste; la valoración de estilo va antes que el color.

1. Preseleccionar como máximo seis candidatos distintos por cobertura de parejas de prendas propias con estilo y armonía admisibles. Los desempates son estables por rol, familia y perfil, no por azar diario.
2. Para cada candidato, probar como máximo doce referencias reales diversas por familia/rol y, para cada una, los tres modos existentes. Usar la búsqueda conjunta existente con el candidato fijado; no basta una coincidencia aislada con una camiseta si el calzado del conjunto es incompatible. Como máximo 216 llamadas de búsqueda por evaluación; no recortar los candidatos internos de una búsqueda a las primeras prendas.
3. Retener únicamente ejemplos completos con la prenda hipotética y el resto de piezas reales. Revalidar estilo y armonía de todas las piezas; un resultado que no satisface el modo solicitado no demuestra el beneficio de ese modo. Deduplicar por IDs reales, rol y familia hipotéticos, sin contar otra vez una firma por haber cambiado el orden o el modo.
4. Exigir al menos dos ejemplos distintos comprobados por idea. Priorizar la cantidad de prendas propias distintas aprovechadas, después los ejemplos encontrados y, después, la armonía sencilla. Mostrar como máximo dos ideas y tres ejemplos de cada una.

La búsqueda es deliberadamente acotada, no un cómputo exhaustivo de combinaciones. Por eso la tarjeta dice «Podría encajar con estas prendas» y muestra pruebas visuales, no «desbloquea exactamente X outfits», «te falta» o «necesitas comprar». Las fotos son de prendas existentes; la pieza propuesta se representa con una silueta y muestra de color, nunca con una foto generada o un producto de tienda.

«Ver por qué» abre un modal informativo con la prenda hipotética señalada como «Idea de compra · no está en tu armario» y las prendas reales en cada ejemplo. No permite guardar un outfit que incluya esa pieza; sí abrir la ficha de una prenda real. Cerrar el modal restaura foco y la tarjeta. El análisis no añade prendas, outfits, usos ni operaciones a Outbox.

### Estados, actualización y privacidad

Si no hay un hueco útil comprobado, usar «No vemos un hueco claro con los datos actuales»; no afirmar que se posee un armario perfecto o que todas las combinaciones se han explorado. Si faltan datos relevantes, mostrar una acción para revisarlos en la ficha existente. No fabricar una recomendación para llenar el bloque.

Las ideas se recalculan al cambiar la ocasión o la instantánea de prendas, sin tocar un editor abierto. Toda evaluación tiene generación/cancelación: un resultado anterior no sustituye el catálogo vigente ni reaparece después de cerrar sesión. Al abrir un ejemplo se revalidan sus IDs y versiones; una prenda eliminada o modificada exige recalcular, no mostrar el ejemplo antiguo como válido.

Hoy muestra sus bloques principales antes de esperar a este análisis. Mientras se calcula, el bloque de compra puede mostrar una carga discreta; las búsquedas se ejecutan por lotes cediendo al navegador entre ellas y comprobando cancelación/generación. No encadenar el presupuesto completo de búsquedas en el render inicial ni bloquear navegación, permisos o edición para terminarlo.

Las ocultaciones son transitorias a la sesión de Hoy y no se sincronizan. La generación de ideas no realiza consultas externas ni transmite prendas, fotos o colores a Open-Meteo. Un fallo de este bloque no impide mostrar el clima, los outfits disponibles o los accesos principales.

## 10. Responsabilidades técnicas

- **Adaptador de ubicación:** permiso/posición por llamada, redondeo inmediato y errores tipados. Sin seguimiento continuo.
- **Cliente meteorológico/geocodificación:** consultas acotadas a los dominios oficiales, cancelación, validación y DTOs locales; sin reutilizar autenticación del armario.
- **Almacén de Hoy:** preferencia y una previsión, formato local versionado y borrado por sesión/dispositivo. Separado de Outbox y del CAS de prendas.
- **Estado de Hoy:** coordina acceso, zona elegida, carga, caché, respuesta vigente, ciclo de vida y sugerencias; catálogos/clima no bloquean mutuamente su primera presentación.
- **Reglas y recomendador:** funciones comprobables sin navegador, reloj/red reales o datos privados.
- **Analizador de huecos cromáticos:** función pura separada de la previsión y del compositor, con candidatos hipotéticos internos, exclusión de duplicados y ejemplos verificados. No devuelve entidades guardables ni muta el catálogo.
- **Componentes:** tarjeta de tiempo, elección de zona, tarjetas de outfit e integración del editor. Home y navegación coordinan, sin convertirse en un nuevo gran componente que contenga transporte/persistencia.

Primero se presenta el catálogo local. La sincronización normal puede continuar independientemente sin bloquear Hoy durante un arranque de Render. Sus errores conservan los avisos habituales; no se presentan como errores del proveedor meteorológico. No introducir nuevas dependencias de producto salvo necesidad demostrada y aprobada en el plan.

## 11. Verificación y aceptación

El plan de implementación debe incluir RED/GREEN antes de cambios de producto y comprobar:

1. Dispositivo no conectado: bienvenida, sin ropa privada ni solicitud de ubicación/tiempo. Dispositivo conectado offline: Hoy carga su copia local.
2. Primera apertura no pide ubicación. Activación, permiso concedido, denegado, timeout y no soportado. Reapertura automática una vez activada; manual/desactivado no localiza.
3. Ninguna petición ni registro local contienen GPS exacto, tokens o datos de prendas. Ciudad homónima requiere elegir; respuesta lenta anterior no sustituye nueva zona.
4. Parseo de unidades y campos faltantes, límites HTTP/429, timeout/JSON inválido, caché vigente, cambio de fecha/zona horaria, offline, caché antigua y fallo de almacenamiento sin pérdida del armario.
5. SignOut/Olvidar/cambio de dispositivo y pestaña paralela durante una petición: datos de Hoy no reaparecen después del borrado ni se reactiva Automática.
6. Bandas térmicas en 12/20/27 °C, mínima menor de 14, lluvia en 60 %, viento en 35 km/h, valores ausentes, estación desconocida/Todo el año y viaje a otra zona horaria. No atribuir propiedades técnicas no registradas.
7. Hasta tres outfits completos y distintos, estilo coherente, capas en frío, sin abrigo en calor, ropa no disponible/deleted, catálogo pequeño, datos desconocidos y ausencia de propuestas. No romper bañador ni cambio selectivo.
8. Abrir una propuesta conserva exactamente las prendas mostradas; guardar crea un nuevo outfit con operación local atómica, sincronización y nombre, sin modificar otro. Cambio de clima/remoto durante un borrador no reemplaza sus piezas. Funcionamiento offline y salida protegida.
9. Navegación móvil/escritorio, foco, lectores de pantalla, teclado, modal y barra sin solapamientos; inspección real de capturas en los tamaños/texto definidos. No borrar caché o IndexedDB de David para verificarlo.
10. Suite real .NET, build WebAssembly/API, pruebas publicadas con inventarios sintéticos, controles de JavaScript/empaquetado/contenedor relevantes y regresión de flujos actuales. Una prueba no ejecutada o un navegador físico no probado no se declara aprobado.
11. Ideas de compra: duplicado disponible/lavandería/reparación/retirado, tonos de la misma familia, estilo deportivo frente a arreglado, color o estilo desconocido, datos incompletos, ninguna idea útil y catálogo vacío/cargando. No mostrar compras por campos desconocidos ni por la lluvia de hoy.
12. Al menos dos ejemplos completos y distintos por idea, máxima de dos ideas/tres ejemplos, muestra hipotética explícita, ninguna operación de guardado, variantes que no cumplen el modo descartadas y orden estable. Inventarios sintéticos pequeños y de mil prendas respetan el presupuesto de búsqueda sin cortar los candidatos internos.
13. Cambio de ocasión, sincronización, eliminación de una pieza o cierre de sesión durante el análisis; un resultado tardío no reaparece ni reemplaza un borrador. Offline, información de copia local, modal/foco y Ocultar por ahora sin llamadas externas, sin GPS y sin mutaciones de inventario.

Las pruebas simulan localización y HTTP; no acceden al GPS real del usuario ni a su inventario. Si se necesita comprobar el proveedor real se usan coordenadas de una ciudad pública, sin cookies o credenciales. No se prueba en producción creando outfits, registrando usos o editando prendas reales.

## 12. Aprobación y handoff

Esta especificación registra el diseño conversacional de Hoy y la ampliación solicitada para sugerencias de compra; David la aprobó por escrito el 2026-10-05. Autoubicación significa que la aplicación la consultará después de que David la active en la interfaz y conceda el permiso, no autorización para que el agente consulte su GPS ahora.

Tras aprobar este archivo se redactarán y revisarán los planes de implementación, conservando la ejecución nativa ya elegida. No se empieza código de producto, instalación, alta externa o llamadas de ubicación antes de esa revisión. El diseño y su commit local no publican Hoy ni modifican la aplicación actualmente utilizada.

Integración en main y publicación serán una decisión posterior a la verificación de este bloque; no se utiliza la autorización de la entrega de ficha anterior como permiso indefinido para desplegar cambios nuevos. Se conserva toda modificación preexistente ajena a Hoy.

Seguimiento del diseño:

- [x] Revisar contexto y flujos reales de la web.
- [x] Presentar propósito, alternativas y diseño conversacional.
- [x] Registrar la aprobación de la opción automática después de activarla.
- [x] Escribir y revisar esta especificación: alcance, privacidad, offline, integración y criterios verificables.
- [x] Ampliar el diseño con ideas de compra cromáticas opcionales, reglas de duplicados, beneficio comprobable y ejemplos hipotéticos no guardables.
- [x] David revisa y aprueba la especificación escrita.
- [ ] David revisa los planes de implementación; se conserva el método de ejecución nativa.

## Fuentes de la integración

Documentación oficial consultada el 2026-10-05:

- [Previsión Open-Meteo](https://open-meteo.com/en/docs): coordenadas, variables actuales/diarias, unidades, zona auto y fecha local. Las condiciones actuales proceden de modelos meteorológicos.
- [Geocodificación Open-Meteo](https://open-meteo.com/en/docs/geocoding-api): búsqueda de localidades por nombre y resultados seleccionables.
- [Planes Open-Meteo](https://open-meteo.com/en/pricing): acceso gratuito para uso no comercial, sujeto a límites y sin garantía de disponibilidad; no convertir este diseño personal en un producto comercial bajo ese plan sin revisar sus condiciones.
- [Condiciones y privacidad Open-Meteo](https://open-meteo.com/en/terms): uso privado no comercial y registros técnicos del proveedor; no afirmar que una consulta de zona aproximada es anónima frente a este.
- [Geolocalización del navegador](https://developer.mozilla.org/en-US/docs/Web/API/Geolocation_API): contexto seguro y permiso del usuario. Se usará lectura puntual, no seguimiento continuo.
