# Continuación: conservar estadísticas validadas

Este avance se desarrolla **después** de fusionar/subir `2ea4125` a `main`. Cambios posteriores locales en `codex/desktop-modernization`; no se presentan como ya publicados ni instalados.

## Alcance

Se conserva una sola vista de estadísticas por ventana. Si la fuente y la huella del catálogo/historial coinciden, volver a abrirla mantiene los desplegables y el scroll sin reconstruir sus controles. Si cambia la información de una prenda o sus usos se crea una vista actualizada. Los eventos se conectan una vez por instancia, no en cada reapertura.

No se retienen objetos de edición compartidos ni se escribe en inventario/cola al navegar. La comprobación todavía lee los datos actuales: **no es la sesión de lectura compartida final**, ni mueve todas las lecturas al trabajador, ni demuestra por sí sola una navegación menor de 200 ms. No se modifica ninguna regla de recomendaciones, lavado o sincronización.

## Requirement coverage

| Requirement | Evidence |
|---|---|
| Reutilizar vista, despliegue y scroll | `StatisticsReopeningKeepsTheValidatedViewDisclosureAndScroll`; falló antes del cambio y pasó después |
| Actualizar cifras al editar una prenda | `StatisticsReopeningRefreshesChangedGarmentMetadata`, precio literal 20 € |
| Invalidar únicamente por historial aunque no cambien las prendas | `StatisticsReopeningRefreshesChangedWearHistory`, `StatisticsHistoryFixtureChangesOnlyWearHistoryNotGarmentMetadata` |
| No añadir cambios por navegar | `ReviewedNavigationDoesNotQueueAnInventoryChange` |

Los escenarios dirigidos `--integration-review-check statistics-reuse` y `statistics-freshness` terminaron con salida 0. La primera fixture del segundo uso intentaba registrar de nuevo una camisa aún en lavado y fue rechazada correctamente. Se detuvo la ejecución general iniciada con esa fixture; se sustituyó la preparación por un zapato disponible y se comprobó que el catálogo serializado permanecía idéntico. No se relajó la política de disponibilidad. Se conservan el registro interrumpido y la ejecución final por separado.

Registros: `statistics-reuse-red.log`, `statistics-reuse-green.log`, `statistics-freshness-green.log` y `statistics-retention-final-gate.log`, bajo `artifacts/desktop-gallery-preview/`.

Revisión independiente de esta continuación: sin hallazgos críticos, importantes ni menores. Comprobó el propietario exacto del store, cobertura de precios/historial en la huella y alta de eventos solo al crear la vista. No ejecutó pruebas. Se dejan explícitos sus límites: foco/scroll en ventana activa y medidas de recursos requieren comprobación nativa adicional; la prueba local comprueba scroll/control real, no todos los entornos físicos. La sesión global, todas las lecturas fuera del hilo UI y el resto del roadmap siguen pendientes.

El gate completo ampliado terminó con salida **0** y **26 bloques PASS**, incluidos reutilización/frescura de estadísticas, navegación, editor y sincronización. Resultado final literal: `PASS: Desktop release gate completed offline-safe visual, photo, navigation and sync checks.` No se afirma una mejora temporal numérica ni se atribuyen a esta continuación medidas del paquete anterior. La instalación y el acceso directo no se han cambiado.
