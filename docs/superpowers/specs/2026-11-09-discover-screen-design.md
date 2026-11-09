# Descubrir en una pantalla

Propuesta del chat aprobada por el usuario con «sí hazlo»: tarjeta grande con el conjunto entero, sin scroll vertical; controles de voto siempre visibles; ocasión, saltar y deshacer compactos; ayuda y detalles en un panel. Mantener la navegación principal.

Se adapta la vista actual de Blazor, conservando las fotos de estudio individuales, el conjunto exacto y la lógica de recomendaciones/valoraciones. No se crea una imagen ficticia del conjunto. Las fotos usan `object-fit: contain` y un collage que aprovecha la altura disponible. El skeleton ocupa la misma geometría y sigue esperando el lote completo.

Se elige el espacio disponible de la aplicación (`100dvh`, safe areas y flex/grid) frente a un modo fullscreen que ocultaría la navegación. El bloqueo del scroll pertenece exclusivamente a la ruta Descubrir; al salir se recupera el comportamiento normal. Tras la petición de arrastre directo, la tarjeta se toma al pulsar sin espera de 320 ms: sigue los primeros píxeles, elige dirección con tolerancia de 16 px y confirma superlike al soltar tras subir 80 px; izquierda/derecha mantienen sus votos. La tarjeta consume el gesto táctil y la página no se desplaza. Botones y teclado siguen disponibles.

Ayuda y valoración del último conjunto pasan a un diálogo con foco contenido, Escape y retorno de foco. Ocasión y revisión siguen accesibles; errores largos se muestran sin desplazar fuera de pantalla los votos. Revisar también vacío, carga, imágenes fallidas, pantalla pequeña, horizontal, navegación posterior y movimiento reducido.

Alcance: web móvil y escritorio web. No cambia la aplicación nativa, API, inventario, pesos, sincronización ni workflows. La publicación es una acción separada del cambio de interfaz.
