# Desktop visual polish — 2026-10-23

## Scope

Native WPF presentation changes from the approved marked screenshots, including
shared modern scrollbars. Existing asynchronous photo preparation, reduced-image
cache, recommendation ordering, synchronization protocol and laundry policy are
retained. Worktree: `codex/desktop-modernization`, base
`b86a715f52378f90e400f8c8dc0488dad7345e2c`. No Wardrobe Git publication is authorized
by this task. Existing unrelated license/security work remains untouched.

## Delivered behavior and native evidence

| Requirement | Evidence |
| --- | --- |
| Slim vertical/horizontal bars with usable native dragging | `SlimScrollbarsRetainNativeThumbDraggingInBothOrientations`, `SlimScrollbarsRetainNativeTrackAndPageScrolling`, `SlimScrollbarsPreserveMouseWheelScrolling`, `SlimScrollbarsKeepAUsableThumbForVeryLongContent` |
| Visual gallery density, settings synchronization and quiet favorite controls | `GalleryDensityUsesSegmentedChoices`, `GalleryDensityChoicesFollowSettingsChanges`, `GalleryQuietStarsRetainKeyboardAccess`, `GalleryAlwaysShowsAnExistingFavoriteStar`, `GallerySelectionExposesTheFavoriteAction` |
| Larger garment hero, horizontal thumbnails, clear primary actions and quick facts | `GarmentDetailsUseLargeHeroHorizontalThumbnailsAndAccessibleActions`, `GarmentDetailsKeepThumbnailsInASingleHorizontalStrip`, `PolishedDetailsRetainCompleteFactsAndContextualEditing` |
| Activity tab and narrow, resizable-sidebar access | `GarmentActivityTabIsNotHiddenByTheOutfitTab`; `GarmentDetailActionsRemainAccessibleWithWideSidebar_600_GarmentInformationTab` and the corresponding three tabs / outfit / wear / edit assertions at both 600 and 720 DIP sidebar widths |
| Focused harmony selection and compact outfit cards | `PickerShowsOnlyTheChosenStrategyWithoutDuplicateHeaders`, `PickerStrategyChoiceShowsOnlyMatchingCandidates`, `PolishedPickerChoosesTheActualVisibleGarment`, `PolishedPickerRetainsAllStrategyComparison`, `ComposerContextKeepsChosenPhotosCompact`, `ComposerContextCardsDoNotStretchToFillAnOtherwiseEmptyPane` |
| Manual selection, empty search, responsive composition and cancellation retain the draft | `PolishedPickerUsesCompactCardsAndRetainsTheManualCatalog`, `PolishedPickerKeepsEmptySearchResultsHonest`, `CancellingTheSplitPickerReturnsFocusAndKeepsTheDraft`, `ChoosingFromTheSplitPickerChangesOnlyTheTargetSlotAndRestoresTheEditor`, `ComposerLayoutAndPickerCancellationDoNotSaveOrQueueChanges` |
| Compact Today weather/actions and keyboard-compatible occasion controls | `TodayUsesCompactWeatherAndQuickActions`, `TodayQuickActionsUseOneLabelEach`, `TodayOccasionChoicesFollowExistingPreferenceChanges`, `TodayOccasionChangesWithoutDependingOnPointerClicks` |
| A selected location is retained when offline without a forecast | `TodayPreservesAnOfflineLocationAndExplainsMissingWeather` |
| Use an unsaved Today outfit only after explicit confirmation | `TodayOffersWearWithoutSavingTheSuggestedOutfit`, `TodayWearWaitsForExplicitConfirmation`, `CancellingTodayWearChangesNeitherInventoryNorOutbox`, `TodayWearRecordsTheExactLookWithoutCreatingASavedOutfit` |
| Existing atomic usage and frequent-wash policy, without duplicate operations | `TodayWearKeepsExistingFrequentWashPolicyAndDoesNotWashShoes`, `RepeatingAnUnsavedLookDoesNotDuplicateUsageOrSyncOperations`, `UnsavedLookWithAnUnavailableGarmentRollsBackEveryPiece`, `SuspendedTodayCannotRecordUsageFromAnOldConfirmation` |
| Navigation does not mutate the catalog or create an implicit production window | `VisualPolishNavigationDoesNotChangeGarmentsOrOutbox`, `VisualPolishDoesNotOpenAnImplicitProductionWindow` |

## Decisions and review

- The approved Today screenshot explicitly included both use and adjustment.
  `RecordLookWear` is a small wrapper around the existing strict, transactional
  `RecordUsage`; it does not save a temporary outfit, loop per garment, change the
  synchronization envelope, or broaden automatic laundry categories.
- Independent read-only review found two Important issues: narrow detail access
  and suppression of an offline forecast status. Both were reproduced by new
  failing assertions and corrected. The reviewer subsequently reported readiness
  including the unsaved-use path. No execution or live-data inspection was
  delegated to that reviewer.
- Native capture inspection also found a singleton composition card stretching
  to the entire pane. An actual-height regression failed before top alignment
  was added and passed after it.
- The test harness now drains WPF's queued application startup before loading
  production XAML. Otherwise even an explicit isolated fixture can open an
  additional default MainWindow. This change is test-only; production startup is
  unchanged. Tests run with generated data or disposable catalog copies.
- The quiet-star test initially encountered the real cursor because the XAML
  CenterScreen setting overrode the test's Left/Top. The new visual fixture uses
  explicit Manual startup, forced initial test dimensions, and waits for actual
  resized widths. Its quiet-state assertion is not relaxed to accept hover.
- Old test assumptions about an always-visible complete facts block and a
  string-only calendar caption were adapted to the approved quick-facts and
  disclosure layout. Full-facts identity, editing, laundry and calendar navigation
  checks are retained rather than skipped.

## Commands and artifacts

All commands use the existing custom native smoke executable, not `dotnet test`.

```powershell
dotnet run --project tests/Wardrobe.App.Smoke -c Release --no-build -- --visual-polish-check scrollbars
# Repeat for gallery, detail, picker and today.
dotnet run --project tests/Wardrobe.App.Smoke -c Release --no-build -- --today-wear-check
dotnet run --project tests/Wardrobe.App.Smoke -c Release --no-build -- artifacts/visual-polish/composer --composer-layout-check
dotnet run --project tests/Wardrobe.App.Smoke -c Release --no-build -- "C:\Users\David\OneDrive - Digitech\OneDrive\Documentos\ChatGPT\wardrobe" --desktop-release-gate
```

Targeted visual, composer, Today usage, native gallery, contextual editor and
offline sync checks have exited 0. The final complete release gate exited 0:
45 release-check blocks, concluding with
`PASS: Desktop release gate completed offline-safe visual, photo, navigation and sync checks.`

## Local installation

- Published to `C:\Users\David\AppData\Local\MiRopero\releases\2026.10.23-visual-polish`.
- The App, Persistence, Today, Media and DesktopSync DLLs match the final tested
  smoke output by SHA256. App hash:
  `21A1F5DF3543F46192ECDB2885301192ACBE5400EF06DBB578802743932A3BE4`.
- Both existing shortcuts were switched and reread: desktop `Mi Ropero.lnk`
  and the pinned Taskbar shortcut. Arguments are preserved and the working
  directory remains the real `...\ChatGPT\wardrobe` catalog workspace.
- Shortcut backups are under
  `C:\Users\David\AppData\Local\MiRopero\backups\2026.10.23-visual-polish-shortcuts`.
  The old detail-speed release is retained. No wardrobe records, photos, tokens,
  weather consent, history or server settings were changed by installation.
- The user confirmed the app was closed; no Wardrobe.App process was running
  at the switch. The installed executable was not launched by the agent.
- ImageSharp remains 4.1.3; no `.lic` file is included in the package.
- Application source changes remain uncommitted in the isolated worktree.

Native captures are under `artifacts/visual-polish/captures`, made from an
isolated catalog copy with empty secure-session storage and offline weather.
The private review gallery retains the original screenshots and the approved
annotation page. Current screenshots are not AI-generated mockups.

The updated owner-private gallery was published successfully from its separate
source repository commit `9574335071d437215e07801d73f3559fda563f3b`:
https://mi-ropero-capturas-escritorio-octubre-2026.shadycrane258.chatgpt.site/resultado
This is only a screenshot review artifact, not the Wardrobe production web app.
The signed-in browser showed the final installed-version notice and before/after
controls at that URL; sharing remains unchanged (owner only).

## Limitations

- These are native offscreen/layout checks, not an interactive launch or startup
  benchmark of the installed executable. No new claim about installed-process
  speed or memory is made.
- High-contrast behavior is present in the template but was not toggled in the
  operating system. Thumb dragging tests exercise the actual WPF routed drag
  handler, not a physical pointer drag by a person.
- The gallery's before/after and zoom controls were checked in the local browser;
  physical iPhone Safari testing was not performed.
- Existing CS8602 in `TodayChecks.cs` is not hidden or fixed by this presentation
  task. No paid Windows CI run, merge, push or Wardrobe cloud deployment is used.
