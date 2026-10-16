# Recomendaciones de ropa coherentes, variadas y personales

Estado: propuesta escrita para revisión; no implementada ni publicada.

## Objetivo y alcance

Aplicar las seis mejoras aprobadas en conversación: diversidad real, rotación de prendas, mejor compatibilidad del calzado, evaluación del conjunto completo, preferencias personales y explicaciones útiles. Sin IA ni servicios nuevos. Prioridad de experiencia: web móvil; reglas y evaluación compartidas con escritorio, sin duplicar motores.

El éxito no se mide por producir siempre tres looks: se mide por ofrecer prendas disponibles, conjuntos coherentes y alternativas realmente distintas. Si el armario no permite tres propuestas suficientemente diferentes y compatibles, mostrar menos y explicar la limitación.

## Decisión de enfoque

Se recomienda ampliar el motor compartido de reglas y añadir señales personales explícitas. Una rotación puramente aleatoria sería más barata, pero no resolvería la coherencia ni explicaría decisiones. Un recomendador externo con IA queda fuera del alcance aprobado.

Separar generación de candidatas, evaluación y selección del grupo final. Reutilizar evaluación y razones en Hoy, ficha de prenda y editor, adaptando únicamente el contexto y las prendas fijadas. No hacer una reescritura general de autenticación, fotografías o sincronización.

## Invariantes

- Mantener la disponibilidad efectiva y la política selectiva de lavado actual. Ninguna preferencia o necesidad de variedad puede recomendar una prenda no disponible.
- Respetar las prendas bloqueadas y las casillas opcionales vacías protegidas. Otra combinación cambia solamente las partes seleccionadas y conserva Fácil, Tonal o Contraste.
- No reparar ni cambiar un outfit guardado sin intervención del usuario. Las nuevas reglas pueden advertir sobre una elección manual, no prohibir guardarla ni borrarla.
- Datos desconocidos no equivalen a incompatibilidad ni a una valoración positiva. Mantener la advertencia de estilo pendiente de revisar y la elección manual existente.
- Precio y marca no aumentan la calidad de una combinación. No inferir ajuste al cuerpo, preferencias, estampados o tejidos desde fotos o nombres comerciales.

## 1. Generación y rotación

El orden por identificador queda solamente como desempate estable, no como selección habitual de una prenda dentro de una familia de color/estilo. Antes de reducir candidatas equivalentes, incorporar la última fecha de uso registrada y las piezas ya mostradas durante la sesión. No agrupar como equivalentes prendas con distintos atributos usados por las nuevas reglas.

No descartar anticipadamente una candidata por no ser una de las primeras doce bases. La búsqueda debe ser acotada y cancelable, con reducción por equivalencia real y poda; cualquier límite operativo debe ser explícito y no presentarse como ausencia de combinaciones. Con los mismos datos, fecha y estado de sesión, el resultado será reproducible.

El historial sirve como preferencia suave entre alternativas coherentes. Sin registro de uso significa «sin uso registrado», nunca «nunca te la has puesto». No inventar días de uso ni modificar el historial al consultar propuestas. Otra combinación recorre las alternativas válidas antes de repetir; al agotarse, lo indica y permite reiniciar el recorrido.

## 2. Diversidad del grupo de Hoy

Generar varias propuestas válidas por base y seleccionar el grupo de hasta tres considerando el solapamiento entre sus prendas, no únicamente la igualdad de la firma completa. Pantalón y calzado repetidos pesan más que una capa opcional compartida. Cambiar solo un abrigo no convierte una propuesta en un look distinto.

Seleccionar primero dentro de niveles de compatibilidad equivalentes; la variedad nunca mejora artificialmente un conjunto incompatible o meteorológicamente desaconsejado. Priorizar la diferencia de pantalón/calzado cuando haya alternativas coherentes. Si solo existe un par de zapatos compatible, se puede repetir y se explica brevemente, sin inventar alternativas.

## 3. Calzado y datos de estilo

Añadir un perfil opcional de calzado: entrenamiento, urbano, minimalista, zapato de vestir, mocasín, bota, sandalia o sin especificar. Separarlo de la categoría y del estilo general actuales. No asignar un perfil por marca: unas Adidas no son necesariamente de entrenamiento.

Usar el perfil conocido con la ocasión y el resto del conjunto. Un chino no prohíbe zapatillas: unas minimalistas pueden encajar en casual arreglado; unas técnicas de entrenamiento merecen una advertencia o una alternativa más coherente. No imponer reglas absolutas nuevas cuando solo se conoce un estilo genérico.

Mostrar el campo en la información de calzado mediante opciones breves. Los registros existentes quedan sin especificar, sin reclasificación masiva ni cambios automáticos del inventario.

## 4. Evaluación conjunta

Evaluar las parejas y el conjunto entero, no solo cada pieza frente a la principal. Mantener la distinción de base, jersey/sudadera y abrigo. Considerar la combinación camisa-jersey y el número de capas según el contexto diario ya disponible; no interpretar composición textil como una medida exacta de abrigo.

Reutilizar Materials y Fit como información explícita. Añadir atributos opcionales y estructurados de estampado (liso, rayas, cuadros, estampado u otro) y protagonismo (discreto o marcado), y una normalización explícita del corte cuando sea reconocible a partir del dato introducido. Mantener el texto original; no convertir silenciosamente datos dudosos.

Los conflictos de varios estampados marcados, varias piezas muy voluminosas o formalidades distintas generan preferencias y consejos, no prohibiciones universales. Datos ausentes dejan la dimensión sin evaluar y no penalizan por sí mismos.

## 5. Preferencias explícitas, reversibles y privadas

En cada propuesta: «Me gusta» y «No me lo pondría», sin exigir guardar el outfit. La reacción se aplica a la combinación de IDs de prendas, no a cada prenda individual. La misma combinación reordenada es la misma preferencia; cambiar una pieza es otra combinación.

Permitir quitar o cambiar la reacción. No inferir rechazo por pasar a otra combinación, ni registrar un uso por marcar Me gusta. Las preferencias orientan el orden dentro de conjuntos válidos, con influencia limitada para no eliminar variedad ni anteponerse a disponibilidad, bloqueos o incompatibilidades claras.

Guardar y sincronizar por propietario con el mecanismo offline/outbox existente. Identidad estable, escrituras idempotentes, revisión de concurrencia y tombstone al quitar una reacción; reintentar no duplica ni resucita una preferencia retirada. Una edición concurrente se resuelve por revisión aceptada por el servidor, no por relojes locales. Aislamiento y cierre de sesión iguales a los del catálogo. No transmitir gustos a terceros.

Las prendas retiradas o borradas no reaparecen por una preferencia antigua. Una reacción histórica no debe bloquear el catálogo si alguna prenda ya no existe. Clientes anteriores ignoran las nuevas señales sin destruirlas; desplegar contratos y API compatibles antes del cliente que los requiera.

## 6. Explicación y presentación

Usar las mismas razones estructuradas para ordenar, evaluar y explicar, evitando que el selector recomiende algo que su propia ficha declara inadecuado. Orden conceptual: disponibilidad/estructura, ocasión y estilo, contexto meteorológico/capas, armonía elegida, señales de conjunto conocidas, preferencias y rotación. Usar niveles de compatibilidad antes de desempates; no publicar ponderaciones numéricas como una verdad estética.

Sustituir el porcentaje/barra de precisión aparente por un resumen contextual: «Equilibrado», «Contraste medido», «Revisaría el calzado» o «Faltan datos para valorar». Mostrar como máximo dos motivos breves y desplegar detalles bajo demanda. Un contraste deliberado no se considera peor que un conjunto neutro por definición.

Ejemplos de razones basadas en datos: «Calzado minimalista para una ocasión arreglada», «No repite el pantalón de las otras ideas», «Te gustó esta combinación». No afirmar una razón si el dato que la respalda no está disponible. Sin clima reciente, mostrar que no se ha aplicado ese criterio; sin preferencias, conservar una experiencia útil sin configuración inicial.

## Arquitectura e integración

- Dominio: evaluación conjunta y razones tipadas, perfiles opcionales, búsqueda/rotación respetando elegibilidad y bloqueos.
- Servicio compartido Hoy: selección diversificada y contexto de historial/preferencias. Adaptadores web y escritorio pasan los mismos datos y el mismo instante de evaluación.
- Contratos/persistencia/sync: campos opcionales compatibles y reacciones privadas versionadas con operaciones idempotentes.
- UI: controles breves de atributos y reacciones, explicaciones progresivas. Nada de cuestionarios obligatorios.

## Verificación y publicación

Pruebas deterministas con hora e inventarios controlados: varias prendas equivalentes, pocos zapatos, agotamiento de variaciones, datos incompletos, varios estampados conocidos, capas, los tres modos cromáticos, prendas bloqueadas, lavado y regreso a disponibilidad. Verificar diversidad por conjunto y no solo firmas únicas, y que la calidad no empeore por perseguir variedad.

Pruebas de preferencias: reacción en borrador sin guardarlo, quitar/cambiar, lectura offline, reintentos, concurrencia, eliminación de prenda, aislamiento de propietario, cierre de sesión y compatibilidad con cliente anterior. Las etiquetas y explicaciones deben corresponder a las reglas realmente aplicadas.

Verificar el mismo resultado del motor desde web y escritorio; probar UX móvil, teclado y reducir movimiento. Añadir comprobaciones de coste de búsqueda con inventarios representativos sin bloquear la interfaz ni recurrir a la suite Windows pesada de CI por defecto. Mantener PostgreSQL y despliegue existentes, sin cambiar sus disparadores.

Entrega por incrementos comprobables: primero evaluación y candidatas, después diversidad/rotación, luego datos/perfiles y preferencias sincronizadas, finalmente UI y paridad. Las seis mejoras siguen dentro de la entrega, no se consideran completas por terminar solo el primer incremento. No publicar hasta superar la verificación y recibir autorización de fusión/despliegue.

## Límites explícitos

No hay IA, reconocimiento visual, medición corporal, compras automáticas ni predicción de gustos por comportamiento implícito. El algoritmo propone; el usuario mantiene el control. No se modificará el inventario para rellenar atributos desconocidos sin confirmación.
