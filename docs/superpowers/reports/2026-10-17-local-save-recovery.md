# Guardado local y edición móvil

## Alcance prioritario

Corregir el aviso «Hay otro cambio en curso» que impide guardar fichas y outfits desde una caché antigua. Evitar el zoom de enfoque al completar campos en el móvil sin desactivar el zoom del usuario. Las simplificaciones de interfaz aprobadas se mantienen como siguiente bloque, no se presentan como terminadas aquí.

## Causa reproducida y solución

La lectura C# materializa campos opcionales que algunas fichas antiguas no almacenaban. La comparación atómica JavaScript trataba la ausencia de esos campos y sus valores por defecto como estados distintos. Los cinco reintentos fallaban aunque no hubiera una escritura concurrente.

- Se equiparan únicamente ausencia/null para los campos opcionales de marca y origen de foto, y ausencia/cero para el protocolo de selección de marca.
- Se conservan los valores reales; un cambio concurrente de marca, protocolo, hash, tamaño o tipo de foto sigue rechazando el snapshot obsoleto.
- El DTO conserva `PendingUndoLaundry` al guardar y al volver a leer. Es evidencia auxiliar para planificar revisiones, no autoridad para deshacer usos.
- Los controles móviles/táctiles usan al menos 16px y respetan el tamaño de texto ampliado. El viewport no desactiva el zoom.
- No se vacía IndexedDB, no se reinicia el cursor, no se eliminan pendientes y no se cambia el inventario de producción.

## Evidencia

| Requirement | Evidence |
| --- | --- |
| Guardar ficha antigua y sincronizar conservando pendientes | `LegacyOptionalFieldsAllowMetadataSaveWithoutDroppingPendingChanges`, casos marca y metadatos de foto; fallo original reproducido antes del arreglo. |
| Crear outfit desde una caché antigua sin conexión | `LegacyBrandCacheCanCreateOutfitOffline`; fallo original reproducido antes del arreglo. |
| Mantener la protección frente a cambios simultáneos reales | `OptionalDefaultsDoNotHideRealConcurrentChanges`, cinco variantes; más los casos existentes de snapshot obsoleto y cambio de catálogo de marcas. |
| Conservar evidencia auxiliar del lavado al recargar | `PendingUndoLaundrySurvivesRealStoreSerializationAndReload`; antes del arreglo la colección se perdía. |
| Campos legibles y zoom del usuario permitido | `MobileEditingFieldsStayReadableWithoutDisablingUserZoom`, WebKit táctil, texto normal y ampliado, incluida la confirmación real del guardado. |

Última repetición específica: Passed: 17, Failed: 0, Skipped: 0 (`local-save-final.trx`, XML validado), tras añadir la comprobación del payload pendiente intacto y el guardado real en WebKit. Pruebas Node de rutas, compatibilidad y diagnóstico: 14 correctas, 0 fallos.

Proyecto Web completo: 762 ejecutadas, 761 correctas, 1 fallo, 0 omitidas (`local-save-full-suite.trx`). El fallo es `PublishedThousandGarmentCoatSearchRemainsResponsive`: máximo de diez variaciones con 1.000 prendas, 569,1ms frente al límite de 500ms.

El mismo caso se ejecutó por separado sobre `main` sin esta corrección, commit `928fae4749f753b82967395430a44e61b9d2608a`: también falla, 566,8ms (`baseline-performance.trx`). Por tanto el fallo de rendimiento ya existe en la versión anterior; no se rebajó el límite ni se omitió la prueba. La batería completa no se declara verde.

Repetición aislada en la copia corregida: 588,9ms (`current-performance.trx`). Una comparación de una ejecución por versión demuestra que ambas incumplen el límite, pero no permite afirmar equivalencia de rendimiento ni atribuir la diferencia a una causa concreta.

Los informes TRX y notas internas están fuera del contenido a publicar. La revisión independiente de Euclid no identificó P1/P2 en el arreglo prioritario. Las advertencias NU1903 sobre WebAssembly.Server 10.0.12 son previas y requieren mantenimiento separado; no se han ocultado ni actualizado dependencias dentro de este arreglo.

## Pendiente

El 17 de octubre el usuario autorizó fusionar y publicar esta corrección prioritaria, informado del fallo previo de rendimiento indicado arriba. Se mantiene esa excepción documentada; no se presenta la batería general como verde. La publicación solo incluye este arreglo y sus pruebas, no las simplificaciones posteriores.

Confirmar guardado con la caché real del iPhone tras una publicación autorizada. No borrar datos del sitio como solución. El arreglo no necesita cambiar credenciales, Render ni Supabase.

Después: controles claros de elegir/variar prendas, formulario de guardado opcional, estadísticas sin duplicados, aviso de sincronización accionable, inicio más simple y contexto de navegación del armario conservado. Las reacciones reversibles a recomendaciones necesitan respetar las capacidades del servidor; no deben volver a bloquear la cola por activar un protocolo no disponible.
