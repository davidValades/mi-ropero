# Aprendizaje personal de recomendaciones

Estado: aprobado por el usuario el 9 de noviembre de 2026, incluida la implementación. El usuario ha elegido equilibrio entre acierto y novedades. Implementado y verificado localmente el 10 de noviembre; commit, fusión en main y publicación autorizados por el usuario el mismo día.

## Objetivo

Mejorar las prendas propuestas al crear un outfit, las ideas de Hoy y las tarjetas de Descubrir usando las mismas preferencias. Aprovechar likes, superlikes y conjuntos realmente utilizados, conservando variedad y las restricciones de clima, ocasión, armonía, capas y disponibilidad.

## Situación verificada

- `Wardrobe.Domain/OutfitTasteProfile.cs`: preferencias exactas, parejas positivas, afinidad individual con tres conjuntos de apoyo y patrones de color/estilo. El superlike aporta el doble de evidencia inicial; un dislike afecta al conjunto exacto.
- Los patrones actuales son colores y estilos individuales, sin distinguir su posición en el outfit. Cambiar solo el abrigo puede generar otra firma de conjunto y aumentar el apoyo indirecto del mismo núcleo.
- `RecommendationSearch.cs` y `Wardrobe.Today/TodayOutfitService.cs`: usan gustos para ordenar candidatos. Los usos individuales intervienen en la rotación, pero no alimentan el perfil de gusto.
- `WebCatalogMapper.ToRecommendationContext`: entrega usos individuales y preferencias; no entrega los conjuntos usados `WearLook` al aprendizaje.
- `DiscoverDeckBuilder.cs`: mezcla conjuntos usados, guardados y generados, prioriza diversidad y alterna afinidad/novedad. La generación tiene un presupuesto limitado, por lo que ordenar mejor también requiere evitar que los primeros candidatos consuman toda la búsqueda.
- Las reacciones actuales no conservan fecha ni ocasión de la votación. No se inventarán esos datos para votos anteriores.

## Comportamiento propuesto

### Señales y confianza

1. Like y superlike siguen siendo señales explícitas; se conserva la mayor intensidad del superlike. Cambiar o deshacer el voto reconstruye el perfil sin dejar pesos antiguos.
2. «Me lo pongo hoy» aporta una señal implícita más débil. Repetir ese conjunto en días distintos la refuerza con un límite; nunca se convierte automáticamente en un like ni supera un rechazo explícito a ese conjunto.
3. Solo cuentan conjuntos confirmados con identidad e integrantes reales. Abrir una tarjeta, guardar un borrador, planificar, generar una propuesta o pulsar «Otra combinación» no indica gusto ni uso. No se reconstruyen conjuntos agrupando usos individuales del mismo día.
4. Reintentos de sincronización, duplicados de fecha y cambios de abrigo no cuentan como nuevas pruebas independientes del mismo núcleo. Se conservan las preferencias de las capas sin multiplicar el apoyo de camiseta, pantalón y calzado.
5. Con pocas observaciones se aprende despacio. El apoyo exige combinaciones distintas, no muchas pulsaciones sobre lo mismo. La señal se puede reconstruir desde los datos existentes y borrar/deshacer una acción retira su efecto.

### Qué se aprende

- Conjunto exacto y parejas concretas de prendas usadas juntas o valoradas positivamente.
- Afinidad individual prudente, respaldada por varios acompañantes distintos.
- Relaciones entre partes y atributos conocidos: colores de arriba/abajo/calzado, estilo, cortes y presencia de estampado. No asumir composiciones, corte o estilo que falten en la ficha.
- El dislike genérico sigue afectando al conjunto. No se castiga automáticamente a todas sus prendas; indicar qué pieza o qué motivo causó el rechazo sería una ampliación posterior opcional.

### Cómo se elige

Primero se filtran incompatibilidades y disponibilidad según la pantalla. Después se comparan afinidad personal, evidencia y variedad. La nota de coherencia continúa separada del gusto: no se presenta una probabilidad inventada de acierto.

- **Crear outfit:** proponer la mejor opción compatible con el perfil; las alternativas respetan las prendas fijadas y el modo Fácil/Tonal/Contraste.
- **Hoy:** procurar una propuesta cercana a tus gustos, una variación y una alternativa nueva compatible, cuando el armario permita diferenciarlas. Si hay pocas opciones, mostrar las reales sin inventar variedad. Evitar tres conjuntos cuyo cambio sea únicamente el abrigo.
- **Próximos días:** compartir el aprendizaje real; los usos simulados para diversificar la previsión no se incorporan como preferencias ni uso confirmado.
- **Descubrir:** mantener ejemplos familiares y nuevos; repartir la búsqueda entre prendas para que una familia o un pequeño grupo de anclas no monopolice las tarjetas. Las prendas en lavado pueden seguir apareciendo aquí para valorar estilo, sin ofrecerlas como disponibles hoy.

El perfil se recalcula/invalida cuando cambian los votos, conjuntos usados o atributos relevantes, evitando reconstrucciones costosas por cada renderizado. La búsqueda conserva sus límites, cancelación y respuesta asíncrona.

### Explicación breve

Cuando exista evidencia, permitir una explicación concreta: «Has usado juntas estas prendas» o «Se parece a combinaciones que te gustan». No afirmar preferencias sobre un color o corte con pocas observaciones ni añadir otra pantalla obligatoria.

## Alcance técnico y datos

- Perfil y reglas compartidos en el dominio, consumidos por Hoy, creador y Descubrir. Adaptar los consumidores del escritorio para conservar compatibilidad, sin rediseñar ni sustituir su instalación en esta entrega.
- Usar preferencias y `WearLook` ya sincronizados. No crear un servicio de IA, credenciales, tablas ni nuevos eventos de seguimiento para esta fase.
- El perfil es derivado: no modifica votos, prendas, usos ni lavado al consultar recomendaciones. Operaciones offline, conflictos y borrados mantienen sus protecciones.
- No introducir caducidad temporal de likes antiguos: carecen de fecha. Aprendizaje por ocasión explícita, motivos de rechazo y evolución temporal de nuevas reacciones se reservan para otro contrato si se aprueban después.

## Verificación y entrega

- Fixtures donde el mismo conjunto pase de desconocido a usado/like/superlike; comprobar el cambio esperado en los tres consumidores.
- Repetir un uso o sincronizarlo dos veces no infla el gusto; deshacer/borrar lo retira. Un rechazo explícito conserva prioridad sobre usos implícitos.
- Cambiar solo abrigo no satisface el apoyo de varios núcleos distintos; colores intercambiados entre partes no se tratan como el mismo patrón.
- Clima, ropa lavándose, ocasión, capas, prendas fijadas y armonía elegida prevalecen sobre la afinidad.
- Variedad real entre las ideas de Hoy, aprendizaje estable con datos escasos y exclusión de planes/usos virtuales.
- Comparar búsqueda y respuesta con el comportamiento anterior. No prometer mayor precisión personal hasta observar tus elecciones; verificar primero con casos controlados y pruebas de navegador.
- Revisión independiente por tarea. Tras verificaciones, preparar integración/publicación de la web conforme a la autorización de entrega, sin lanzar el workflow Windows manual ni modificar los workflows.
