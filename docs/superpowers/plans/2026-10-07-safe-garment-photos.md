# Recorte seguro de prendas Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Conservar la prenda completa y exigir revisar una nueva preparación fotográfica antes de activarla o sincronizarla.

**Architecture:** Mantener ImageSharp/OpenCV y separar encuadrado de separación de fondo. Preparar candidatos en staging, publicar fotos revisadas con protección de archivos y consultar una aprobación local compartida por escritorio y sincronización.

**Tech Stack:** .NET 10, WPF, ImageSharp, OpenCvSharp existentes, SQLite existente y JSON local; sin IA ni OCR nuevo.

**Spec:** `docs/superpowers/specs/2026-10-07-safe-photos-desktop-parity-design.md`, secciones 1, límites de sincronización y verificación.

## Global Constraints

- Formato 4:5, 1200x1500, crema existente `(246,239,230)` y nuevos resultados WebP. No deformar, borrar originales, regenerar en lote ni sustituir salidas aprobadas al arrancar.
- Un resultado escrito no equivale a revisado. Toda nueva preparación requiere Aplicar resultado, Conservar imagen completa o Cancelar.
- Sincronizar solo estudio aprobado; una revisión pendiente conserva la operación y nunca sube la original como alternativa.
- Datos sintéticos; no instalar programas/dependencias, subir, fusionar, publicar o sustituir una app abierta con esta aprobación de diseño.
- Conservar nueve archivos staged del trabajo anterior y cambios nativos ajenos. No hacer reset, stash, clean ni commits inclusivos de esos archivos.
- Antes de ejecutar: verificar worktree, permisos y baseline. El Git común actual está fuera de los directorios escribibles; no intentar sortear esa restricción. Si impide commits, conservar evidencia y entregar el estado sin afirmar integración/completitud de esas puertas.

## Review Focus

1. Prenda clara con impresión grande y fondo gradual: conservar tela y letras, o devolver imagen completa para revisión; no acreditar semántica por un umbral.
2. Fuente/candidato modificados mientras se revisan: rechazar Aplicar obsoleto y conservar los archivos anteriores.
3. Fallo entre publicación de archivo y aprobación: no sincronizar bytes nuevos como si fueran aprobados.
4. Arranque con salidas antiguas generadas con IA y revisiones pendientes: no reemplazar las primeras ni aprobar las segundas implícitamente.
5. Cancelación/cierre durante preparación: nada parcial en catálogo/outbox y foco recuperado.

## Mapa de archivos

`Wardrobe.Media` solo transforma imágenes. `Wardrobe.Persistence/Photos/StudioApprovalStore.cs` gestiona aprobación sin depender de OpenCV, para que `Wardrobe.DesktopSync` pueda leerla sin arrastrar procesamiento de imágenes a la web. `Wardrobe.App/GarmentPhotoPreparation.cs` y `StudioPublicationService.cs` coordinan staging/publicación. El nuevo modal compara resultados; los handlers existentes siguen guardando la prenda.

### Task 1: Encuadrado independiente y máscara conservadora

**Files:** Modify `src/Wardrobe.Media/StudioPhotoProcessor.cs`; Create `src/Wardrobe.Media/StudioProcessingMode.cs`, `tests/Wardrobe.Domain.Tests/SafeGarmentCutoutTests.cs`; Modify `tests/Wardrobe.Domain.Tests/StudioPhotoProcessorTests.cs` solo si cambian expectativas explícitas de encuadrado.

**Interfaces:** Produce `enum StudioProcessingMode { SeparateBackground, FrameOnly }`; overload `StudioPhotoResult Process(string sourcePath, string outputPath, StudioProcessingMode mode)`. Mantener `Process(sourcePath, outputPath)` y la firma actual `ProcessManualCrop(..., double centerX, double centerY, double cropScale)`; esta última procesa exclusivamente en FrameOnly.

- [ ] Escribir `PalePrintedGarmentIsNotReducedToLetters`, `GradualBackgroundCannotFloodAcrossCloth`, `FrameOnlyKeepsSelectedPixels`, `DarkGarmentAndDetachedShoePairKeepTheirExtent`. Usar PNGs sintéticos con tela/impresión de colores identificables; comprobar que el resultado conserva tela, su extensión y el dibujo, o que `NeedsReview` es true y conserva la imagen completa. Comprobar hash de fuente intacto, 1200x1500 y color de lienzo.
- [ ] Run `dotnet test tests/Wardrobe.Domain.Tests -c Release --filter 'FullyQualifiedName~SafeGarmentCutoutTests'`. Expected RED por pérdida de tela o encuadrado que elimina píxeles; no aceptar fallo de setup como reproducción.
- [ ] Separar generación del lienzo de `ExtractForeground`. Limitar el recorrido respecto al color fijo de su semilla además de la diferencia entre vecinos; conservar prudencia ante bajo contraste. Marcar sospechosa una máscara con superficie <8 %, ocupación de su bounding box <18 %, ancho <20 % o alto <30 % de entrada. Estos valores son guardas conservadoras, no certifican que el objeto sea ropa; cada resultado seguirá pasando por vista previa. No borrar impresión interior. Mantener regla de varias piezas para calzado; si una guarda falla, retornar la imagen completa con advertencia.
- [ ] Run el mismo filtro más `FullyQualifiedName~StudioPhotoProcessorTests`. Expected GREEN, sin degradar pruebas de prendas oscuras/calzado ni fuentes. Inspeccionar salidas sintéticas; documentar que falta ejemplo real si David no lo ha adjuntado.
- [ ] Commit solo archivos de tarea: `fix: preserve garment pixels and separate framing from cutout`; si el Git común sigue protegido, registrar limitación sin intentar escribir fuera del permiso.

### Task 2: Aprobación local y publicación recuperable

**Files:** Create `src/Wardrobe.Persistence/Photos/StudioApprovalStore.cs`, `src/Wardrobe.App/StudioPublicationService.cs`, `src/Wardrobe.DesktopSync/DesktopPhotoReviewRequiredException.cs`, `tests/Wardrobe.Domain.Tests/StudioApprovalTests.cs`; Modify `src/Wardrobe.DesktopSync/LocalPhotoProvider.cs`, `src/Wardrobe.App/ReviewWindow.xaml.cs`, `src/Wardrobe.App/GarmentSaveService.cs`, `src/Wardrobe.App/MainWindow.xaml.cs`, `src/Wardrobe.App/MainWindow.Sync.cs`; Test `tests/Wardrobe.Domain.Tests/LocalPhotoProviderTests.cs`, `StudioReviewStoreTests.cs`.

**Interfaces:** Produce `enum StudioApprovalStatus { LegacyApproved, Pending, Approved, Changed, Unavailable }`; `StudioApprovalSnapshot` conserva estado/hash previo y `StudioApprovalLease(long Generation, StudioApprovalSnapshot Previous)`. Store: constructor raíz, `GetStatus(string relativePath, string studioSha256)`, `StudioApprovalLease MarkPending(string relativePath)`, `bool TryApprove(string relativePath, long generation, string studioSha256)`, `bool TryRestore(string relativePath, StudioApprovalLease lease)`. Produce `PhotoPublicationReceipt` con lease/paths/hashes de la publicación; `StudioPublicationService.Publish(string relativePath, string candidatePath, string expectedCandidateSha256)` retorna ese recibo, `RollBack(PhotoPublicationReceipt)` restaura solo si conserva lease/bytes esperados y `Complete(PhotoPublicationReceipt)` limpia únicamente su staging/backup tras persistencia del catálogo. Constructor recibe raíz/store y adaptador de archivo inyectable. Persistir generación+hash en `studio-approvals.json`, escrituras temporales/replace y exclusión mutua de writers por raíz.

- [ ] Escribir `PendingStudioNeverUploads`, `ChangedApprovedBytesNeverUpload`, `LegacyReviewRemainsPending`, `CorruptApprovalLedgerFailsClosed`, `FailureAfterFileMoveCannotApproveNewBytes`, `StaleApprovalCannotReplaceLaterChoice`, `PhotoReplacementQueuesGarmentUpsertAndSaveFailureRestoresOldBytes`. Assertions: cero streams de originales, outbox intacto tras error, fuente y salida previa recuperables, fallo no retorna éxito. Ausencia de ledger admite salidas legacy existentes solo si no constan en `studio-review.md`; ledger corrupto bloquea aprobación, no vuelve a legacy.
- [ ] Run `dotnet test tests/Wardrobe.Domain.Tests -c Release --filter 'FullyQualifiedName~StudioApprovalTests|FullyQualifiedName~LocalPhotoProviderTests|FullyQualifiedName~StudioReviewStoreTests'`. Expected RED: proveedor actual ignora revisión/hash y aún no existe la política nueva.
- [ ] Implementar store sin referencias a Media. Leer revisiones legacy sin reescribirlas; fuente frontal/etiqueta se conserva. Antes de mover bytes nuevos, registrar Pending; verificar hash del candidato y generación bajo la exclusión de writers; publicar con backup propio, aprobar el hash definitivo y restaurar si falla. Un lector de sincronización exige aprobación del mismo hash de los bytes retenidos para upload, no una comprobación anterior a abrir el stream.
- [ ] El arranque solo carga/sirve fotos existentes y revisiones; no genera ni aprueba nuevas salidas silenciosamente. No borrar archivos de estudio legacy/IA. Adaptar Aprobar de ReviewWindow para publicar los bytes comprobados y revalidar la prenda propietaria; guardar la prenda mediante WardrobeStore para crear su Upsert pendiente, sin cambiar campos ajenos. Solo Complete después del guardado duradero; si falla, rollback de archivo y aprobación. SaveReviewed hace un único guardado de catálogo tras todas sus fotos, no uno por foto. Mostrar revisión requerida en sincronización con mensaje y ruta relativa comprensibles, conservando outbox; no convertir borrar fuente en aprobación.
- [ ] Run el mismo filtro. Expected GREEN. Verificar backup recuperable, carrera de hash/lease y que no se introdujo referencia Media/OpenCV en DesktopSync/Web.
- [ ] Commit archivos propios: `feat: gate studio publication and sync on reviewed bytes`.

### Task 3: Comparación de fotos antes de guardar

**Files:** Create `src/Wardrobe.App/GarmentPhotoPreparation.cs`, `src/Wardrobe.App/PhotoPreparationReview.xaml`, `.xaml.cs`, `tests/Wardrobe.App.Smoke/SafePhotoChecks.cs`; Modify `src/Wardrobe.App/MainWindow.Editing.cs`, `ManualCropWindow.xaml`, `.xaml.cs`, `GarmentSaveService.cs`; añadir exclusivamente hook de nuevo modo a `tests/Wardrobe.App.Smoke/Program.cs`, preservando su diff previo.

**Interfaces:** Produce `PreparedGarmentPhoto(ImportedPhoto Imported, string CandidatePath, string SourceSha256, string CandidateSha256, StudioProcessingMode Mode, StudioPhotoResult Result)` y `ReviewedGarmentPhoto(PreparedGarmentPhoto Prepared)` solo tras decisión explícita. `GarmentPhotoPreparation.Prepare(string itemId, string stageRoot, IReadOnlyList<string> sourcePaths, IEnumerable<ClothingPhoto> existing)` produce candidatos. `GarmentSaveService.SaveReviewed(WardrobeStore store, ClothingItem item, string photosRoot, IReadOnlyList<ReviewedGarmentPhoto> photos)` conserva rollback conjunto. Modal retorna lista revisada o cancelación; no escribe catálogo por mostrar vista previa.

- [ ] Añadir smoke `--safe-photos-check` antes de cualquier rama que copie inventario real: crea catálogo e imágenes sintéticas propias, ventana fuera de pantalla y renders. `CancelKeepsCatalogAndFocus`, `SourceChangedDuringReviewRejectsApply`, `BusyPreparationGuardsSaveCloseAndItemSwitch`, `LabelsKeepFullImage`, `PreviewDoesNotApproveUntilApply`: `Require` compara hashes/catálogo/outbox y los botones reales.
- [ ] Run `dotnet run --project tests/Wardrobe.App.Smoke -c Release -- '<WORKTREE>' --safe-photos-check`. Expected RED de comportamiento antes de conectar el modal; `<WORKTREE>` es el path absoluto verificado al ejecutar, no otro checkout.
- [ ] Integrar comparación en añadir fotos y rehacer una existente; Encuadrar llama FrameOnly, Separar fondo llama la tarea 1. Aplicar/Conservar imagen completa revisan cada candidato antes del guardado conjunto; etiquetas siempre FrameOnly. Cancelar toda la sesión no publica archivos ni registros. Guardar/cerrar/cambiar prenda quedan bloqueados en atributos y handlers mientras está ocupado; comprobar fuente/candidato al aplicar. No renumerar prendas ni modificar roles existentes por inferencia.
- [ ] Run smoke anterior y `dotnet test tests/Wardrobe.Domain.Tests -c Release`. Expected GREEN. Renders pequeños/grandes y texto 200 %: ambas fotos, acciones y foco accesibles; originales y studio legacy intactos.
- [ ] Commit solo hunks propios: `feat: review garment photos before saving or replacing them`.

## Cierre y handoff

- [ ] `dotnet build Wardrobe.sln -c Release -m:1`; después `dotnet test Wardrobe.sln -c Release --no-build --logger trx --results-directory artifacts/safe-photos/final -- RunConfiguration.TestSessionTimeout=2700000`. Expected cero fallos; parsear TRX. Serializar builds/tests que comparten intermediates.
- [ ] Smoke `--safe-photos-check` y `--style-check`, únicamente sintéticos; checks Node existentes de packaging. Una revisión fresca del bloque tras verificaciones, con los cinco Review Focus y los cambios ajenos identificados. No equivale a completar la revisión pendiente de Deshacer.
- [ ] Entregar hashes/resultados/limitaciones reales. Siguiente plan: `2026-10-07-desktop-primary-photo.md`. No actualizar instalación ni publicar todavía.
