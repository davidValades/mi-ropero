# Lavado automático de outfits y Hoy con tiempo diario

Fecha: 2026-10-08. Estado: diseño escrito para revisión; implementación y publicación pendientes.

## Objetivo y decisiones acordadas

Al confirmar «Me lo he puesto hoy», registrar los usos del outfit y retirar las prendas utilizadas de las recomendaciones durante cuatro días. Volverán automáticamente a estar disponibles, incluso si la app no estuvo abierta durante ese intervalo. Permitir adelantar el retorno manualmente y conservar la protección completa de «Deshacer».

En la web, hacer Hoy más visual y minimalista: un resumen pequeño del tiempo del día completo, con detalles bajo demanda, y mayor protagonismo de las fotos y conjuntos. No incorporar funciones nuevas ajenas a estos dos bloques.

## Situación comprobada

Base de producto: main, commit 07df050. `RecordOutfitWearTodayAsync` registra usos con operaciones estables, comprobación de dispositivo/outfit y escritura local atómica. No cambia disponibilidad. `UndoWear` vincula la reversión a la operación original y protege modificaciones posteriores. El estado Laundry actual no tiene vencimiento. Los contratos de sincronización transportan disponibilidad y usos por separado.

El proveedor actual es Open-Meteo. El modelo mezcla temperatura/condición/viento actuales con mínima, máxima y probabilidad de lluvia diarias; aún no contiene franjas horarias. Hay caché de tiempo por dispositivo y selección de zona, independiente del inventario.

## Enfoque seleccionado

Utilizar un bloqueo de lavado con fecha de retorno y procedencia verificable, coordinado con el registro del uso. No emplear un temporizador solo del navegador: no cubriría escritorio ni sincronización. Tampoco enviar uso y cambio de disponibilidad como dos modificaciones genéricas independientes: podrían aplicarse parcialmente y un Deshacer podría sobrescribir cambios ajenos.

Separar una política compartida de disponibilidad efectiva, la aplicación transaccional del uso/lavado y su presentación. El tiempo diario será un bloque independiente que no escribirá en la cola de sincronización del armario.

## 1. Registrar, bloquear y devolver prendas

- La confirmación mantiene la selección de prendas realmente utilizadas. Incluye calzado y abrigo cuando estén seleccionados; no lava prendas excluidas por el usuario.
- Cuatro días significa 96 horas desde la primera confirmación local guardada, con vencimiento UTC y presentación en hora local. Reintentos y reconexiones no reinician el plazo.
- Cada uso nuevo genera un bloqueo identificable ligado a su operación original. Prendas ya registradas ese día no reciben otro uso ni otro bloqueo silencioso.
- Validar todas las prendas antes de guardar. Uso y lavado de las seleccionadas se guardan juntos localmente; el servidor los acepta juntos o rechaza el conjunto sin efectos parciales. Los recibos y reintentos siguen siendo idempotentes.
- Mientras el bloqueo esté vigente, excluir las prendas de Hoy, sugerencias desde una prenda y candidatos del creador de outfits. Los outfits guardados siguen visibles, con indicación de prendas no disponibles; no se eliminan.
- Conservar el contrato de Cambiar: solo variar piezas marcadas, mantener prenda base, piezas protegidas, abrigo vacío y modo Fácil/Tonal/Contraste. No reemplazar automáticamente una pieza protegida en lavado.
- Mostrar «En lavado · disponible [fecha]» y la acción «Disponible de nuevo». La liberación manual no borra el uso ni altera el coste por uso.
- Al vencer el bloqueo, considerarlo finalizado sin exigir que la aplicación siga abierta. La fecha es una regla de disponibilidad, no una afirmación de que la prenda se haya lavado físicamente.
- Los estados manuales Laundry sin fecha, Repair y Retired no vencen. No convertir usos antiguos en lavados al instalar la actualización.

## 2. Deshacer, conflictos y funcionamiento sin internet

Deshacer revierte el uso original y solamente su bloqueo si sigue siendo el vigente y no ha sido sustituido o alterado. Nunca libera un lavado posterior ni revierte cambios manuales, reparaciones, retiradas o eliminaciones. Si existe un cambio posterior, conservarlo y explicar qué no pudo revertirse. Un bloqueo ya vencido o liberado no se recrea ni obliga a restaurar una disponibilidad histórica.

Guardar la intención offline en la misma transacción duradera que el uso y el lavado; el cierre/reinicio no debe perderla. El cliente evalúa vencimientos al abrir, volver a primer plano y antes de consultar candidatos. Usar un reloj inyectable para las pruebas; un cambio de hora no reescribe el vencimiento persistido.

El servidor verifica identidad, propiedad, versión y procedencia. Reconcilia vencimientos en solicitudes autorizadas de sincronización y publica cambios de disponibilidad ordinarios para los demás dispositivos, sin necesitar un trabajo programado permanente. Operaciones concurrentes no pueden aplicar un uso y perder su bloqueo, ni liberar un bloqueo distinto. Un dispositivo que vuelve después del vencimiento conserva la fecha original, no crea otros cuatro días.

Los fallos muestran intención pendiente o conflicto; no anuncian éxito remoto sin recibo. Un cambio de perfil/dispositivo interrumpe la acción sin escribir en el perfil equivocado.

## 3. Compatibilidad web, API y escritorio

Los datos del bloqueo deben ser aditivos y conservarse al leer datos antiguos. La representación sincronizada incluye identificador, operación de origen, inicio y vencimiento; la disponibilidad existente sigue siendo comprensible para clientes anteriores.

Una actualización genérica de metadatos de un cliente antiguo que omita el nuevo bloqueo no puede borrarlo ni liberar una prenda. Las transiciones de lavado temporizado requieren intención explícita, validación de versión y referencia al bloqueo afectado. Ante incompatibilidad, devolver un conflicto comprensible, no interpretar ausencia como eliminación.

Actualizar la evaluación de disponibilidad y las acciones de uso/liberación en escritorio además de web. Mantener sus datos/fotos y el lavado manual preexistente. No rediseñar toda la interfaz nativa en este trabajo.

Añadir una capacidad de protocolo para uso con lavado. Publicar primero la API compatible; los clientes nuevos no enviarán la operación nueva a un servidor antiguo ni la sustituirán por escrituras inseguras. El detalle de contratos y persistencia se concretará en el plan, respetando estas garantías.

## 4. Hoy: resumen diario compacto

El encabezado presenta Hoy y la fecha. Debajo, un bloque compacto de zona, icono diario y mínima/máxima; como máximo, avisos útiles de lluvia, viento o una capa para más tarde. Los outfits recomendados conservan el protagonismo. El resto de accesos y sugerencias de compra quedan en segundo plano.

Al pulsar el bloque, abrir detalles accesibles con Mañana (06:00–12:00), Tarde (12:00–20:00) y Noche (20:00–24:00), temperatura y condiciones previstas. Mostrar «Ahora» solo como dato secundario. Incluir ahí cambiar zona, actualizar y estado de ubicación/caché. Antes de activar ubicación, mantener el consentimiento explícito; no solicitarla automáticamente.

Solicitar condición diaria, extremos térmicos, lluvia y viento diarios, además de datos horarios reales para las franjas. Según la documentación de Open-Meteo, el código diario representa la condición más severa, no necesariamente la predominante: no describirlo como lluvia continua. La probabilidad máxima de lluvia tampoco representa la duración de la lluvia.

Agrupar por la zona horaria y fecha del pronóstico, manejando cambios de horario y horas ausentes sin asumir 24 posiciones fijas. Si faltan datos horarios, mostrar solamente el resumen diario disponible; nunca inventar franjas. Preservar la lectura de cachés anteriores: los nuevos datos opcionales no invalidan ni sobrescriben un pronóstico antiguo al iniciar.

La recomendación térmica considera el día y las horas restantes; una mínima de madrugada ya pasada no fuerza abrigo pesado durante una tarde cálida. Si se espera enfriamiento posterior, sugerir una capa opcional. Mantener los filtros cromáticos y de estilo. Con datos ausentes o de otro día, no afirmar recomendaciones basadas en tiempo actual; identificar claramente pronósticos guardados o desactualizados.

Referencia del proveedor: https://open-meteo.com/en/docs

## 5. Verificación y entrega

Pruebas obligatorias con reloj controlado y datos sintéticos:

- Uso de outfit: selección parcial, duplicados del mismo día, todas las categorías, atomicidad local/remota, repetición tras reinicio y sincronización.
- Vencimiento: antes/en el límite/después de 96 horas, app cerrada, offline, reconexión tardía, zona horaria y cambios de fecha.
- Deshacer: bloqueo propio, posterior, liberado, vencido, estado manual, prenda borrada, conflicto y cambio de identidad. Conservar las regresiones de protección completa existentes.
- Compatibilidad: datos sin bloqueo, clientes que omiten campos nuevos, API antigua, recibos duplicados y dos dispositivos concurrentes. Probar transacciones en PostgreSQL local o de pruebas, nunca en la base personal de producción.
- Recomendaciones: ninguna prenda bloqueada, restauración automática tras vencimiento y conservación de las piezas/mode protegidos en Cambiar.
- Tiempo: día completo frente a momento actual, franjas con datos incompletos, husos horarios y horario de verano, caché antigua, sin ubicación, permisos denegados y proveedor caído.
- UI móvil/escritorio web: bloque compacto, detalle accesible, avisos breves y fotos dominantes; funcionamiento offline sin perder cambios pendientes.

Preparar implementación aislada sin modificar cambios ajenos del worktree anterior. No alterar fotos, credenciales, permisos ni inventario real para probar. Revisar contratos/migraciones antes de entregar. Integración y publicación requieren su etapa de verificación y autorización; escribir esta especificación no despliega nada.

## Criterios de aceptación

Confirmar un outfit produce sus usos y cuatro días de indisponibilidad, sin efectos parciales; las prendas vuelven automáticamente y Deshacer no afecta modificaciones posteriores. Web y escritorio acuerdan el mismo estado al sincronizar. Hoy resume el día en poco espacio y muestra las franjas solo al pedir detalle, usando datos reales y fallos honestos.
