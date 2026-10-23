# Desktop: one skeleton, one reveal

## Requested behavior

The user clarified that a whole view must stay behind its skeleton until the last
photo has loaded. Individual images must not pop into an already visible layout.
After verification, integrate the pending desktop polish and this behavior into
`main` and push to GitHub. This is native WPF work, not a production web redesign.

## Implementation

- `PhotoBatch` retains the actual layout behind one skeleton using opacity, not
  collapsed visibility. Image loading, measurement and virtualization keep running.
- Readiness includes source-path preparation, the primary image and every image
  intersecting the viewport. Scrolling brings the next visible group through the
  same barrier; the entire catalogue is not eagerly decoded.
- Cold gallery, detail, editor, Today, outfit dashboard and garment picker use the
  shared surface. Warm cached images need no artificial delay.
- Skeleton rectangles come from the real arranged photo slots and measured
  controls. WPF image render bounds are empty before Source is assigned, so they
  cannot be used as the cold placeholder geometry.
- Latest preparation tokens and existing request guards keep stale operations
  from releasing another view. Settled file errors release the batch rather than
  leaving an endless skeleton.
- Remove the old 36-row limit: the existing serialized preparation and realized
  gallery containers already bound work; larger requested batches must finish.
- No catalogue writes, synchronization changes, full-resolution gallery loading,
  new packages, workflow modifications or continuous animation in this feature.

## Verification matrix

| Requirement | Evidence |
|---|---|
| Nothing appears until the last image settles | `AllPhotosWaitBehindOneSkeleton` |
| Skeleton matches final slots without layout movement | `SkeletonUsesFinalPhotoGeometry` |
| Cached photos do not wait unnecessarily | `CachedPhotosRevealWithoutAnArtificialDelay` |
| Missing files cannot strand the skeleton | `FailedPhotoSettlesWithoutBlockingTheBatch` |
| Stale validation and decodes cannot release new requests | `LatestPreparationOwnsTheSkeleton`, `StalePhotoDoesNotReleaseTheNewBatch` |
| Offscreen lazy images cannot deadlock the visible view | `OffscreenPhotosDoNotBlockTheVisibleBatch` |
| Partially visible frames join the batch before rendering | `PartiallyVisiblePhotoJoinsTheBatch` |
| Today waits for local ideas, never an unresolved weather request | `TodaySkeletonWaitsForItsLocalIdeasBeforeRevealingTheView`, `TodaySkeletonDoesNotWaitForRemoteWeather` |
| Native detail waits for primary and secondary images together | `WholeDetailWaitsForPrimaryAndSecondaryPhotos`, `WholeDetailRevealsOnlyAfterEveryThumbnailIsReady` |
| More than 36 requested rows finish | `WholeGalleryBatchPreparesEveryRequestedPhotoBeyondThirtySix` |

Final native gate: `dotnet run --project tests/Wardrobe.App.Smoke -c Release
--no-build -- <workspace> --desktop-release-gate` exited 0 with 47 passing gate
blocks and the final completion marker. Log: ignored local artifact
`artifacts/visual-polish/skeleton-release-gate.log`. The existing nullable warning
CS8602 in `TodayChecks.cs:183` remains; it is not suppressed.

An additional full domain run (`dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj
-c Release --logger "trx;LogFileName=desktop-atomic-skeleton-domain.trx"
--results-directory artifacts/visual-polish/domain-tests`) built successfully but
reported 544 passed, 2 failed, 0 skipped (546 total). Failures are
`StyleReviewCliApplyRequiresConfirmationAndHasVerifiedPreChangeBackup` and
`StyleReviewCliStaleCheckDoesNotWriteAndUnknownEmptyIsPending`. Both invoke `apply`
while the installed `Wardrobe.App` process is running; `StyleReviewCli.Run`
explicitly refuses any apply in that situation. Do not weaken the protection or
skip these tests. Rerun with the user's app closed before committing/merging.

Follow-up after the user confirmed Mi Ropero was closed: reran the complete domain
suite with `-c Release --no-build`, logger
`trx;LogFileName=desktop-atomic-skeleton-domain-closed.trx` and the same results
directory. Exit 0: **Passed: 546, Failed: 0, Skipped: 0**. The two tests above were
not modified, skipped or bypassed. Their existing safety protection is retained.

The complete native gate was also rerun with the installed app closed: exit 0,
47 passing gate blocks, final completion marker present. Fresh log:
`artifacts/visual-polish/skeleton-release-gate-closed.log`. The prepared package
`2026.10.23-atomic-skeleton` matches all five tested desktop DLLs and contains no
license files. The installed executable is not launched by the verification.

Synthetic fixtures use temporary inventories, not the user's real catalogue. A native
offscreen check does not establish installed-process startup speed or iPhone UI
behavior.

The independent reviewer was dispatched but could not finish because its service
reported a usage limit. Its incomplete result is not presented as an approval.

## Integration boundaries

Integration includes the previously verified local desktop detail-speed, visual
polish and ImageSharp 4.1.3 changes, rather than reverting those installed fixes.
`Directory.Build.props` contains only generic MSBuild/environment references;
the license itself remains outside Git and the published package. No license is
uploaded to GitHub secrets in this task. A clean runner needs its own private
license provisioned before manually running the full Release workflow. The
automatic Vercel web project does not reference `Wardrobe.Media`. Workflow files
and PostgreSQL tests are unchanged, and no manual Windows Actions run is started.

The running installed application is not closed or replaced without the user's
confirmation. Previous releases and local wardrobe data are preserved.
