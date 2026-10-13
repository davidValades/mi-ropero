# Lavado automático selectivo

## Objetivo

Registrar siempre cada uso de una prenda, pero crear una retención automática de lavado de 96 horas únicamente para las categorías que normalmente se lavan tras cada uso. El comportamiento debe ser igual en la aplicación web, el escritorio y la sincronización entre dispositivos.

## Regla de producto

Al marcar un outfit o una prenda como usada hoy:

- Se registra el uso para todas las prendas seleccionadas.
- Se añade automáticamente a la cesta de lavado solo si la categoría es una de: `Camiseta`, `Camisa`, `Polo`, `Bañador` o `Ropa deportiva`.
- No se añade automáticamente a la cesta: `Sudadera`, `Jersey`, calzado, pantalones, abrigos, accesorios y cualquier categoría no incluida en la lista anterior.
- Una prenda no incluida seguirá pudiendo marcarse manualmente como en lavado desde la experiencia existente.

No se cambiará retrospectivamente el estado de prendas que ya estén en la cesta de lavado.

## Diseño técnico

Se incorporará una política de dominio única que decide si una categoría activa lavado automático. Tanto la web como el escritorio la consultarán antes de construir operaciones de sincronización:

1. Para prendas con lavado automático se conserva el grupo atómico actual `WearWithLaundry`: uso, retención de 96 horas y look, cuando proceda.
2. Para el resto se registrará un uso normal sin crear ni modificar una retención de lavado.
3. Los grupos mixtos pueden contener ambos tipos de operación, pero todos conservan el mismo look histórico del outfit; el servidor no podrá asumir que cada uso lleva una retención.
4. La sincronización, los reintentos y los deshaceres mantendrán la semántica del tipo de operación original y no crearán una retención al reproducir un uso sin lavado.

La política será insensible a mayúsculas y a tildes para que los datos ya existentes sigan funcionando aunque una categoría use una variante razonable del nombre.

## Compatibilidad y seguridad

- Los contratos antiguos de `WearWithLaundry` seguirán siendo compatibles.
- El servidor seguirá validando los grupos de lavado que los clientes envíen, pero aceptará usos sin retención para categorías no automáticas.
- El deshacer seguirá liberando solo retenciones creadas por el uso original; nunca tocará un lavado manual posterior.
- Se preservan los límites existentes: sin IA, sin cambios automáticos retrospectivos y sin modificar el historial ya sincronizado.

## Experiencia

Después de confirmar un outfit, la cesta mostrará únicamente las prendas que recibieron retención automática o las que el usuario haya añadido manualmente. Zapatillas y otras categorías excluidas permanecen disponibles para nuevas recomendaciones.

## Verificación

Se crearán pruebas de dominio y de los dos clientes que demuestren:

- Una camiseta recibe una retención de 96 horas.
- Una zapatilla, jersey o sudadera registra uso sin entrar en lavado.
- Un outfit mixto conserva el look y solo bloquea las prendas aplicables.
- La sincronización y el deshacer no generan retenciones para categorías excluidas.
