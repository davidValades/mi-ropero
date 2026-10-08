# Foto principal persistente en escritorio Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Elegir una foto Original/Estudio y mantenerla como principal en todas las superficies del escritorio.

**Architecture:** Preferencia local por prenda y un resolvedor compartido por tarjetas, detalles y outfits. Consumir la aprobación de estudio del plan anterior, sin alterar el contrato de fotos sincronizadas.

**Tech Stack:** .NET 10, WPF, JSON local atómico, dominio y persistencia existentes.

**Spec:** `docs/superpowers/specs/2026-10-07-safe-photos-desktop-parity-design.md`, sección 2. Prerrequisito: tareas del plan `2026-10-07-safe-garment-photos.md` verificadas; no volver a implementarlas.

## Global Constraints

- Elegir Original afecta solo al escritorio y no sube originales. No cambiar API, autenticación ni preferencias de web.
- No borrar fotos ni preferencias por una ausencia temporal de archivo. Ninguna etiqueta será portada por defecto.
- Sin preferencia, Estudio frontal aprobado; después alternativa disponible de prenda. Una fuente original borrada no se reconstruye.
- Conservar ediciones ajenas y nueve archivos staged previos. No instalación/publicación/merge/push; respetar permisos sobre Git común y registrar commits no posibles, sin eludirlos.
- Pruebas y smoke solo sintéticos; no abrir ni modificar el catálogo real para comprobar fallos.

## Review Focus

1. Prenda eliminada/renombrada mientras se elige portada: no persistir una selección en otra prenda.
2. Archivo elegido ausente al reiniciar: mostrar fallback avisado y conservar preferencia.
3. Raíz/ruta atravesada por enlaces o `..`: rechazar salida fuera del catálogo.
4. Preferencia corrupta o write denegado: no impedir navegar ni afirmar guardado inexistente.
5. Todas las superficies abiertas al cambiar elección: refrescar sin cambios de combinación ni foco perdido.

### Task 1: Preferencias y resolución única

**Files:** Create `src/Wardrobe.Domain/PhotoPresentation.cs`, `src/Wardrobe.Persistence/Photos/PrimaryPhotoPreferencesStore.cs`, `PrimaryPhotoResolver.cs`, `tests/Wardrobe.Domain.Tests/PrimaryPhotoPreferenceTests.cs`.

**Interfaces:** Produce `enum PhotoVariant { Original, Studio }`, `PrimaryPhotoChoice(string RelativePath, PhotoVariant Variant)`, `ResolvedPhoto(string? DisplayPath, bool IsFallback, string? Notice)`. Store: `Read(string itemId)`, `Save(string itemId, PrimaryPhotoChoice choice)`, `Reset(string itemId)`, `event Action<string> Changed`; constructor recibe dataRoot. Resolver: `Resolve(ClothingItem item, string photosRoot, PrimaryPhotoChoice? choice)`; constructor consume StudioApprovalStore del plan A. Archivo independiente `primary-photo-preferences.json`, no mezclar con sidebar ni outbox.

- [ ] Escribir `ChoiceSurvivesNewStoreInstance`, `MissingChosenFileDoesNotEraseChoice`, `ForeignItemAndTraversalAreRejected`, `ParentReparsePointCannotEscapeRoot`, `CorruptJsonAndWriteFailureDoNotClaimSave`, `DefaultNeverUsesLabelOrPendingStudio`. Assertions sobre path/variante/fallback, JSON previo intacto y eventos emitidos solo tras escritura duradera.
- [ ] Run `dotnet test tests/Wardrobe.Domain.Tests -c Release --filter FullyQualifiedName~PrimaryPhotoPreferenceTests`. Expected RED antes de las clases nuevas.
- [ ] Implementar validación de pertenencia a item.Photos, normalización relativa y comprobación de raíz y reparse points de componentes. JSON atomic replace y exclusión de writers; no usar paths externos. Fallback sobre Front, Back y Detail disponibles; si ninguna foto de prenda existe, resolver sin imagen y aviso, no usar Label. Una variante Studio pendiente no se escoge como aprobada.
- [ ] Run el mismo filtro más `FullyQualifiedName~LocalPhotoProviderTests`. Expected GREEN y elección Original sin nuevas subidas.
- [ ] Commit propios: `feat: persist and resolve desktop primary photo choices`.

### Task 2: Elegir, guardar y refrescar desde la app

**Files:** Modify `src/Wardrobe.App/PhotoViewer.xaml`, `.xaml.cs`, `MainWindow.xaml.cs`, `GarmentPicker.xaml.cs`; Create `src/Wardrobe.App/MainWindow.PhotoPreferences.cs`, `tests/Wardrobe.App.Smoke/PrimaryPhotoChecks.cs`; Modify únicamente hooks necesarios de `WardrobeDashboard.xaml.cs`, `WardrobeDashboard.Builder.cs`, `MainWindow.Editing.cs`, `tests/Wardrobe.App.Smoke/Program.cs` preservando sus cambios anteriores.

**Interfaces:** PhotoViewer produce `event EventHandler<PrimaryPhotoChoice>? PrimaryPhotoRequested`, constructor recibe elección actual y disponibilidad sin cambiar navegación de fotos. MainWindow configura store/resolver de tarea 1 y actualiza ItemRow/PhotoCard/SuggestionRow y picker/dashboard mediante el mismo resolvedor. La selección previa del outfit y los filtros no se reinician al refrescar una foto.

- [ ] Añadir modo sintético `--primary-photo-check`: `OriginalChoiceUpdatesAllSurfacesAndSurvivesReopen`, `ClosedOrDeletedItemCannotReceiveStaleChoice`, `MissingOriginalDisablesSelection`, `FailedSaveKeepsViewerAndError`, `KeyboardApplyAndReturnFocus`. `Require` contrasta los paths reales de HeroImage, lista, picker y builder; compara ItemIds/modo antes/después y outbox sin media original.
- [ ] Run `dotnet run --project tests/Wardrobe.App.Smoke -c Release -- '<WORKTREE>' --primary-photo-check`. Expected RED frente al toggle temporal actual.
- [ ] Añadir Usar como principal y estado de guardado, mantener comparación Original/Estudio y deshabilitar variante ausente. Volver a comprobar prenda/foto al guardar; notificar solo tras éxito. Refrescar imágenes mediante cargador sin locks y foco conservado; dejar elección antigua intacta ante error. Añadir acción Restablecer foto principal que borra solo preferencia local, no archivos.
- [ ] Run smoke anterior, `--safe-photos-check` y `--style-check`, más tests de tarea 1. Expected GREEN; inspeccionar renders pequeños/grandes/200 % y modal interno.
- [ ] Commit hunks propios: `feat: choose the main garment photo across desktop views`.

## Cierre y handoff

- [ ] Build Release, suite completa TRX en `artifacts/primary-photo/final` y smoke sintético; cero fallos. Revisión fresca del bloque y cinco Review Focus. Si árbol/código no cambió desde una suite completa válida del mismo estado, no repetirla por mera cercanía del presupuesto.
- [ ] Entregar estado real, sin prometer elección Original en móvil. Siguiente plan: `2026-10-07-desktop-today-parity.md`. Mantener worktree y datos; no publicar ni reemplazar app instalada con este paso.
