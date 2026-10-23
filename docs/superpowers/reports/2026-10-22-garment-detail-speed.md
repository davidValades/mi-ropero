# Desktop garment detail responsiveness — 2026-10-22

## Scope and diagnosis

The request concerns opening garment information in the native WPF desktop app.
No web deployment, outfit algorithm, synchronization policy, inventory migration,
workflow, or credentials are changed.

The previous entry path synchronously refreshed the selected garment's complete
photo presentation, decoded its hero bitmap on the dispatcher, and prepared the
hidden Conjunto recommendations. Editor entry additionally constructed two fully
prepared ItemRows, including one used only to obtain a title.

Metadata is now displayed immediately. Approval/path validation runs on the existing
bounded background preparation slot; hero decoding uses the existing derivative
cache. Gallery/editor/recommendation images use AsyncPhoto. Recommendations are
created on Conjunto demand, including after a contextual catalog reload.

Photo validation is not removed to achieve the speedup: opening a detail revalidates
source files and studio approval. Editor entry shares an in-flight request, but
revalidates an already completed presentation. A single validation Task feeds the
detail and editor through independent request lifetimes. Cancelling the editor
cannot cancel the retained detail; row/request/version/path guards reject stale
completions. Secondary photos and initially null previews are updated too.

## Controlled native measurements

Command: `dotnet run --project tests/Wardrobe.App.Smoke -c Release --no-build -- --garment-detail-check benchmark`.

Both variants use the same deterministic fixture: 26 garments, 28 WebP files,
2048×2560 source images, six entry samples, Release build, and ImageSharp 4.1.3.
The initial baseline used the pre-fix source; its console output is recorded in
the task transcript, not in a separate baseline log file.

| UI layout available | Before | Final optimized build |
| --- | ---: | ---: |
| First entry | 1954.1 ms | 40.2 ms |
| Median of six entries | 613.4 ms | 7.2 ms |

These are offscreen native WPF dispatcher/layout measurements after startup, not
mobile/browser measurements, end-to-end photo completion times, installed-process
startup times, or installed-process memory measurements. Photo completion is awaited
separately between samples. Final console output is preserved in
`artifacts/garment-detail-speed/benchmark-final.log`; the command exited 0.

## Focused regression evidence

`--garment-detail-check` supports the following scenarios. The barrier is the real
ItemRow preparation semaphore; photographs, SQLite, the WPF window and controls are
real. Data and credentials live in disposable isolated directories, weather is an
offline fake, and no real wardrobe data is written.

| Requirement / invariant | Concrete assertion |
| --- | --- |
| Information usable before photographs finish | `InformationIsUsableWhilePhotoPreparationIsBlocked` |
| No hidden recommendation or synchronous full-gallery work | `InformationDoesNotPrepareHiddenOutfitRecommendations`, `InformationDoesNotSynchronouslyDecodeTheGarmentGallery` |
| Recommendations remain accessible on demand | `OutfitRecommendationsRemainAvailableOnDemand` |
| Editor usable during preparation; typed values survive | `EditorOpensWithoutWaitingForPhotoPreparation`, `LateEditorPhotosDoNotOverwriteTypedGarmentFields` |
| Late photos cannot replace another/abandoned garment | `ChangingGarmentsClearsThePreviousPhotoImmediately`, `LatePhotoPreparationCannotRestoreAnAbandonedGarmentDetail`, `ReopenedGarmentShowsOnlyItsOwnPhotosAfterOutOfOrderLoads` |
| Pending photo activation is guarded | `HeroPhotoStaysDisabledUntilCurrentPreparationCompletes`, `SwitchingTabsCannotEnableAnUnpreparedPhoto`, `PendingPhotoClickCannotOpenThePreviousGarmentAfterSelectionChanges` |
| Viewer resolves the user's chosen photo after loading | `PendingPhotoViewerUsesTheResolvedPrimaryPhoto` |
| Temporary outfit overlay does not strand pending detail | `TemporaryOutfitNavigationDoesNotStrandTheGarmentPhoto` |
| Studio consent is revalidated on detail and editor entry | `ReopeningDetailRevalidatesStudioApprovalBeforeShowingCachedPhotos`, `EditorEntryRevalidatesCompletedStudioApproval` |
| No superseded studio restored after closing the editor | `ClosingEditorDoesNotRestoreTheSupersededStudioPhoto` |
| Cancelling pending editor work does not expose or strand old photos | `CancelledEditorDoesNotExposeUnvalidatedRetainedPhotos`, `DetailPhotoValidationCompletesAfterEditorCancellation` |
| Secondary photo refresh with unchanged primary | `EditorRefreshesSecondaryDetailPhotosWhenPrimaryPathIsUnchanged` |
| Completed worker before UI continuation is safe | `PhotoWorkerCanFinishBeforeItsUiContinuation`, `EditorEntryBeforeUiApplicationDoesNotStrandTheDetailPhoto` |
| Save/laundry reload path remains lazy | `InformationReloadDoesNotPrepareHiddenRecommendations` |
| Reading/cancelled edits preserve records and outbox | `ReadingGarmentDetailsDoesNotModifyInventoryOrSynchronization` |

RED was observed for hidden recommendations, synchronous editor work, cached studio
approval, premature photo activation, wrong-garment viewer opening, default primary
viewer selection, temporary-overlay photo loss, eager reload recommendations, and
the underlying superseded studio after editor return. Corresponding fixes have
focused GREEN runs. Two existing editor smoke assertions now wait for actual photo
buttons rather than assuming asynchronous photo preparation finishes in one pump;
the original nested viewer, edit/discard, saving and close-protection checks remain.

All twelve scenarios are included in the existing manual desktop release gate.

## Targeted performance scan

Execution checklist for the six inspected source files (MainWindow.xaml.cs,
MainWindow.Editing.cs, MainWindow.Palette.cs, MainWindow.DetailTabs.cs,
PhotoBitmapLoader.cs and GalleryThumbnailStore.cs):

| Recipe | Matches |
| --- | ---: |
| Literal IndexOf without StringComparison | 0 |
| Substring | 0 |
| Literal StartsWith/EndsWith without StringComparison | 0 |
| Literal string Contains | 0 |
| Blocking Result/Wait/GetAwaiter.GetResult | 0 |
| async void declarations | 3 |
| new HttpClient | 0 |
| new JsonSerializerOptions | 0 |
| stackalloc | 1 |
| RegexOptions.Compiled | 0 |
| Unsealed / sealed class declarations | 4 / 4 |

The single stackalloc is a bounded 12-byte header outside loops. Partial WPF
declarations are not distinct unsealed leaf classes. No sealing, LINQ or string
micro-optimization was applied. Reduced bitmap/disk caches remain bounded; full
viewers keep their original resolution. Repeated preparation shares Tasks, not
multiply-consumed ValueTasks.

| Severity | Findings | Status |
| --- | ---: | --- |
| Critical hot-path blocking | 1 | Selected-photo I/O/decoding moved off dispatcher; measured above |
| Moderate unnecessary work | 2 | Hidden recommendations deferred; duplicate editor preparation removed |
| Info maintainability | 0 remaining | Detail entry is synchronous metadata; photo work uses a caught Task helper |

This is an AI-assisted targeted scan, not a comprehensive performance or security
audit; measurements and regression assertions are the supporting evidence.

## Verification and installation status

- Latest targeted editor/native scenario commands: passed; see task outputs.
- Final complete gate: exit 0, 39 `PASS: Release gate ...` blocks, including all
  twelve new garment-detail scenarios. Final line: `PASS: Desktop release gate
  completed offline-safe visual, photo, navigation and sync checks.`
  Output: `artifacts/garment-detail-speed/release-gate-final.log`.
  Command: `dotnet run --project tests/Wardrobe.App.Smoke -c Release --no-build -- "C:\Users\David\OneDrive - Digitech\OneDrive\Documentos\ChatGPT\wardrobe" --desktop-release-gate`.
- Independent read-only review identified four Important issues in the first draft,
  then additional editor-lifetime/secondary-photo races. All were reproduced RED
  and fixed with the shared-task owner design. Final static review approved the
  current diff with no remaining Important/Critical findings and no further changes
  requested. The reviewer did not build, run tests, or launch the app.
- Pre-existing test warning: CS8602 in TodayChecks.cs:183; no test/dependency upgrade
  was made to silence it.
- Prepared package: `%LOCALAPPDATA%/MiRopero/releases/2026.10.22-detail-speed`.
- Published Wardrobe.App.dll matches the tested build by SHA256:
  `5B468EF130DF6CC7A9FF27366D4166BAD394DB5255C7426BD40D587E9F471F45`.
- Package retains ImageSharp 4.1.3; no `.lic` file was published.
- Both existing shortcuts were switched and reread: desktop `Mi Ropero.lnk` and
  pinned Taskbar `Mi Ropero.lnk` target the new Wardrobe.App.exe and icon. Original
  arguments and the real catalog working directory (`.../ChatGPT/wardrobe`) are
  preserved. Original shortcuts are copied under
  `%LOCALAPPDATA%/MiRopero/backups/2026.10.22-detail-speed-shortcuts`.
- Earlier sidebar-refresh installation remains available for rollback. No real
  garment records, photos, history, synchronization tokens or cloud settings were
  changed by the installer.
- The installed executable was not launched in this session. No Wardrobe.App
  process was running at the shortcut switch; first interactive opening is for
  the user to check through the normal desktop/Taskbar icon.
- Changes are uncommitted in the existing isolated worktree; unrelated ImageSharp
  license/security work is preserved. No merge, push, cloud deploy or paid Windows
  GitHub Actions verification has been initiated for this correction.
