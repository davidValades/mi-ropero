# Escritorio: Hoy, outfits y Ajustes

Avance del plan aprobado en `wardrobe-desktop-modernization`. La versión instalada y sus accesos directos no se han sustituido. No hay commit, fusión, push ni despliegue web.

## Cambios

- Hoy conserva vista, scroll y tarjetas. Antes de reutilizar propuestas valida perfil, día, ocasión, clima y huella del catálogo. Las lecturas y el cálculo se hacen fuera del hilo UI.
- La lectura local precede a la consulta opcional del tiempo. Una previsión manual aún válida puede seguir usándose mientras se actualiza; la ubicación automática no conserva confianza entre visitas.
- Ideas en hasta tres columnas. Calidad, lavandería y fotos consumen el snapshot validado sin consultar SQLite por cada tarjeta.
- Mis outfits muestra composiciones compactas y búsqueda por nombre. Nombre y acciones caben en el primer viewport comprobado de 1180 × 760. La distribución del compositor lado a lado sigue pendiente.
- Ajustes es un destino con Apariencia, Preferencias, Sincronización y Datos. Los pendientes muestran elemento, acción, cantidad y fotos existentes. Se presentan los 30 elementos recientes sin modificar ni coalescer el diario real.
- Se conservan calendario, uso, lavado selectivo y protecciones. No cambia el algoritmo de combinación.

## Requirement coverage

| Requirement | Evidence |
|---|---|
| Reutilización válida de Hoy | `TodayResumeReusesValidatedIdeasWithoutRecomposition`, `TodayResumeRebuildsAfterHiddenCatalogEdit`, `TodayResumeInvalidatesChangedOccasion`, `TodayNavigationRetainsTheViewAcrossWardrobeVisits` |
| Rechazar entrada abandonada | `SupersededTodayEntryCannotRevealTheCurrentVisitsUnvalidatedCards`, `CurrentTodayEntryPublishesAfterItsOwnValidation` |
| Ideas locales con HTTP pendiente | `TodayLocalIdeasRemainUsableWhileWeatherIsStillPending`, respuesta sintética sin resolver |
| Cuadrícula, acciones visibles y búsqueda | `TodayIdeasShareAVisualRowAtDesktopWidth`, `SavedOutfitsFormAGridInsteadOfFullWidthRows`, `SavedOutfitWearActionFitsInTheFirstDesktopViewport`, `OutfitSearchFiltersTheVisibleCardsWithoutChangingSavedData`, `OutfitSearchRestoresAllCards` |
| Ajustes y pendientes reconocibles | `SettingsKeepSidebarNavigationAvailable`, `SettingsGroupAppearancePreferencesSyncAndData`, `SettingsDescribeTheActualPendingGarmentInsteadOfOnlyACount`, `SettingsPendingGarmentLoadsItsActualThumbnail` |
| Retorno de overlays | `SettingsReturnFromStatisticsRestoresTheUnderlyingPage`, `SettingsReturnFromMaintenanceRestoresTheUnderlyingPage` |
| Uso, lavado, expiración y borradores | `UseDuringProposalCalculationQueuesOneLatestCatalogRefresh`, `DirectUseRefreshesSelectedRowTodayLaundryAndSafeUndo`, `ExpiryAt96HoursRefreshesAvailabilityOnActivation`, `SavedOutfitUseRefreshesMainAndPreventsDuplicateClick`, `MainForegroundTicksGateRealTodayRefreshObserveFailureAndPreserveEditor` |

Las regresiones de entrada y retorno fallaron antes de las correcciones. La suite adicional de usos empezó con ocho fallos: se separaron expectativas antiguas del defecto real de acceso al calendario. Se actualizaron esperas asíncronas, dispatcher de la fixture, tamaños de miniatura y la expectativa obsoleta de lavar calzado; se conservan afirmaciones de protección, conteos y fechas. Repetición independiente: **Passed: 18, Failed: 0, Skipped: 0**, salida 0, `artifacts/desktop-gallery-preview/wear-insights-phase3-verified.log`.

## Revisión y límites

Tres hallazgos importantes corregidos con RED/GREEN: fondo vacío desde Ajustes, finalización de una entrada antigua y dependencia de red al volver a Hoy. Sin segunda revisión de esas mismas correcciones.

Menor aplazado: un outfit eliminado puede aparecer en pendientes con identificador en vez de nombre/fotos; falta recuperar la presentación del payload ya encolado sin modificarlo.

Siguen pendientes retención de las otras rutas, compositor lado a lado, sesión compartida de todas las lecturas, validación DPI nativa y aceptación/instalación final. `ScaleTransform` comprueba tamaño lógico, no DPI de Windows. La revisión anterior de galería/cache permanece separada. Algoritmo y política de uso no se han reabierto.

## Paquete

Paquete local `artifacts/desktop-daily-release-2026-10-21`, `Wardrobe.App.dll` SHA256 `BF35FD3203AD0A4A7A5DE849FCF9FC87DF308A6F7D1CD3A7907088F6157852BF`, base Git `f16d485` y cambios locales sin commit. No se atribuye el binario solamente al commit base.

El gate ampliado terminó con salida 0 y **20 bloques PASS**, incluido uso/calendario/estadísticas. Registro: `artifacts/desktop-gallery-preview/release-gate-daily-verified.log`. Comando: `Wardrobe.App.Smoke.exe <repositorio-real> --desktop-release-gate`. Build Release: 0 errores; siguen avisos conocidos de dependencias ImageSharp y nulabilidad, no ocultados por este trabajo.

Diez reaperturas con caché caliente, copia desechable del catálogo/fotos y configuración de API de sincronización deshabilitada: ventana mediana **572 ms**, peor **617 ms**; working set tras navegar mediana **200,75 MiB**, peor **218,9 MiB**. Registro `baseline-daily-verified.json`. La herramienta también copia las preferencias de foto principal cuando existen. Una primera muestra diagnóstica de tres aperturas, conservada aparte en `baseline-daily-initial.json`, tuvo un peor caso de 1117 ms; no se oculta ni se llama arranque frío real.

Treinta recorridos en el mismo proceso: 244,7 MiB en el primero, 299,2 en el décimo, 322,6 en el vigésimo y 333,9 en el trigésimo; tras tres segundos, 336,3 MiB / 229 MiB privados. Registro `navigation-daily-verified.json`.

La comprobación ampliada de **60 recorridos**, en otro proceso del mismo paquete y la misma copia de datos, dio 193,9 MiB en el primero, 291,4 en el vigésimo, 314 en el cuadragésimo y 290 en el sexagésimo. Los últimos veinte oscilaron entre **283,1 y 317,3 MiB**; tras tres segundos, **296,9 MiB / 206,4 MiB privados**. No se observa crecimiento continuo en esta muestra. No se oculta la muestra más alta de treinta recorridos ni se afirma un límite absoluto de memoria. Registro `navigation-daily-60-verified.json`.

UI Automation/input-idle no mide el primer frame completo ni el tiempo hasta terminar las propuestas. No se han medido cinco arranques fríos reales ni DPI nativo. El entorno dejó la ventana en 1024 × 718 píxeles físicos en la prueba de treinta recorridos y 1044 × 788 en la de sesenta; por ello no se usa su diferencia de memoria como una comparación estricta con viewport idéntico. Las capturas forzadas a anchos lógicos son otra comprobación.

Capturas nativas con fotos reales: `artifacts/desktop-gallery-preview/today-native-verified.png`, `outfits-native-verified.png`, `settings-native-verified.png` y `settings-pending-native-verified.png`. La copia del catálogo tiene cero operaciones pendientes; la miniatura de un pendiente real se comprueba por separado en la fixture sintética de navegación.
