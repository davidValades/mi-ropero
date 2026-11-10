# Aprendizaje equilibrado de outfits

Estado: implementación y revisión independiente terminadas el 10 de noviembre de 2026. Verificado localmente en `codex/adaptive-outfit-learning`; commit, integración en main y publicación autorizados por el usuario. Este informe recoge la verificación previa al despliegue; su resultado se comprueba después en el workflow de producción y los archivos públicos.

## Resultado

El creador, Hoy, la previsión de cuatro días y Descubrir comparten señales de conjuntos realmente utilizados y reacciones explícitas. Un uso aporta 0,25 por fecha distinta, hasta 0,75; un like aporta 1 y un superlike 2 antes del suavizado. Son pesos iniciales acotados, no porcentajes de precisión personal.

Se distinguen relaciones entre partes: color, estilo, corte y estampado conocidos. Los datos ausentes no se rellenan para aprender. Cambiar únicamente el abrigo, repetir una fecha o valorar un conjunto que ya se usó no multiplica el apoyo independiente del núcleo.

Hoy procura combinar familiaridad, variación y novedad cuando existen candidatos suficientes del mismo nivel de clima y coherencia. Descubrir reparte su presupuesto entre anclas productivas y conserva sus orígenes de conjuntos usados, guardados y generados. El creador conserva modos cromáticos, selección y bloqueos. La afinidad no modifica la nota de coherencia.

## Datos y seguridad de las señales

- Las consultas no registran usos, votos, lavados ni outfits. Los usos virtuales de la previsión solo afectan a la rotación.
- Las prendas disponibles para aprender se separan del conjunto de candidatas disponibles para vestir. Una prenda histórica puede explicar un gusto sin convertirse en propuesta disponible.
- Los usos individuales no se agrupan para formar un outfit; los registros de una sola prenda se excluyen del adaptador de aprendizaje implícito. Los votos explícitos antiguos sobre una sola prenda siguen admitidos.
- La web conserva referencias locales de operaciones originales por integrante, separadas del manifiesto del grupo. Deshacer y volver a usar una pieza el mismo día no reactiva la evidencia del conjunto anterior.
- Las referencias de integrantes reutilizados se capturan en la escritura atómica de la confirmación real. Si falta una captura en la caché, su recuperación conserva el calendario y solo recupera referencias demostrables del grupo; no asigna fuentes actuales a integrantes antiguos.
- Esas referencias son metadatos derivados locales opcionales. Se conservan en la serialización y comparación de IndexedDB; no añaden entidades ni contratos a la API.
- Un conjunto canónico remoto no necesita reconstruirse a partir de usos individuales. Cuando los datos locales antiguos han perdido la causalidad, se conserva el historial y se evita atribuirle una preferencia dudosa.
- El escritorio lee el historial relevante mediante tres consultas de columnas concretas, sin deserializar sobres de sincronización por cada look. No se cambia la instalación en esta entrega.

## Evidencia por comportamiento

| Requirement | Evidence |
|---|---|
| Uso real más débil que like, repetición acotada y rechazo prioritario | `ActualWearLearnsWithoutBecomingAnExplicitLike`, `RepeatedDatesDeduplicateSaturateAndRemainWeakerThanALike`, `ExplicitDislikeOverridesWearWithoutBlamingThePieces` |
| Apoyo independiente y relaciones por partes | `CoatOnlyVariantsCannotCreateIndependentCoreSupport`, `WearAndLikeOfTheSameCoreDoNotDoubleCountSupport`, `PositionalColorPatternsTransferWithoutTreatingReversedRolesAsTheSame`, `RoleAttributesTransferWhenKnownWithoutInventingMissingMetadata` |
| Creador actualizado sin perder bloqueos o usar candidatas históricas | `NewConfirmedWearAndItsRemovalInvalidateCachedAlternatives`, `ContextRefreshDuringYieldedSearchCannotPublishOrCacheTheOldResult`, `LearningCatalogRetainsUnavailableEvidenceWithoutMakingThosePiecesCandidates` |
| Explicaciones factuales sin cambiar la coherencia | `PersonalSignalsChangeExplanationButKeepTheSameOutfitQuality` |
| Variedad compatible en Hoy y generación productiva en Descubrir | `EqualTierIdeasIncludeAKnownLookAVariationAndANewCore`, `NoveltyNeverFillsEmptyPlacesByLoweringWeatherOrQuality`, `APoolOfOneHundredCompatibleTopsProducesCardsAndCanAdvanceToUnseenAnchors` |
| Deshacer, reusar y conservar procedencia original | `AcceptedWholeLookDoesNotRelearnAfterPartialUndoAndIndividualSameDayRewear`, `PendingWholeLookWithInvalidatedOriginalSourceDoesNotLearnFromReplacementWear`, `CanonicalAcceptanceRetainsOriginalLocalManifestAcrossSerialization` |
| Recuperación de caché sin inventar referencias y CAS contra escrituras antiguas | `MissingPendingCompanionCannotRebindReusedMemberToItsLaterIndividualWear`, `BrowserCasIncludesEveryLookAndProvenanceFieldAndAcceptsLegacyDefaults` |
| Historial nativo en bloque y capturas con integrantes remotos | `RecommendationSnapshotUsesBoundedSqlReadsAsLookHistoryGrows`, `RecommendationSnapshotReadsSourceFlagsWithoutSerializedWearEnvelopes`, `ConfirmedWholeLookCanReuseAnActiveRemoteOrLegacyMemberWithoutInventingSources` |
| Presupuesto real, cancelación e inicio con armarios grandes | `IncompatibleFixedAnchorStillChargesItsPreparationToTheSharedBudget`, `CancellationAtARealSearchYieldStopsWithoutReturningCardsOrChangingTheCatalog`, `LargeWardrobeCompletesInitialCoatOutfitWithinProductionSearchBudget` |
| Flujo real de navegador y rendimiento con aprendizaje | `ConfirmedLookLearningReachesTodayCreatorAndDiscoverWithoutWritingVotes`, `PublishedThousandGarmentCoatSearchRemainsResponsive` |

## Verificación final

- Dominio completo: 597 pruebas correctas, 0 fallos (`domain-delivery.trx`).
- Suite web afectada: 351 correctas, 0 fallos (`web-delivery-causal-final.trx`). Incluye adaptadores, Hoy, cuatro días, Descubrir, editor, usos, deshacer, almacenamiento y CAS.
- Navegador con publicación local: 8 correctas, 0 fallos (`browser-delivery-causal-final.trx`). Incluye aprendizaje en Chromium y WebKit, votar y deshacer offline, uso sin guardar, recarga, respuestas de sincronización perdidas y calendario de cuatro días.
- Compilación WPF Release final correcta, 0 advertencias y 0 errores. La web y la API de prueba se publicaron localmente para los flujos anteriores; no se desplegó producción.
- Medición Chromium WASM, 1.000 prendas y abrigo fijado, 10 cambios conjuntos tras calentamiento: p95 95,5 ms sin historial y 105,0 ms con 50 conjuntos realmente usados de prueba. Límite conservado: 500 ms. Estas cifras no miden el primer arranque, red móvil ni precisión personal.
- La prueba de cancelación falla al sustituir temporalmente el token por `CancellationToken.None`; el código correcto se restauró y la prueba pasa.
- Revisión independiente por tarea cerrada sin bloqueos pendientes. Los casos detectados tuvieron pruebas fallidas antes de sus correcciones, incluidos apoyo por abrigos, presupuestos, procedencia original, SQL repetido y recuperación de caché incompleta.
- `git diff --check` correcto. No se modifican workflows, API ni gestos de Descubrir. No hay migraciones de servidor ni nuevas credenciales.

Los informes TRX y el registro interno están en `artifacts/adaptive-learning/`, fuera de control de versiones. Las verificaciones usan datos sintéticos y no acceden al inventario de producción. Chromium y WebKit locales no equivalen a una validación física en iPhone. No se ha medido aún una mejora de precisión con elecciones reales del usuario.
