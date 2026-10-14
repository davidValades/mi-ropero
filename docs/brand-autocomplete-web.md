# Marcas en la web

En **Armario → prenda → Información → Completar datos / Editar información**, Marca es un buscador opcional, no texto libre guardado automáticamente.

- Las marcas utilizadas aparecen primero entre resultados equivalentes; se muestran hasta seis.
- `sca` encuentra Scalpers. `Scalpers Co.` reutiliza Scalpers, sin crear otra marca.
- `Scaplers` ofrece una sugerencia que hay que seleccionar. Escribir no sustituye la selección anterior.
- Para una marca desconocida: **Añadir nueva marca → Confirmar nueva marca → Guardar información**. Hasta guardar solo existe en el borrador; cancelar no crea marcas.
- **Sin marca** elimina explícitamente la selección. Una búsqueda pendiente pide seleccionar, confirmar o dejar sin marca antes de guardar.
- Flechas recorren resultados, Enter elige y Escape cierra la lista sin cerrar la ficha.

## Sin conexión y compatibilidad

La marca nueva y la prenda se guardan juntas en IndexedDB mediante una única operación CAS. La operación de marca precede a la prenda en la cola. Un error de almacenamiento conserva el borrador y no deja una marca huérfana.

Las marcas que ya existen como texto en prendas antiguas también se ofrecen como borradores con identidad estable por dispositivo. Dos creadores offline usan identidades distintas y el servidor las reconcilia por nombre. Solo se incorporan al catálogo persistido al seleccionarlas y guardar una prenda; consultar/buscar no migra el inventario. La comprobación de duplicados se repite contra el catálogo local más reciente al guardar. La reconciliación del servidor conserva sus controles por propietario e idempotencia.

Si se sincroniza un cambio que solo actualiza el nombre canónico y la versión de la marca, la edición abierta conserva la talla y puede guardar sobre esa nueva versión. Otros cambios concurrentes de metadatos, fotos o lavado siguen bloqueados para revisión; no se sobrescriben.

No se cambian fotos, precio, usos, disponibilidad ni outfits. Los nombres canónicos se proyectan para presentación sin alterar la fuente que compara una edición pendiente. No es necesario borrar la copia local ni volver a emparejar.

Esta entrega publica el autocompletado web. La administración para renombrar/fusionar marcas desde Ajustes, la revisión de migración global y el selector WPF quedan para las siguientes fases del plan aprobado; no se ejecutan fusiones dudosas automáticamente.

## Despliegue

Requiere la base compatible de catálogo (capacidad `brandCatalogProtocol: 1`), ya publicada. Este cambio web no añade migraciones de base de datos. Fusionar el código verificado en `main` activa el flujo de publicación existente. Verificar el SHA y estado READY en Vercel antes de dar por publicada la versión. Volver a la interfaz anterior conserva columnas, catálogo y cola; no borrar IndexedDB para resolver actualizaciones.
