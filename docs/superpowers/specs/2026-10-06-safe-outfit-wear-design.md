# Uso de outfits con Deshacer protegido

Fecha: 2026-10-06. Estado: especificación aprobada por David en conversación; implementación pendiente de aprobación del plan y método.

## Objetivo y alcance acordado

David quiere marcar que ha llevado un outfit sin registrar cada prenda por separado. Aprobó un botón «Me lo he puesto hoy» en Mis outfits y en las propuestas de Hoy, confirmación con fotos para excluir piezas no utilizadas, deduplicación por prenda/día, cálculo de coste por uso, funcionamiento offline y Deshacer que conserve los usos anteriores. Tras la revisión de la primera candidata, eligió **protección completa**, ampliando la comprobación al servidor.

Esta especificación conserva esa experiencia. No introduce calendario, historial independiente de outfits, contador de usos del outfit, OCR, IA, nuevos permisos, cambios de autenticación ni modificaciones de las prendas/outfits guardados. La confirmación registra las piezas realmente seleccionadas; no guarda automáticamente una propuesta de Hoy como outfit.

La ampliación es arquitectónica porque añade una intención de sincronización que la API debe validar de forma distinta de un borrado ordinario. Se documenta antes de continuar la implementación. La publicación necesita autorización propia; elegir protección completa no publica la candidata.

## Decisión de diseño

Se elige **Deshacer condicionado a la operación original en el servidor**. Es la única autoridad que conoce qué alta fue aceptada y si sigue siendo el estado vigente.

Se descartan el borrado normal basado en la versión local y la mera sincronización previa: una modificación de otro dispositivo puede llegar después de esa lectura. También se descarta limitar Deshacer a supuestas operaciones no enviadas: una cola local no demuestra que otra pestaña o un envío con respuesta perdida no las haya enviado.

### Experiencia de usuario

1. Abrir un outfit o una propuesta actual de Hoy y pulsar «Me lo he puesto hoy».
2. Mostrar una confirmación dentro del modal con fotos y casillas. Se incluyen las piezas disponibles; las ausentes/no disponibles se muestran desmarcadas con explicación. Es necesario seleccionar al menos una.
3. Al confirmar, capturar los IDs exactos y la fecha local real del clic. Mientras se guarda, bloquear elegir, quitar, variar y guardar prendas, así como cerrar/salir del editor. No perder un resultado ya persistido si cambia un parámetro o termina una actualización de fondo.
4. Tras un guardado local correcto, mostrar el resultado y «Deshacer uso del outfit». Los usos ya existentes ese día no se incrementan ni forman parte de lo que puede deshacerse.
5. Al deshacer, la copia local refleja la solicitud y muestra «Pendiente de sincronización». Solo se afirma confirmación remota después del recibo del servidor. Si se rechaza una pieza, se recupera su estado remoto y se informa de cuáles se conservaron; no se presenta un éxito completo inexistente.
6. Cancelar no escribe nada; Escape en la confirmación cancela esa confirmación sin cerrar el outfit. El foco vuelve al botón; después de confirmar puede pasar a Deshacer. Nombres accesibles: modelo/categoría más ID, no únicamente Wxxx. Fotografías de estudio, sin fallback a originales; casillas y acciones alcanzables con teclado, pantalla pequeña y texto al 200%.

Deshacer se ofrece durante la vida de la acción en el modal. No se promete conservar su botón tras cerrar, recargar o cerrar sesión. Los usos y las solicitudes pendientes sí son duraderos. Una acción nueva no debe perder silenciosamente el resultado de una escritura en curso.

## Contrato de sincronización seguro

Añadir `SyncOperationKind.UndoWear = 3`, manteniendo `Upsert = 0`, `Delete = 1` y `Restore = 2`. Solo se admite con `SyncEntityKind.Wear`.

El payload nuevo es `WearUndoSnapshot(ItemId, Date, OriginalOperationId)`. La identidad sigue siendo `ItemId|yyyy-MM-dd`. La fecha corresponde al alta original, no al día posterior en que se deshace. `OriginalOperationId` es obligatorio y no vacío. El cliente no inventa una versión de aceptación ni utiliza el número de operaciones pendientes como prueba de propiedad. `BaseVersion` mantiene su validación general, pero no sustituye la condición sobre el alta original.

La solicitud lleva su propio `OperationId`, estable en todos los reintentos. Se envía como **UndoWear**, nunca como Delete ordinario. No se convierte en un borrado normal para mejorar compatibilidad o resolver un rechazo.

El resultado aceptado se publica en el pull como un cambio Wear **Delete** con un `WearSnapshot` ordinario y su versión real. El historial de la solicitud conserva su intención UndoWear. Así los clientes de escritorio y web antiguos pueden recibir el resultado sin interpretar el payload nuevo.

Un servidor antiguo rechaza el valor nuevo mediante su validación de enum. Ese rechazo es un cierre seguro: el cliente conserva/restaura el estado autoritativo, informa de que no se pudo confirmar Deshacer y nunca intenta Delete como alternativa. El despliegue debe actualizar y verificar la API antes de activar/publicar el cliente nuevo.

## Garantía del servidor

Dentro de una misma transacción, y antes de alterar el uso:

- Comprobar sesión/dispositivo autorizado y pertenencia al armario.
- Encontrar la operación original del mismo propietario, entidad Wear y prenda/día. Debe ser un Upsert realmente aceptado; un rechazo, una ausencia o un ID de otra entidad/propietario no autorizan nada.
- Encontrar la revisión aceptada del alta original. El uso actual debe seguir activo, con esa revisión como `LastServerRevision` y su misma versión. El alta original debe coincidir con la identidad de la solicitud.
- Comparar y modificar el estado de forma protegida frente a escrituras concurrentes. No pasar por la resolución «gana el timestamp más reciente». No basta con validar en memoria y escribir después sin conservar la condición.
- Si las condiciones se cumplen, escribir el tombstone, historial/revisión y recibo idempotente en la misma transacción. Si no, devolver rechazo específico sin sobrescribir el uso vigente.

Se reutilizan `SyncOperations`, `SyncRevisions` y `EntityStates`; sus claves permiten acreditar la operación/revisión. No se prevén tablas, extensiones ni migraciones SQL nuevas. Las comprobaciones deben incluir `OwnerId` aun cuando un ID sea globalmente único. No cambiar RLS, grants, credenciales, Supabase Auth ni Storage.

La transacción debe ser corta: solo comprobaciones y escrituras de base de datos, sin red, fotos ni esperas de interfaz. Mantener el aislamiento serializable existente y aplicar la condición de versión/revisión al escribir. Ante un conflicto de serialización/escritura, hacer rollback y devolver un error transitorio utilizable por el cliente, sin recibos de éxito ni confirmaciones parciales de una transacción abortada. Un reintento conserva los IDs y revalida desde un contexto/transacción nuevos; no rebaja el aislamiento ni transforma la intención. Las garantías se probarán sobre PostgreSQL real desechable, no únicamente con SQLite o mocks. PostgreSQL exige contemplar reintentos de transacciones serializables: [documentación oficial](https://www.postgresql.org/docs/current/transaction-iso.html).

### Casos que deben conservar los datos

- Si el alta local perdió frente a otro dispositivo, Deshacer no borra el alta ganadora. Descartar la revisión local del rechazo no rehabilita esa autorización.
- Si otro dispositivo elimina y vuelve a registrar el mismo día, el alta original ya no es la revisión vigente; se rechaza el undo antiguo.
- Si la modificación remota ocurre entre la lectura y la escritura del undo, la condición/transacción la protege. No vence mediante un timestamp posterior.
- Si el uso ya fue deshecho por la misma solicitud, repetir su `OperationId` devuelve el resultado guardado sin otro borrado ni otra revisión. Una solicitud diferente sobre un uso ya eliminado no revive ni borra nada nuevo.
- El paso por medianoche, cambio de zona o lavado posterior no cambia el día original de la solicitud de Deshacer.

## Copia local y modo offline

El alta del conjunto mantiene un único CAS de IndexedDB para todos los usos nuevos y sus operaciones de outbox. Se valida la selección completa antes de proyectar cambios. Reintentos de almacenamiento conservan los IDs; fallos o cancelación no proyectan medio conjunto. Un outfit guardado cambiado/eliminado obliga a reabrirlo antes de confirmar.

La acción conserva únicamente los IDs de operaciones que añadió, además de prenda, fecha y dispositivo. Los usos anteriores no están en ese recibo. Deshacer genera solicitudes UndoWear para esos IDs originales, también mediante un único guardado local. Si el alta sigue pendiente, se mantiene delante de su undo en la cola ordenada; no se cancela suponiendo que nunca se envió. El servidor valida las altas y los undos dentro del flujo idempotente existente.

El decodificador local, bases pendientes, proyección y panel de revisión deben distinguir UndoWear del payload Wear ordinario. Ante rechazo, el pull autoritativo restaura el uso remoto. «Descartar intento» descarta solo esa solicitud; «volver a solicitar» conserva la referencia original y vuelve a pasar la condición del servidor. Ninguna ruta de revisión o reenvío convierte UndoWear en Delete.

Cada uso sigue siendo una entidad sincronizada independiente. Puede aceptarse el undo de unas prendas y rechazarse el de otras modificadas; se debe mostrar ese resultado y conservar las protegidas. La escritura local es conjunta, pero no se promete una entidad ni una decisión remota indivisible de outfit. Un fallo transaccional del push sí revierte todas las escrituras de ese intento.

## Verificación y salida

Pruebas de aceptación, con datos sintéticos:

- Confirmar selección/exclusión; coste por uso; uso individual previo; dos outfits compartiendo prendas; doble clic, recarga y dos pestañas sin duplicación; medianoche.
- Fallo/contención de IndexedDB sin uso parcial; selección obsoleta; bloqueo de controles durante una escritura deliberadamente retrasada y resultado/foco conservados.
- Alta offline → undo offline → recarga → sincronización; respuesta perdida y reintento con los mismos IDs; alta aceptada → undo aceptado; rechazo → descartar revisión → undo antiguo todavía rechazado.
- A tiene alta antigua; B borra/recrea o modifica; A deshace con copia atrasada. Probar también la carrera concurrente real en PostgreSQL con conexiones independientes. Ningún caso debe borrar el uso de B ni afirmar éxito con una transacción abortada.
- Sesión revocada, propietario distinto, identidad/payload inválido, fuente inexistente/rechazada/de otra entidad y servidor antiguo: rechazo sin modificación ni fallback inseguro.
- Pull normalizado compatible con escritorio/cliente anterior; operaciones y fechas anteriores intactas; ninguna modificación de outfit/prenda/foto por registrar uso.
- Suite completa de solución, packaging/JS, navegador publicado, offline, teclado, tamaños 320/390/escritorio y texto 200%; revisión final. No probar carreras escribiendo en la base Supabase o el inventario privados reales.

La candidata previa terminó 748/748 pruebas existentes (305 dominio, 81 API, 10 contratos, 352 web) y sin errores de build, pero no incluye estas garantías: esa evidencia no valida el nuevo protocolo. Los tres Important y el Minor de la revisión previa deben quedar corregidos antes de integrar.

Tras aprobar esta especificación, se redactará el plan y David elegirá su ejecución. Código pendiente y cambios nativos ajenos permanecen intactos. No fusionar ni publicar antes de las verificaciones y autorización de publicación.
