# Estadísticas útiles y accesos rápidos

## Alcance implementado

Rama `codex/statistics-quick-actions`, basada en `de4d669`. El usuario autorizó posteriormente la fusión en `main` y el despliegue web. Este informe registra la verificación previa; el estado de publicación debe comprobarse en GitHub y Vercel.

- «Tu paleta» muestra el gráfico proporcional y oculta su contexto bajo «Ver detalles».
- Categorías combina iconos específicos con barras y recuentos; las categorías adicionales se despliegan.
- Marcas utiliza un anillo con las tres principales y «Otras». El detalle conserva todas las cantidades, incluida «Sin marca». Emblemas locales con iniciales; no se han descargado logos reales ni añadido solicitudes externas.
- Inicio presenta «Tu armario» y «Crear outfit» como widgets antes del tiempo, sin duplicar los accesos al final.
- «Redescubre tu ropa» muestra hasta tres prendas disponibles, ordenadas por usos registrados y antigüedad de último uso. No equivale a afirmar que una prenda sin historial nunca se haya usado.
- «Crear conjunto» abre el creador existente con esa prenda de base, enriquecimiento meteorológico ya existente y «Me lo pongo hoy», sin obligar a guardar. Abrir o consultar no registra usos ni genera operaciones.
- Se conservan las reglas de lavado selectivo existentes y el retorno automático a disponibilidad en la fecha límite. No se modifican inventario real, fotos, credenciales, backend, esquema, dependencias o workflows.
- Skeletons de las pantallas se adaptan a los widgets y gráficos. El arranque estático genérico anterior a la autenticación se conserva.

## Verificación y revisión

Comando final (VSTest/xUnit2, SDK10):

```powershell
dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName!~Published|FullyQualifiedName~PublishedPwaOfflineTests.HomeWidgetsStayAboveWeather|FullyQualifiedName~PublishedPwaOfflineTests.StatisticsRediscoveryOpens|FullyQualifiedName~PublishedPwaOfflineTests.PendingRediscoveryCannotOverlay|FullyQualifiedName~StartupSkeletonKeepsLayoutAndRevealsSavedWardrobe|FullyQualifiedName~HoyMobileShellUsesFloatingFourDestinationNavigation|FullyQualifiedName~UsageCalendar' --logger 'trx;LogFileName=statistics-delivery.trx' --results-directory .superpowers/sdd/2026-10-16-statistics/tests -v quiet
```

Resultado final: **Passed: 564, Failed: 0, Skipped: 0**, salida 0, TRX válido con los 564 casos ejecutados. Incluye todas las pruebas web no publicadas y los recorridos publicados del nuevo flujo, arranque, navegación móvil y calendario. Es una verificación ampliada y focalizada, no la ejecución de todos los recorridos publicados del proyecto ni de la prueba de rendimiento de 1.000 prendas. Persisten los avisos de dependencias previos. `git diff --check` sin errores (solo aviso de normalización LF/CRLF). Sin cambios en backend, persistencia o workflows.

La revisión independiente encontró y se reprodujo una carrera al abrir una ficha durante el cálculo de rediscovery: aparecían dos modales. El guardado de la generación pendiente se invalida ahora al abrir la ficha; la prueba preserva su edición y exige un solo diálogo. La revisión posterior cerró el P2.

La inspección de capturas detectó que se enviaba un literal en lugar del nombre de categoría al componente de iconos. Se reforzó la prueba: exige tres símbolos diferentes para camisa, pantalón y calzado; se observó el fallo (uno en lugar de tres) antes de corregir la asignación.

Otros fallos corregidos: atributo HTML `disabled` literal, mensaje de estado literal y desbordamiento del gráfico de marcas al ampliar texto al 200%. Las expectativas del test de uso se ajustaron al protocolo existente (tres operaciones agrupadas de uso, no una) y al lavado real (camisa sí, chinos y zapatillas no).

| Requisito | Evidencia |
| --- | --- |
| Paleta plegable | `CompactPaletteStartsWithOnlyChartAndExpandsItsContext`, `PaletteSegmentsUseProportionalWidthsAndRevealCountsOnKeyboard` |
| Categorías visuales | `CategoryChartUsesGarmentIconsAndRetainsCounts` |
| Anillo fiel y sin solicitudes de logos | `BrandRingKeepsAllCountsAndUsesLocalFallbackBadges` |
| Widgets antes del tiempo y enlaces directos | `HomeWidgetsStayAboveWeatherAndNavigateDirectly` |
| Prioridad de uso, disponibilidad y no persistencia | `RediscoveryPrioritizesNeverWornThenLeastUsedThenOldest`, `RediscoveryOmitsUnavailableDeletedAccessoriesAndIgnoresDeletedWear`, `RediscoveryReturnsAutomaticallyCleanGarmentAtExactDeadlineWithoutPersisting` |
| Uso sin outfit guardado, offline y lavado existente | `StatisticsRediscoveryOpensEditableLookAndRecordsWearWithoutSavingOffline` |
| Seguridad del borrador concurrente | `PendingRediscoveryCannotOverlayAGarmentEditorOrDiscardItsEdits` |
| 320/390px, texto normal/200%, geometría del skeleton | `MobileStatisticsAndImpactFit320And390AtNormalAndLargeTextAndExpand`, `StatisticsSkeletonMatchesSummaryAndCardGeometry` |

Los TRX y capturas son artefactos locales en `.superpowers/`, no archivos destinados al commit. Los archivos de investigación, plan y revisión de pruebas están en metadatos Git, fuera del contenido versionable.

## Revalidación previa a integración

Repetido el comando anterior con `LogFileName=statistics-premerge.trx`: **Passed: 564, Failed: 0, Skipped: 0**, salida 0. Comprobaciones Node de rutas, preparación de API y salida estática: **9 superadas, 0 fallidas**. No se modifica el workflow de despliegue ni se activa la verificación costosa de Windows.
