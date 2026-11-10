# Adaptive Outfit Learning Implementation Plan

> **For agentic workers:** Use superpowers:subagent-driven-development or superpowers:executing-plans. Execute the tasks below continuously; preserve independent review per task as requested by the user.

**Goal:** Learn from confirmed worn outfits and explicit reactions across the creator, Today and Discover, with balanced novelty.
**Architecture:** Rebuildable pure domain profile; existing synchronized WearLook data feeds it through adapters. Shared ranking and bounded candidate selection preserve quality/weather/availability before taste. No new persistence contract.
**Tech Stack:** .NET 10, C#, xUnit/VSTest, Blazor WASM, WPF compatibility build, Playwright.
**Spec:** ../specs/2026-11-09-adaptive-outfit-learning-design.md (approved).

## Global Constraints
- Uses are weaker than an explicit like; repeated dates saturate; superlikes retain intensity 2 versus 1.
- Exact dislike prevails over implicit use; generic dislike never blames individual garments.
- Plan/preview/individual wear rows cannot manufacture a worn outfit. Ignore hidden/rejected/deleted/undone looks and future dates.
- Preserve palette, locks, climate, structural quality, laundry, offline semantics and numerical coherence ratings.
- No API/database migrations, credentials, Windows workflow dispatch, production inventory mutation or installed desktop replacement.
- Never invent dates/context for existing reactions. Profile changes are derived and reversible.
- No commit or publication until verified and authorized. Work on an isolated feature branch.

## Review Focus
- A pending local real wear may learn offline; rejected or undone projection must remove it.
- Same core with coats changed cannot create three independent observations for its shared pieces.
- Historical preferences and implicit wear of the same look must not double-count independent support.
- Four-day hypothetical history affects rotation only, never taste.
- Cold start or insufficient candidate budget must remain cancellable and report partial results honestly.

### Task 1: Bounded adaptive domain profile
**Files:** OutfitTasteProfile.cs plus a focused partial for evidence/pattern extraction; RecommendationSearch.cs (context only initially); tests/Wardrobe.Domain.Tests/AdaptiveOutfitTasteTests.cs.
**Interfaces:** `RecommendationContext.WornLooks : IReadOnlyList<WearLookEntry>` defaults empty. `OutfitTasteProfile.Build(garments, preferences, wornLooks, day)` plus legacy two-argument overload. `Explain(ids): string?`, `IndependentLookCount: int` for selection/brief explanations.
- [x] Red: real wear affinity positive but weaker than like; repeated days bounded/deduplicated; exact dislike suppresses worn evidence; removed wear removes effect; future/invalid look excluded.
- [x] Red: coat-only variants do not unlock individual/core-pattern support; role color patterns distinguish reversed positions on new garments.
- [x] Implement normalized evidence per core, preserving support/superlike semantics. Existing 65/25/10 channels remain bounded; role patterns occupy the existing feature channel and never inflate its cap.
- [x] Green targeted domain profile suite; independent review.

### Task 2: Real-wear adapters and context/cache wiring
**Files:** WebCatalogMapper.cs, TodayCatalogInput.cs, web TodayOutfitService.cs, FourDayOutfitService.cs, DesktopTodayCatalog.cs and desktop recommendation-context producer; focused adapter tests.
**Interfaces:** Carry actual `WornLooks` separately from individual `History` through all consumers. Main owns RecommendationSearch.cs and OutfitComposer.Recommendations.cs; adapter worker owns the other files.
- [x] Red: map only visible valid actual looks; pending real wear accepted, conflict/rejected/undo removed; individual history and plans alone remain empty.
- [x] Implement filtered, copied inputs and deterministic fingerprints, including desktop parity. Share one mapped context per snapshot.
- [x] Green targeted mapping/forecast/Desktop tests; independent review.

### Task 3: Balanced Today and Discover selection
**Files:** TodayOutfitService.cs, TodayProposalSelector.cs, DiscoverDeckBuilder.cs; focused selector/deck tests.
**Interfaces:** Use `Build(garments,preferences,WornLooks,day)`; TodayCatalogInput exposes WornLooks. Keep existing public overloads/source origins and default behavior for callers without taste.
- [x] Red: valid known/variation/new options with distinct cores; cold start avoids duplicates; liked training shoes never beat coherent smart shoes.
- [x] Red: bounded Discover generation gives multiple anchors a chance, skips previously rated proposals and preserves source mixing/review mode/cancellation.
- [x] Implement taste-aware balanced selection; reserve novelty without lowering weather/quality tier. Brief explanations only when backed by evidence.
- [x] Green targeted Today and Discover tests; independent review.

### Task 4: Shared search/editor integration, verification and delivery
**Files:** RecommendationSearch.cs, OutfitComposer.cs, OutfitComposer.Recommendations.cs and focused ranking/cache/browser tests.
- [x] Wire new profile into whole-outfit search and slot choices; use actual WornLooks in cache invalidation. Append evidence-based explanation without changing quality scores.
- [x] Red/green: worn choices improve creator and Today ranking; new real look/undo invalidates cached alternatives, hypothetical plans do not learn; locks and palettes stay intact.
- [x] Run domain suite and affected web/Today/desktop adapter tests serially, build WPF and web, then representative Playwright offline/creator/Today/Discover flows with synthetic data.
- [x] Compare bounded search timing against baseline; no invented precision percentage or weakened performance threshold.
- [x] Independent final review; record exact results, remaining limitations and changed files. Ask any needed final delivery authorization only after the result is concrete and verified.

Verified result: ../../verification/2026-11-10-adaptive-outfit-learning.md. The user authorized commit, integration into main and publication on 2026-11-10; deployment evidence is recorded separately after the production workflow completes.

Execution record and test research live in ignored `artifacts/adaptive-learning/`; no user inventory writes.
