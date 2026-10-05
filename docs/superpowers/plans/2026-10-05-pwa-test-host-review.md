# PWA test-host startup and cleanup review

## Scope

Repair the intermittent Windows verification failure from GitHub Actions run
`37294641003` on commit `82c307b`. Keep the existing functional assertions and
all browser tests enabled. No application features, account data, credentials,
deployment configuration or provider settings are changed.

## Evidence and diagnosis

The failed run passed 628 of 630 tests. Both failures ended in
`PublishedPwaHost.StartAsync` cleanup with an `UnauthorizedAccessException`
on `AWSSDK.Core.dll`, hiding the original startup error.

Controlled reproductions established:

- A real local HTTP server taking longer than the two-second per-request
  health timeout aborted startup, even inside the existing thirty-second
  readiness window.
- An exited child with asynchronous redirected output readers produced
  "Cannot mix synchronous and asynchronous operation" when health handling
  tried to read `StandardError` again.
- Forcing a startup failure after a real published API became healthy left
  that child running and reproduced the exact DLL access-denied exception.
- A secondary cleanup exception replaced the original startup exception.

The initial error in the historical GitHub run was masked and therefore
cannot be identified with certainty from that run alone.

## Correction

`PublishedPwaHost` retries timed-out health requests within its existing
bounded readiness loop. It reports captured child output without mixing
redirected stream readers. Both disposal and failed startup stop, await and
dispose the owned child before removing its GUID-scoped temporary directory.

Failed startup rethrows the same original exception. Secondary process and
directory cleanup failures, the temporary directory and server diagnostics
are retained in exception `Data`. If the child cannot be terminated, its
temporary directory is preserved rather than deleted underneath it.

The only added injection seams are inside this test utility, not application
code. Lifecycle regressions run non-parallel with the existing published
browser fixtures to avoid concurrent writes to shared publish intermediates.

## Independent review follow-up

A read-only reviewer identified that `WaitForExitAsync` can continue waiting
for redirected output EOF after the parent exits, when a surviving descendant
inherits those pipes. This was then reproduced with an owned real Node child.
See the [.NET implementation](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/System.Diagnostics.Process/src/System/Diagnostics/Process.cs#L1367-L1468).

Three further RED-to-GREEN regressions cover inherited-output readiness,
inherited-output cleanup and an in-flight HTTP request crossing its budget.
Cancellation now bounds the whole readiness path to thirty seconds and
process/output cleanup to five seconds. Partial captured diagnostics remain
available. If output draining cannot finish, cleanup records its failure and
preserves the temporary directory; it closes its own readers when the child
has already exited.

The reviewer also recommended a direct repeated-normal-disposal regression
as non-blocking coverage. That remains deferred; normal disposal is exercised
by all existing published browser fixtures. Concurrent callers and separate
runner processes sharing one build directory are not part of this fixture's
ownership contract. Native desktop changes, Hoy, provider settings and
application behavior were excluded from this review and remain untouched.

## Verification

- All seven new regressions were observed failing for their intended defect
  before the corresponding fix.
- The four regressions plus the two originally failing browser tests passed:
  **6/6**.
- The three review regressions plus both readiness/exit regressions passed
  in a separate controlled run: **5/5**.
- Release solution build passed with **zero warnings and zero errors**.
- Vercel packaging passed **4/4**; both JavaScript syntax checks passed.
- Standard desktop `--style-check` passed using only a synthetic inventory.
- Full Release solution suite on the final code passed **637/637**, with
  zero failed or omitted tests: Contracts 10, Domain 291, API 81, Web 255.
  This fresh run includes all seven lifecycle regressions and all existing
  published-browser tests, including both historical GitHub failures.

The earlier 634-test suite also passed but is not used as evidence for the
subsequent bounded-wait fix. Final TRX files are in `FinalResults`.

Local evidence is stored under
`.superpowers/sdd/2026-10-05-pwa-host-startup-fix/`.

## Integration

Merge/push requires explicit approval. A past failed workflow is not rewritten
by a local fix: a new GitHub run must verify the integrated commit separately.
