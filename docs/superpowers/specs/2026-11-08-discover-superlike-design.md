# Superlike en Descubrir

Alcance aprobado en la conversación: añadir estrella azul, mantener brevemente y deslizar hacia arriba, doble peso frente al like, deshacer y sincronización. El usuario autoriza implementar, fusionar y publicar.

## Experiencia y significado

- Botón Superlike y flecha arriba con teclado. Gesto táctil: mantener 320 ms tolerando pequeños desplazamientos de hasta 16 px; después arrastrar hacia arriba al menos 80 px. Una subida normal sigue desplazando la página y no vota. Cancelar, bajar o soltar bajo el umbral no escribe.
- La estrella azul señala cuándo está armado el gesto. La tarjeta sigue al dedo y sale por arriba al confirmar. Movimiento reducido: fundido sin vuelo ni giro.
- Like pesa 1; Superlike pesa 2 antes del suavizado, con los pesos 65/25/10 existentes. Un superlike cuenta como una combinación independiente, no dos. Prioridad exacta: superlike, like, neutro, dislike, siempre tras compatibilidad, ocasión y clima cuando corresponde.
- La reacción sustituye a la anterior. Deshacer recupera valor e intensidad previos mediante la misma dependencia condicional; no se registra uso, lavado ni outfit.

## Compatibilidad elegida por el constructor

Guardar `IsSuperLike` como metadato aditivo sobre `Value=Like`, en vez de un enum desconocido para clientes anteriores. Así los clientes instalados siguen pudiendo leer un like sin bloquear el catálogo. Los clientes actualizados conservan y aplican la intensidad. No se necesita migración de base de datos.

La API anuncia `superLikeProtocol=1`. La web lo guarda por identidad y solo habilita nuevos superlikes con capacidad conocida. Cada operación que contiene o deshace intensidad lleva `SuperLikeProtocol=1`; ante una API anterior se retiene esa cadena y se siguen enviando cambios compatibles. Los clientes antiguos muestran un like normal y no ganan la nueva UI por actualizar la web.

Al actualizar una caché antigua se refresca una vez el catálogo canónico, corrigiendo intensidad en versiones iguales y conservando las operaciones pendientes. Si ese refresco falla, se bloquean las valoraciones hasta completarlo para que deshacer no pierda una intensidad desconocida. La capacidad y el indicador de migración forman parte de la comparación atómica nativa de IndexedDB. El escritorio actualizado refresca el catálogo por dispositivo una vez por coordinador y puede recuperar intensidad en registros SQLite de la misma versión.

Validaciones: intensidad únicamente sobre like activo; conservar deduplicación, propiedad y revisión/versiones, sin convertir operaciones pendientes a votos normales. La API guarda el indicador en su payload canónico y retira los metadatos exclusivos de operación.

## Verificación

Corrección tras el informe del usuario: se unificó la tolerancia de mantener y detectar intención en 16 px. La combinación inicial de 8 px para cancelar la pulsación y 12 px para reconocer intención podía desarmar permanentemente una pulsación con un pequeño touchmove entregado. Si la página se desplaza no se arma ni confirma un superlike. La protección se limita a la intención vertical para conservar los votos laterales. El texto pide esperar la estrella azul. Evidencia focalizada en `2026-11-08-superlike-gesture-fix-verification.md`.

Dominio: peso doble, prioridad, soporte mínimo independiente, sustitución y límites. API: roundtrip, validación, replay, deshacer condicional y concurrencia. Web: persistencia real serializada, capacidad por dispositivo y cadenas retenidas sin bloquear otros cambios. Navegador: botón/teclado, pulsación y arrastre reales, scroll normal, cancelación y movimiento reducido. Revisión independiente antes de publicar; verificar API y Vercel públicas sin votar sobre inventario real.
