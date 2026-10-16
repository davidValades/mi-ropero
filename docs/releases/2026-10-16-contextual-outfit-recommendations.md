# Recomendaciones contextuales — 16 de octubre de 2026

Entrega incremental autorizada por el usuario después de comunicar los avances, el trabajo pendiente y la limitación de rendimiento. No completa todo el plan de preferencias y edición de atributos.

## Incluido

- Evaluación de combinaciones completas con color, estilo y calzado; preferencia por el estilo coherente antes de gustos e historial.
- Variación por identidades reales de conjuntos, conservando el modo cromático, las prendas fijadas y las capas opcionales vacías. Reinicio explícito al agotar las alternativas conocidas.
- Creación, ficha de prenda y enriquecimiento meteorológico asíncronos con presupuesto de trabajo, cancelación y comprobación de que la selección y el catálogo siguen vigentes.
- «Ideas para hoy» más diversas, priorizando pantalón y calzado, sin contar un cambio de abrigo como un conjunto nuevo.
- Previsión revalidada al utilizarla, incluyendo capas para una tarde/noche más fría. Una búsqueda incompleta no se presenta como ausencia de combinaciones.
- Caché transitoria de candidatos invalidada por cambios relevantes, sin registrar usos ficticios ni guardar outfits automáticamente.
- Protección del registro de uso durante las búsquedas y recuperación del foco del botón para navegación con teclado.

## Límite de rendimiento conocido

La prueba de 1.000 prendas completó las variaciones, pero su p95 fue **983,3 ms** frente al objetivo de **500 ms**. Esa prueba sigue fallando: no se ha rebajado ni desactivado su umbral en el repositorio. Se publica esta mejora incremental con la limitación comunicada; la optimización posterior requiere medir el coste de snapshots, claves, clonación y renderizado.

La verificación de entrega separa expresamente esta excepción del resto de pruebas. No debe describirse como una batería completa sin fallos ni como el cierre del objetivo de rendimiento.

## Compatibilidad y alcance

- No hay migraciones nuevas, cambios de esquema ni modificaciones del inventario o las fotografías del usuario.
- No se activa `recommendationProtocol` ni se habilitan todavía los controles nuevos de reacción. Permanecen pendientes las preferencias visuales, los atributos opcionales y la integración completa de las explicaciones compartidas.
- No se modifican workflows ni se lanza la verificación costosa de Windows. El despliegue utiliza el pipeline existente de `main`.
- Los cambios de escritorio quedan en el código fuente; esta publicación web no sustituye la instalación local.
- Persisten los avisos de dependencias ya documentados en la entrega de la base técnica.

## Verificación

Los comandos, resultados y límites de la implementación inicial figuran en [el informe de trabajo](../superpowers/reports/2026-10-16-recommendation-algorithm-checkpoint.md). La revisión final de entrega añadió regresiones para la afinidad de estilo en «Hoy», las capas meteorológicas asíncronas y el foco del botón de variación.

La batería web final terminó inicialmente con 735 pruebas superadas y 5 fallidas (740 en total, excluyendo únicamente la prueba de rendimiento ya comunicada). La investigación contrastada con revisión independiente encontró tres comprobaciones inmediatas que no esperaban al editor asíncrono, una expectativa antigua de repetición automática y una prueba de cierre cuyo borrador ya no tenía cambios reales.

Se repararon solo esas pruebas: se conserva la cantidad exacta de vistas previas mediante espera eventual; la rotación comprueba agotamiento estable, reinicio explícito y nueva alternativa; la prueba de teclado introduce un nombre sin guardar, verifica que deshacer lo conserva y mantiene la protección de cierre. No se cambió código de producto tras esa batería. La repetición enfocada terminó con **Passed: 5, Failed: 0, Skipped: 0**, con TRX válido y revisión independiente sin hallazgos. Son dos ejecuciones, no una nueva batería completa de 740 pruebas.

Evidencia local: `release-algorithm-web-final.trx` y `release-readiness-repair.trx`. Comando de reparación:

```powershell
dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~SharedEditorPreservesBaseAndMarksManualSelection|FullyQualifiedName~GarmentModalCreatesContextualOutfitsOfflineWithoutReplacingThePageDraft|FullyQualifiedName~PublishedPwaShowsCachedArmarioAndQueuesOutfitWhenOffline|FullyQualifiedName~OfflineChangeButtonCyclesFiveWhiteTopsAndPreservesUnmarkedPieces|FullyQualifiedName~KeyboardUndoReturnsFocusAndEscapeStillReachesModalGuard' --logger 'trx;LogFileName=release-readiness-repair.trx' --results-directory .superpowers/sdd/2026-10-15-outfit-recommendation-quality/tests -v quiet
```

Dominio: 543/0; API: 199/0; contratos: 37/0; comprobaciones Node del despliegue: 9/0. Compilación Release de escritorio sin errores, sin sustituir la instalación. La autorización de fusión y despliegue fue reiterada tras informar de los resultados. No confirmar publicación hasta comprobar después el SHA remoto, el despliegue y el alias de producción.
