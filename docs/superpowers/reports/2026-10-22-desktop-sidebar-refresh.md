# Escritorio: lateral integrado y cabecera adaptable

## Alcance y entrega

Rediseño acotado aprobado en la conversación: lateral integrado en la ventana, marca arriba, selección suave y consistente en Hoy / Armario / Mis outfits / Estadísticas, ajustes y acceso a sincronización al pie, modo compacto y ancho personalizado conservados. Cabecera y búsqueda reorganizadas sin cambiar el inventario, la base de datos, el algoritmo de outfits ni la web.

Se trabaja en `codex/desktop-modernization`, copia aislada `C:/Users/David/.codex/worktrees/wardrobe-desktop-modernization`. Este cambio no se ha instalado, fusionado, enviado a GitHub ni desplegado. Los cambios previos de licencia/dependencias y los archivos ajenos se conservan sin incorporarlos a esta entrega por inferencia.

Esta descripción corresponde al cierre de implementación anterior a la autorización de instalación/fusión. En la integración posterior del rediseño se mantienen aparte los cambios de ImageSharp/licencia: requieren preparar la licencia privada de los agentes de compilación antes de incorporarlos al repositorio compartido. El paquete local puede conservar ImageSharp 4.1.3 porque la máquina ya dispone de su licencia privada; esta separación no rebaja la biblioteca instalada ni introduce claves en Git.

## Cambios

- El lateral deja de ser una tarjeta flotante y ocupa toda la altura disponible, con fondo tenue, marca propia y separación fina.
- Los cinco destinos comparten cápsula activa, color e información accesible tanto en modo expandido como en el compacto. Favoritas sigue disponible en el armario y en el acceso compacto existente.
- Al abrir outfits o estadísticas se distingue el destino mostrado de la página subyacente; al cerrar se recupera su selección. Redimensionar no cambia el destino activo.
- El selector de ancho y su persistencia existentes se mantienen, incluido el mínimo de 160, el máximo de 720 y el carril compacto de 64 unidades WPF.
- La cabecera se apila y sus acciones se redistribuyen cuando el espacio del contenido es escaso, incluso con el lateral deliberadamente muy ancho. La búsqueda tiene icono y se adapta sin solapar el selector de tamaño fotográfico.
- El pie muestra cambios pendientes y permite abrir directamente Ajustes → Sincronización. El contador se refresca después de guardar prendas, cambiar favoritas y recargar el catálogo. El estado de cola no se presenta como prueba de conectividad o de éxito remoto.
- Se reutilizan vectores y transiciones nativas existentes. No se añade un framework, desenfoque general, sondeo de red ni otro temporizador. Las recargas de catálogo existentes pueden actualizar el contador local; no se añade esa lectura a la carga inicial que ya trae una instantánea.

## Evidencia de requisitos

| Requisito | Evidencia |
| --- | --- |
| Marca dentro del lateral y búsqueda sin solapamiento a 1024 y 1440 | `SidebarBrandOccupiesTheIntegratedRailNotTheContentHeader`, `SearchAndPhotoSizeRemainSeparateAtSupportedWindowWidths`, `SidebarLayoutChecksExerciseTheRequestedWindowWidth` |
| Texto legible al reducir el ancho a 160 y acciones contenidas con ancho lateral 680/720 | `MinimumSidebarWidthKeepsNavigationCaptionsInsideTheirButtons`, `WideSidebarKeepsHeaderTitleAndActionsWithinTheContentColumn`, `WideSidebarDoesNotOverlapHeaderActionsAndTitle` |
| Una sección activa consistente y expuesta a accesibilidad | `SidebarSelectionIdentifiesOnlyTheCurrentSectionInBothModes`, `SidebarSelectionIsExposedToAssistiveTechnology` |
| Modal desde ajustes y conservación durante redimensionado | `StatisticsOpenedFromSettingsHighlightsStatisticsNotItsUnderlyingPage`, `ResizingWithUnderlyingGarmentDetailsKeepsTheDisplayedOutfitsSectionSelected`; las transiciones desde Hoy y la restauración al cerrar se incluyen en la comprobación de selección |
| Ajustes al pie, acceso a sincronización y foco al contraer | `SettingsStayAnchoredBelowTheMainNavigation`, `SidebarOffersAnAccessibleShortcutToSyncDetails`, `SidebarSyncShortcutOpensThePendingChangesSection`, `CollapsingTheIntegratedSidebarKeepsItsToggleKeyboardReachable` |
| Navegar no genera operaciones y el contador sí cambia tras mutaciones reales | `SidebarNavigationDoesNotWriteGarmentsOrQueueSyncChanges`, `FavoriteFixtureQueuesAnActualLocalChange`, `SidebarPendingSummaryRefreshesImmediatelyAfterAFavoriteChange`, `GarmentSaveFixtureAddsANewQueuedGarment`, `SidebarPendingSummaryRefreshesImmediatelyAfterSavingAGarment` |
| La captura no se toma durante el primer fotograma transparente del lateral | `SidebarRevealCompletesWithVisibleNavigationBeforeCapture` |
| Persistencia de ancho/compactación, navegación, editor, fotos, outfits, Hoy y sincronización local | Gate nativo completo `--desktop-release-gate`, incluidas las pruebas anteriores del escritorio y la nueva `--sidebar-shell-check` |

## Verificación

Comandos desde la copia de trabajo:

```powershell
dotnet run --project tests/Wardrobe.App.Smoke -c Release -- --sidebar-shell-check artifacts/desktop-sidebar-preview
dotnet run --project tests/Wardrobe.App.Smoke -c Release --no-build -- "C:/Users/David/OneDrive - Digitech/OneDrive/Documentos/ChatGPT/wardrobe" --desktop-release-gate
git diff --check
```

La prueba nueva trabaja con un catálogo sintético en Temp y clientes de tiempo sin conexión. Las pruebas de la galería existente copian el catálogo y las fotos a sus carpetas desechables; las escrituras de prueba no se realizan sobre el armario real.

RED → GREEN registrado para la nueva estructura (`SidebarBrandOccupiesTheIntegratedRailNotTheContentHeader`), cabecera estrecha (`wide-header-red.log` / `wide-header-green.log`), estadísticas desde ajustes (`modal-selection-red.log` / `modal-selection-green.log`) y contador tras favoritas (`pending-summary-red.log` / `pending-summary-green.log`). Los registros están en `artifacts/desktop-sidebar-preview/`.

Primera batería completa: salida 0 antes de las correcciones de revisión. Prueba focalizada final tras esas correcciones: salida 0. Batería completa final: **salida 0, 27 bloques `PASS: Release gate`, sin fallos**. Última línea literal: `PASS: Desktop release gate completed offline-safe visual, photo, navigation and sync checks.` Registro: `artifacts/desktop-sidebar-preview/release-gate-final.log`. `git diff --check`: salida 0 (Git avisa únicamente de la conversión LF/CRLF en archivos que ya usan esa política).

Las capturas finales con las fotos existentes, tomadas de la copia temporal de catálogo de esta última batería, están en `artifacts/desktop-sidebar-preview/armario-nuevo.png`, `hoy-nuevo.png` y `ajustes-nuevo.png`. La prueba sintética del lateral también genera `sidebar-shell-expanded.png` y `sidebar-shell-compact.png`, sin pretender que sus prendas de prueba sean el inventario real.

## Revisión y límites

La revisión independiente inicial detectó los tres casos reproducidos y corregidos arriba. La segunda pasada confirmó las correcciones y no encontró problemas Critical / Important pendientes en este delta, condicionando su visto bueno a la batería completa final. El revisor inspeccionó código y registros RED/GREEN; no ejecutó builds ni pruebas.

Las capturas son renders nativos de las pruebas, no un mockup ni una primera apertura verificada del paquete instalado. No se afirma que este cambio haga más rápido el proceso instalado: las pruebas de arranque y memoria de imágenes no sustituyen una nueva medición del ejecutable publicado. Continúan pendientes la aceptación física en diferentes DPI/tamaños de texto y la comprobación de apertura de la instalación que se active.

No se ha enviado ninguna operación nueva a la nube, ejecutado GitHub Actions ni cambiado accesos directos durante esta tarea.

## Preparación de la fusión e instalación

Al repetir la verificación antes de integrar, una prueba anterior del creador falló: exigía que Tab siguiera dentro del selector derecho incluso en la vista dividida, aunque el panel izquierdo de composición pertenece al mismo modal. La reproducción registró `picker=False; composition=True; split=True; dashboard=1092x739; target=ContentControl/PickerCompositionHost`, no una salida al editor subyacente.

Se corrige únicamente esa aserción de `PickerChecks.cs`: `PickerTabStaysWithinTheSelectorOrItsVisibleSplitCompositionNotTheUnderlyingEditor` acepta el selector o la composición visible, exige foco dentro del dashboard y mantiene el editor subyacente deshabilitado y sin foco. No se cambia el comportamiento de producción. La ejecución focalizada `--details-builder-check` termina con salida 0; conserva además las comprobaciones de cancelar, backdrop, cambios de disponibilidad y borradores. Registros: `picker-focus-diagnostic.log` (RED) y `picker-focus-green.log` (GREEN).
