# Propuestas de ropa para cuatro días

Estado: flujo aprobado en el chat el 04-11-2026: propuestas sin guardar, «Me lo pongo hoy», conjunto destacado del día y los tres siguientes más pequeños.

## Alcance

La web muestra hoy y los tres días siguientes en el calendario. El día seleccionado dentro de esa ventana tiene una propuesta destacada y los otros días muestran vistas compactas. Inicio mantiene sus ideas actuales y añade las tres propuestas futuras en pequeño. Las fechas históricas conservan el historial de usos; fuera de la ventana no se inventa una previsión.

Cada propuesta usa la previsión de SU fecha, con mínima/máxima, lluvia, viento y capas; la zona procede de la selección existente del usuario. No se pide ubicación automáticamente desde el calendario. Se ofrecen cambiar la combinación y revisar sus prendas. La consulta, generación y cambio no escriben outfits, planes, usos, lavado ni outbox. La elección es temporal.

Solo hoy ofrece «Me lo pongo hoy». Se reutiliza el flujo de uso sin guardar: fecha local actual, selección completa revisada, disponibilidad, reintentos sin duplicados, lavado selectivo y deshacer. Un cambio de día o de identidad invalida una confirmación antigua.

## Opciones consideradas

1. Guardar los cuatro outfits tras confirmar: descartado por el usuario, crea una barrera innecesaria.
2. Guardarlos automáticamente: descartado; las sugerencias no deben convertirse en planes.
3. Proponerlos sin guardar: elegido. Guardar un outfit sigue siendo opcional en el editor.

## Decisiones de implementación

Se amplía el cliente meteorológico compartido con una operación separada de cuatro días, sin modificar el contrato diario ni el escritorio. La previsión se valida por fecha y zona horaria. Se reutiliza el motor de recomendaciones con un presupuesto limitado, cancelación y diversidad entre días. El lavado proyectado de las propuestas es solo una simulación; nunca modifica la ropa real. Calzado y capas reutilizables no se bloquean como camisetas.

La caché temporal pertenece al dispositivo y a la selección de zona. Se descartan resultados antiguos al cambiar de identidad/zona. Sin red se usa la última previsión disponible en la sesión cuando siga siendo válida; en caso contrario se indica «Sin previsión» y las propuestas no se presentan como adaptadas al tiempo. No se añaden API, migraciones ni credenciales.

## Verificación

Pruebas del cliente de cuatro días; recomendaciones por fecha, diversidad, lavado real y simulado; ausencia de escrituras al consultar; uso de hoy sin outfit guardado; imposibilidad de registrar un futuro; cambio de identidad/fecha; errores de red; calendario y vistas compactas con Playwright a anchura de iPhone. Se conserva la autenticación recién publicada y el trabajo pendiente de escritorio.

El usuario autorizó implementar y verificar este flujo y después confirmó hacer commit, fusionar en main y publicar el 04-11-2026.
