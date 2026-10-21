# Escritorio: composición y selección de prendas

Avance del plan aprobado, tarea 6. Se mantiene WPF, el catálogo local y la lógica de recomendaciones. No cambia la versión instalada ni el acceso directo.

## Presentación

- En un cliente de al menos 1000 × 650 unidades lógicas, el selector queda a la derecha de una composición fotográfica del borrador. La composición no es un segundo editor: permite ampliar las fotos existentes.
- En ventanas menores se utiliza el selector interno superpuesto. El cambio de distribución conserva la misma instancia, búsqueda, modo de catálogo y borrador.
- Color, subtipos y favoritas se agrupan en Filtros; la guía cromática se puede expandir. Fácil, Tonal y Contraste siguen usando las estrategias anteriores, con rótulos más cortos.
- Los filtros expandidos tienen desplazamiento propio y dejan espacio para las candidatas y Cancelar. No se escribe en inventario, outfits ni cola al previsualizar o cancelar.

## Requirement coverage

| Requirement | Evidence |
|---|---|
| Composición y selector sin solaparse | `WideComposerKeepsThePickerBesideTheCompositionInsteadOfCoveringIt`, `WideComposerShowsTheSelectedOutfitWithoutOverlap`, `PickerContextReflectsTheActualDraftNameAndChosenGarments` |
| Ventana reducida y borrador intacto | `NarrowComposerUsesAnInternalOverlayWithoutASqueezedSplitView`, `ResizingTheComposerPreservesThePickerAndUnsavedDraft`, `ResizingKeepsTheCurrentSearchAndCatalogMode` |
| Fotos utilizables con filtros/ayuda abiertos | `WidePickerReservesUsefulSpaceForGarmentPhotos`, `NarrowPickerKeepsItsPhotoListUsable`, `SmallPickerScrollsExpandedHelpWithoutHidingCandidatesOrCancel` |
| Cancelación, foco y elección aislada | `SmallPickerKeepsKeyboardNavigationInsideTheSelector`, `CancellingTheSplitPickerReturnsFocusAndKeepsTheDraft`, `ChoosingFromTheSplitPickerChangesOnlyTheTargetSlotAndRestoresTheEditor` |
| Teclado en las dos zonas | `SplitPickerKeyboardCycleIncludesTheCompositionPhotos`, `CollapsingTheFocusedCompositionReturnsFocusToThePicker`, `CancellationIsExercisedInTheActualSplitLayout` |
| Inicio sin heredar piezas descartadas | `ChoosingAnInitialGarmentShowsAnEmptyContextNotTheDiscardedOutfit`, `CancellingTheInitialGarmentPickerReturnsToTheCreateChoice` |
| Ninguna escritura implícita | `ComposerLayoutAndPickerCancellationDoNotSaveOrQueueChanges` |
| Host real, foto de estudio y retorno del visor | `RealDesktopHostShowsTheSplitComposer`, `CompositionPhotoReturnsToTheSameDraftAndNarrowPickerAfterResizing`; captura nativa `artifacts/desktop-gallery-preview/composer-native-verified.png` con copia desechable del catálogo |

## Revisión independiente

Un hallazgo importante: Tab quedaba encerrado en el selector y no permitía llegar a las fotos de la composición. La nueva regresión falló con ese comportamiento; pasó tras ampliar el ciclo de teclado a ambas zonas solo en modo dividido y devolver el foco antes de ocultar una composición enfocada. Se conserva el ciclo interno del selector superpuesto.

El hallazgo menor de la revisión también se corrigió: el caso de cancelación restablece ancho **y altura**, y comprueba que realmente está en modo dividido. Antes solo recuperaba el ancho y estaba verificando la cancelación del overlay. No se pidió una segunda revisión de las mismas correcciones.

Comportamientos que el revisor dejó sin juzgar: apariencia/DPI y retorno desde foto ampliada durante redimensionado requieren ejecución. La captura nativa y los tests de foco quedan a cargo de esta sesión; el gate incluye `CompositionPhotoReturnsToTheSameDraftAndNarrowPickerAfterResizing`. DPI nativo sigue pendiente. Build y pruebas no fueron ejecutados por el revisor: se verifican localmente por el implementador. Galería/Hoy/Ajustes/cache previos y la finalización del roadmap no forman parte de esta revisión nueva, no se dan por aprobados de nuevo ni por terminados.

La primera prueba falló con el selector anterior a pantalla completa; una segunda falló por falta de espacio para fotos. El caso reducido con filtros expandidos también falló antes de reservar altura. No se ha retirado ninguna de estas afirmaciones para conseguir PASS.

## Verificación

La comprobación dirigida `Wardrobe.App.Smoke.exe <salida> --composer-layout-check` y las regresiones existentes `Wardrobe.App.Smoke.exe <repositorio> --details-builder-check` terminaron con salida 0. Tras corregir la revisión, el gate completo `Wardrobe.App.Smoke.exe <repositorio-real> --desktop-release-gate` terminó con salida **0** y **21 bloques PASS**, incluidos compositor, editor, sincronización y usos/calendario/estadísticas. Resultado literal: `PASS: Desktop release gate completed offline-safe visual, photo, navigation and sync checks.` Registro: `artifacts/desktop-gallery-preview/release-gate-composer-final.log`. Build Release: 0 errores; permanecen avisos de dependencias ImageSharp/nulabilidad, no se han silenciado.

El paquete comprobado es `artifacts/desktop-composer-release-2026-10-21`, `Wardrobe.App.dll` SHA256 `AC12265FBDEAA07FED2FBD623FC7455BC3110A4E9A7D5C738824F12CD6712864`. Corresponde a base Git `f16d485` más los cambios locales; no se atribuye únicamente al commit base. No se ha activado, fusionado, subido a GitHub ni desplegado en la web.

## Medida del paquete

Diez reaperturas, caché de archivos caliente, copia desechable del catálogo/fotos y configuración de API deshabilitada: ventana visible mediana **570 ms**, peor **1079 ms** (primera muestra, conservada). Working set tras navegar: mediana **237,25 MiB**, peor **249,1 MiB**. No se afirma una reducción respecto a otro paquete con condiciones/viewport potencialmente distintos.

Registro: `artifacts/desktop-gallery-preview/baseline-composer-verified.json`. Sesión desechable: `wardrobe-startup-review-4277b39edadb416dbe272284e4a22285`. Medir un handle de ventana y el input-idle de UI Automation no mide el primer frame con todas las imágenes ni la terminación de recomendaciones. Los intervalos UIA de acceso a Armario y Mis outfits fueron aproximadamente 2,1 s en esta herramienta: no demuestran por sí mismos el objetivo de navegación caliente de 200 ms ni se publican como una latencia visual exacta. No son cinco arranques fríos de SO.

Treinta recorridos en otro proceso del mismo paquete y esa misma copia desechable: máximo de las muestras durante navegación **316,2 MiB**, memoria tras tres segundos de reposo **317,6 MiB**, privada **228,8 MiB**. Los últimos diez recorridos estuvieron entre **299,7 y 316,2 MiB**. Es una muestra acotada, no una demostración de ausencia de fugas ni de mejora respecto a otro viewport/paquete. Tamaño y posición físicos observados: `-178;-65;1044;788`. Registro: `artifacts/desktop-gallery-preview/navigation-composer-verified.json`, salida 0. La herramienta cerró el proceso del paquete al terminar. El cambio del compositor no se ha utilizado para atribuir una mejora de velocidad del algoritmo ni de sus cálculos.

No se atribuyen las medidas anteriores de otro paquete al nuevo compositor. Siguen pendientes la sesión compartida de todas las rutas, el resto de la aceptación visual/DPI y la instalación reversible final. La captura de un tamaño lógico reducido no equivale a una prueba de DPI nativo de Windows.
