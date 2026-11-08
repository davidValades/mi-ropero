# Verificación del superlike de Descubrir

Petición aprobada: estrella azul y pulsación de 320 ms + arrastre superior de 80 px; peso doble antes del suavizado, deshacer, sincronizar, fusionar y publicar. Implementación nativa en la copia aislada existente.

## Ejecución final

| TRX local | Resultado |
| --- | --- |
| superlike-web-final.trx | 704 correctas, 0 fallos, 0 omitidas |
| superlike-api-final.trx | 248 correctas, 0 fallos, 0 omitidas |
| superlike-review-domain.trx | 47 correctas, 0 fallos, 0 omitidas |
| superlike-postgres.trx | 4 correctas, 0 fallos, 0 omitidas |

La pasada Web incluye todos los casos no Published y todos los flujos Published de Descubrir/Superlike. API completa; dominio focalizado en perfil, recomendaciones, rotación, persistencia y sincronización de preferencias. PostgreSQL se ejecutó en un clúster nativo temporal nuevo, solo loopback, con contraseña aleatoria; quedó detenido. No se usó Supabase ni se modificó inventario real. El escritorio compila Release con 0 errores y 0 advertencias; esta publicación no sustituye la instalación local.

## Requisitos y evidencias

| Requisito | Evidencia |
| --- | --- |
| Peso doble previo al suavizado, 65/25/10 | PairContributionDoublesBeforeSmoothingRatherThanAfterIt; ItemAndFeatureNumeratorsDoubleWithUnchangedSupportAnd652510Weights |
| Un superlike no equivale a tres conjuntos independientes | StrongVotesAndDuplicateRowsCannotReachThreeIndependentLooks |
| Prioridad exacta, compatibilidad y clima | ExactStrongLikeDominatesNormalLikeEvenWithGreaterInferredAffinityAndRecentWear; StrongLikeCannotOverrideCompatibilityOrLaundry; WeatherAdjustmentPrecedesExactStrongLike |
| Canonical compatible, validación y replay | SuperLikeRoundTripsReplaysAndKeepsLegacyLikeValue; SuperLikeRejectsStrengthOnDislikeOrTombstone; SuperLikeRequiresDeclaredStrengthProtocolAndConditionalProtocol |
| Deshacer restaura valor e intensidad sin pisar otro voto | SuperLikeConditionalUndoRestoresNormalLikeAndProtectsWinner; SuperLikePersistsAcrossConnectionsAndStaleUndoCannotReplaceWinner; SuperLikeUpgradeUndoAndDuplicateRetainSingleEvidenceAndPriorStrength |
| Persistencia real y capacidades por identidad | SuperLikeSerializedStorePreservesCapabilityAndIntensity; SuperLikeCannotQueueWithoutCapabilityOrForAnotherDevice |
| API antigua retiene la cadena y sincroniza otros cambios | SuperLikeOldApiHoldsWholeIntensityChainAndSyncsOtherChanges |
| Botón, teclado, offline y deshacer | SuperLikeButtonAndKeyboardSaveIntensityAndUndo (ambos casos) |
| Mantener y subir, movimiento reducido | SuperLikeHeldUpGestureSavesOnceAndRespectsReducedMotion (ambos casos) |
| Scroll vertical normal y cancelar sin voto | SuperLikeQuickVerticalScrollAndCancelledHoldNeverVote |
| CAS nativo no sobrescribe capacidad nueva | SuperLikeNativeCasRejectsStaleCapabilityWriter |
| Actualizar caché antigua recupera intensidad de la misma versión | SuperLikeUpgradeRefetchesEqualVersionCanonicalIntensityOnce; SuperLikeDesktopCacheRefetchesIntensityOnceAfterLegacyBootstrap |
| Refrescar no pierde operaciones pendientes | SuperLikeCatalogRefreshPreservesPendingReaction |
| Fallo de migración bloquea edición hasta recuperar intensidad | SuperLikeFailedMigrationRefreshBlocksEditsUntilRetried |
| SQLite conserva intensidad y rechaza combinaciones inválidas | SuperLikeCatalogRetainsIntensityAcrossSqliteReopenAndRejectsInvalidStrength |

Los flujos antiguos de salida lateral, cancelación, error al guardar, llegada de fotos y cambio de identidad también pasaron. Se corrigió una expectativa antigua de cuatro enlaces de navegación: ahora exige cinco y Descubrir en el centro.

## Revisión independiente y límites

El trabajador del perfil implementó y verificó su ámbito; otro revisor independiente inspeccionó la integración. Se resolvieron tres hallazgos: recuperar intensidad perdida por clientes anteriores, incluir capacidades nuevas en la comparación nativa de IndexedDB, y bloquear valoraciones si falla el refresco inicial de intensidad. Cada corrección tiene regresión que falló antes del arreglo. Última revisión: sin bloqueos P1/P2.

Pruebas táctiles reales de Chromium mediante CDP, viewport 390x844, con fixtures locales. No prueban Safari ni iPhone físico. Persiste una advertencia NU1903 previa del paquete WebAssembly.Server 10.0.13; no se modificaron paquetes ni workflows. No se añadieron credenciales o servicios.

La entrega pública se acredita separadamente en artifacts/discover/superlike-release.json, comprobando main, Vercel READY, los módulos JavaScript públicos y /health con superLikeProtocol=1. Los artefactos están excluidos de Git.
