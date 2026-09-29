# Vercel static PWA

This packages the published Blazor WebAssembly client as Vercel Build Output API v3. The .NET API is not run on Vercel: `/api/*` and `/health` are proxied to the HTTPS Render origin, rewrite caching is explicitly disabled (including on newer Vercel projects), responses are marked `Cache-Control: no-store`, static files are served from the filesystem, and remaining navigation paths fall back to `index.html`.

## Build and test locally

From the repository root in PowerShell:

```powershell
node --test deploy/vercel/build.test.mjs
$env:WARDROBE_API_ORIGIN = 'https://your-api.onrender.com'
node deploy/vercel/build.mjs
```

`WARDROBE_API_ORIGIN` must be the final HTTPS API origin only: no path, credentials, query string, or fragment. The build publishes `src/Wardrobe.Api/Wardrobe.Api.csproj` into a temporary directory and copies only its `wwwroot` into `deploy/vercel/.vercel/output/static`. It writes the Vercel routing configuration to `.vercel/output/config.json`; local databases, the clothing catalog, server assemblies, and provider credentials are not copied. The generated output is ignored by Git.

## Link and deploy after provider setup

Choose the permanent Vercel hostname first, then set `Passkeys:Domain` and `Passkeys:Origin` on Render to match it. Configure Render and Supabase using [the cloud setup guide](../../docs/cloud-configuration.md); do not deploy this client against a production API until its origin, database, private bucket, and migrations have been checked.

For a manual production deployment, authenticate and link this folder interactively, then build against the real Render origin and use an explicit production deployment:

```powershell
npx vercel login
npx vercel link --cwd deploy/vercel
$env:WARDROBE_API_ORIGIN = 'https://your-api.onrender.com'
node deploy/vercel/build.mjs
npx vercel deploy --prod --prebuilt --cwd deploy/vercel
```

Do not use a preview deployment with the production API: a preview hostname is not the registered passkey origin and has no separate staging backend. Never place Supabase, S3, bootstrap, or passkey secrets in Vercel build variables or client assets. The automated production workflow is documented in the repository's GitHub Actions setup after its project IDs and deployment secrets are configured.

The automated workflow runs only on pushes to `master` or a manual dispatch from `master`, and both paths deploy production. If the private repository later uses a different production branch, update `.github/workflows/vercel-deploy.yml` before relying on push deployments. Add `VERCEL_ORG_ID`, `VERCEL_PROJECT_ID`, and `WARDROBE_API_ORIGIN` as GitHub Actions variables, and `VERCEL_TOKEN` as a GitHub Actions secret. The workflow does not create preview deployments.
