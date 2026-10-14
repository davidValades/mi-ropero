# Catálogo de marcas reutilizables

Estado: diseño técnico aprobado por el usuario el 14 de octubre de 2026. Implementación pendiente de revisión del plan; este documento define la migración y la compatibilidad antes de modificar los datos.

## Objetivo y alcance

Evitar duplicados y errores tipográficos al completar una prenda. Marca sigue siendo opcional. Selección mediante búsqueda con resultados compactos, no una lista enorme ni texto libre aceptado silenciosamente. Web y escritorio comparten el catálogo; funciona sin conexión y sincroniza después.

La foto adaptable de Información es una mejora independiente ya autorizada y se implementa reutilizando GarmentEditPhoto; no depende de este catálogo.

## Modelo y compatibilidad

- BrandSnapshot: Id estable, DisplayName, NormalizedKey, alias explícitos, Version y referencia opcional a la marca de destino si se fusiona.
- Cada GarmentSnapshot y ClothingItem incorpora BrandId opcional. El campo Brand existente se conserva como nombre de compatibilidad, no como identidad; no se elimina ni pierde durante la transición.
- Los lectores nuevos resuelven BrandId mediante el catálogo y muestran DisplayName. Si falta la referencia o todavía no llegó la marca durante la sincronización, muestran Brand como respaldo.
- Las versiones antiguas no conocen BrandId: el servidor conserva la referencia existente si reciben una edición sin este campo y el texto de marca sigue correspondiendo a la marca anterior. Un cambio real de marca se resuelve por clave/alias; un texto ambiguo se conserva para revisión, nunca se asigna por similitud.
- Marca vacía se representa con BrandId y Brand nulos. Una acción explícita de quitar marca debe distinguirse de un campo omitido por un cliente antiguo mediante la versión/capacidad del contrato.
- El catálogo privado pertenece al propietario del armario. Toda consulta y escritura se valida en el servidor; no se acepta una referencia de otro propietario.

## Catálogo inicial y búsqueda

- Lista inicial curada pequeña: Zara, Massimo Dutti, Scalpers, El Ganso, Nike, Adidas, Dockers e iets frans. Ampliable con las marcas existentes y nuevas confirmadas.
- Normalizar para comparar: trim, normalización Unicode, mayúsculas/minúsculas, espacios y puntuación. Se conserva el nombre visible. No quitar sufijos ni palabras arbitrariamente: marcas distintas pueden compartir partes del nombre.
- Alias explícito aprobado: Scalpers Co. → Scalpers. Alias nuevos solo tras confirmar que son la misma marca.
- Los resultados exactos preceden a prefijos y coincidencias parciales; dentro del mismo nivel, priorizar las marcas usadas en prendas no eliminadas y después ordenar por nombre. Mostrar como máximo seis resultados.
- Buscar sca devuelve Scalpers, con su nombre único. Un alias exacto selecciona la marca existente; no crea otra entrada.
- Similitud tipográfica solo genera sugerencias, nunca asignaciones. Scaplers propone Scalpers con acción de confirmar. Umbral conservador y desactivar sugerencias vagas para búsquedas muy cortas.
- Marca desconocida ofrece Añadir nueva marca. Antes de confirmar, comprobar claves y alias; si existen coincidencias parecidas, ofrecer reutilizar o confirmar expresamente que es otra marca.
- Escribir en el buscador no modifica una marca seleccionada hasta elegir otra opción. Si se intenta guardar con una búsqueda nueva sin resolver, pedir seleccionar, crear o dejar sin marca; no guardar texto libre por accidente.
- Teclado: flechas para resultados, Enter selecciona, Escape cierra. Etiqueta Marca, foco visible y anuncio de resultados. En móvil, objetivos táctiles de 44 px y lista sin desplazamiento horizontal.

## Persistencia, concurrencia y sincronización

- SQLite escritorio y estado local IndexedDB mantienen marcas junto al inventario. Guardar una prenda con marca nueva confirma la marca y la referencia en una única operación local; cancelar no crea entradas huérfanas.
- Incorporar entidad de sincronización Brand sin renumerar los discriminantes existentes. Las operaciones de marca preceden a las prendas dependientes.
- PostgreSQL valida unicidad de clave normalizada y alias dentro del propietario. Si dos dispositivos crean la misma marca offline, el servidor devuelve la identidad canónica y los clientes reconcilian las referencias pendientes; no se rechaza permanentemente la prenda ni se borran cambios locales.
- Cambios de nombre y fusiones conservan las identidades históricas mediante redirección. No se borran marcas con prendas o operaciones pendientes. Detectar y rechazar ciclos de redirección.
- Renombrar una marca actualiza su visualización y estadísticas por referencia. Los nombres de compatibilidad de las prendas se actualizan de forma controlada sin sobrescribir otros campos ni invalidar versiones silenciosamente.
- Clientes antiguos deben seguir recibiendo una representación compatible del inventario. Añadir negociación de capacidades antes de incluir eventos Brand; un cursor antiguo no puede omitir eventos necesarios para un cliente nuevo. Al actualizar, descargar el catálogo completo independientemente del cursor existente y después reanudar eventos.
- Despliegue por fases: contratos/servidor compatibles y migraciones aditivas, después web y escritorio. No exigir borrar IndexedDB, reemparejar ni reinstalar para conservar el armario.

## Migración y revisión

- Antes de modificar inventario, crear copia recuperable y producir informe con nombres originales, destinos seguros y casos ambiguos.
- Reejecutar la migración no crea marcas duplicadas ni vuelve a cambiar prendas ya resueltas. Mantener contador/revisión de migración y texto original en el informe.
- Unificar automáticamente diferencias de capitalización, espacios, puntuación y alias explícitos. Conservar variantes ambiguas y sugerirlas en revisión: no confundir similitud con identidad.
- Migrar prendas eliminadas también, sin restaurarlas. No cambiar fotos, usos, outfits, disponibilidad, lavado ni precios.
- Estadísticas, filtros y títulos resuelven la misma identidad, evitando contar Scalpers y Scalpers Co. por separado.
- Gestión compacta en Ajustes: marcas usadas, renombrar y revisar/fusionar variantes con número de prendas afectadas y confirmación explícita. No incluir scraping, logos descargados ni OCR.

## Componentes y responsabilidades

- Domain: reglas puras de normalización, alias, orden y sugerencias.
- Contracts: BrandSnapshot, BrandId opcional, resolución de identidad y capacidad de sincronización.
- Persistence / DesktopSync: esquema aditivo, catálogo local, migración, operaciones dependientes y aplicación de resoluciones.
- Api: unicidad por propietario, autorización, idempotencia, concurrencia y compatibilidad de clientes.
- Web: selector de marca reutilizable, sesión de edición reversible, catálogo offline, gestión/revisión y resolución en estadísticas.
- App: mismo selector y reglas en los flujos existentes; no duplicar lógica de normalización en XAML.

## Verificación requerida

1. sca encuentra Scalpers; uso previo decide orden entre coincidencias equivalentes.
2. Alias y variaciones de espacios/puntuación/capitalización no crean duplicados.
3. Scaplers solo sugiere; rechazar la sugerencia no cambia la prenda.
4. Crear marca nueva, cancelar, dejar sin marca, teclado y errores de almacenamiento preservan los datos.
5. Migración idempotente, casos ambiguos conservados, copia recuperable y ninguna alteración de fotos/usos/lavado/outfits.
6. Dos dispositivos offline creando una misma marca convergen en una identidad y conservan sus prendas.
7. Renombrar/fusionar actualiza todas las vistas sin sobrescribir cambios pendientes de metadatos.
8. Cliente antiguo y nuevo, cursor previo a la actualización, referencias todavía no recibidas y límites por propietario.
9. Información: foto grande, reducción opaca, recuperación, cambio a Conjunto sin alterar su flujo; edición conserva su comportamiento.

## Decisión para revisión

Aprobar este diseño permite preparar el plan de implementación y verificación de catálogo/sincronización. No implica que las marcas ya estén migradas ni que este documento esté publicado en producción.
