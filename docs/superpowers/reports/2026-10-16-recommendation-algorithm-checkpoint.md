# Recommendation algorithm checkpoint — 2026-10-16

Branch: `codex/recommendation-quality`, uncommitted over `43767f8`. Not merged or published. No production inventory, photos or installed desktop files changed. No workflow changes, Windows CI, Docker or production database tests.

## Implemented locally

- Joint search ranks complete outfits using the shared quality evaluator, known style affinity, exact outfit preferences and wear history. Preserves palette mode, locks and protected empty slots; all real garment identities remain candidates.
- Exact full-outfit rotation with explicit exhaustion/reset. Bounded preparation/traversal/ranking and cancellation; interrupted work is not reported as no matches.
- New-outfit web route creates suggestions asynchronously. Variations work on a snapshot and reject stale selection/catalog results before mutation. Wear actions, including already-open confirmations, cannot write during a variation.
- Shared Today service and web/desktop adapters use the new engine, prefer suitable weather layers before preferences, and diversify bottoms/shoes without treating coat-only differences as new ideas.
- Today uses revalidated weather snapshots and batch-level partial status. Busy/status-only weather changes do not invalidate valid results.
- Per-context candidate cache includes wardrobe, history, preferences, occupancy/locks and budget; manual choices/reset clear it. Unknown/moving references bypass fixed-reference palette pruning.

## Fresh verification

Commands below were run from this worktree, with results under `.superpowers/sdd/2026-10-15-outfit-recommendation-quality/tests`.

```powershell
dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --no-restore --logger 'trx;LogFileName=domain-current-algorithm-final.trx' --results-directory .superpowers/sdd/2026-10-15-outfit-recommendation-quality/tests -v quiet
dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName!~Published' --logger 'trx;LogFileName=web-current-algorithm-final.trx' --results-directory .superpowers/sdd/2026-10-15-outfit-recommendation-quality/tests -v quiet
dotnet build src/Wardrobe.App/Wardrobe.App.csproj -c Release --no-restore -v quiet
```

| Scope | Observed result |
|---|---|
| Full Domain | Passed: 543, Failed: 0, Skipped: 0 |
| Web non-Published tests only | Passed: 546, Failed: 0, Skipped: 0 |
| Desktop build | Exit 0; 15 existing dependency-audit warnings |

Earlier targeted Chromium coverage in `async-pruning-and-wear.trx`: 13 passed, 0 failed, including selective change/undo/offline-save and delayed wear-write mutation guards. It predates the final cache/budget changes, so it is not a full current-browser certification.

Current browser/performance command:

```powershell
dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter 'FullyQualifiedName~PublishedThousandGarmentCoatSearchRemainsResponsive|FullyQualifiedName~RecommendationEditorFlowTests' --logger 'trx;LogFileName=interactive-budget-browser.trx' --results-directory .superpowers/sdd/2026-10-15-outfit-recommendation-quality/tests -v quiet
```

Observed: Passed: 6, Failed: 1, Skipped: 0. All 1000-garment variations completed, but warmed p95 was **983.3 ms**, failing the unchanged **500 ms** target. Current timing artifact: `artifacts/style-search-browser-timing.txt`. Earlier copies of that artifact were stale and were not counted as current evidence. No threshold was weakened.

Important regression names: `EquivalentGarmentsRotateBeforeRepeating`, `KnownFootwearCoherenceWinsOverLikedTrainingLook`, `PreferenceCannotOverrideLaundry`, `CoolEveningLayerWinsOverLikedLayerlessOutfit`, `NewManualChoiceWinsOverAnInFlightVariation`, `ChangedHostCatalogPreventsPublishingAnOldSuggestion`, `RemovingAnOptionalCoatCannotReuseItsCachedCandidates`, `ChangedPreferenceInvalidatesCachedRanking`.

## Remaining gates

- Profile warmed snapshot/key/cloning/render costs before further performance changes. Do not call the 1000-garment gate passing or replace it with timing from a prior release.
- Finish shared-evaluator feedback, optional attribute editing and reversible preference controls (approved plan Tasks 5/7), plus desktop parity and final compatibility/release checks.
- Complete current end-to-end browser verification and independent final review. Existing dependency vulnerabilities remain out of this change's scope.
- Ask for commit/merge/publication authorization at the plan's delivery gate. No release authority is inferred from the earlier completed foundation release.

Independent read-only reviews closed the concrete core, weather, cache and editor race findings. Reviewers did not execute tests or certify the whole plan. All pass counts above come from parent-executed commands.

## Incremental release follow-up

The user subsequently requested merge and publication after the performance limitation and unfinished plan were disclosed. This authorizes the current incremental release, not a claim that the full plan or the 500 ms objective is complete.

Release review additionally corrected Today ranking to prefer coherent footwear before preference/history, moved the remaining interactive weather-enrichment and garment-detail creation paths to cancellable asynchronous search, and restored keyboard focus after variation. New regressions verified stale-edit rejection and weather enrichment without persistence. The focused red/green run finished with 5 passed, 0 failed; the final domain run finished with 543 passed, 0 failed, API with 199 passed, contracts with 37 passed, and deployment Node checks with 9 passed. Desktop Release compilation completed without errors; no installed desktop application was replaced.

Final browser-suite results and the release boundaries are recorded in [the release note](../../releases/2026-10-16-contextual-outfit-recommendations.md). The known performance assertion remains unchanged.
