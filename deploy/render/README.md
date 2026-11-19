# Render API + Supabase

`render.yaml` describes one Docker web service using the repository's existing `deploy/oracle-free/Dockerfile`. Its Docker context is the repository root because the Dockerfile copies the shared `src/` tree. The container listens on port 8080; the Blueprint sets Render's `PORT` to the same value and checks `/health`. No persistent Render disk is configured: production media must use the private Supabase S3 bucket.

## Prepare Supabase first

1. Create a Supabase project and note its region and project reference. Keep the project and Render service in nearby regions where possible.
2. In Supabase **Connect**, copy the **Session pooler** PostgreSQL connection string (shared pooler, port 5432) and use SSL (`sslmode=require`). Do not use the direct IPv6-only hostname for this Render Free setup.
3. Create a private Storage bucket. Do not enable public access or public object URLs.
4. In Storage S3 configuration, copy the endpoint and region and generate server-side S3 access keys. The endpoint format is `https://<project-ref>.storage.supabase.co/storage/v1/s3`; use the exact values shown in the project dashboard. These service keys bypass Storage RLS and must remain only in Render.

## Create the Render service

Connect the private Git repository to Render and create a Blueprint from `deploy/render/render.yaml`. During initial Blueprint creation, provide the variables marked `sync: false` in the Render Dashboard. Render prompts for these on initial creation; future new secret values must be updated in the dashboard. Never commit or paste them into source control or chat.

Set the final Vercel production host before entering passkey values:

- `Passkeys__Domain`: hostname only, no scheme or path.
- `Passkeys__Origin`: exact production origin including `https://`, no trailing path.
- `Security__BootstrapTokenHash`: the PBKDF2 hash, never the one-time bootstrap token in clear text. The existing helper `deploy/oracle-free/create-secrets.sh` creates this hash and prints the one-time token; it also creates a local `.env`, so keep that ignored file private and do not upload it.
- `ConnectionStrings__Wardrobe`: Session Pooler string from Supabase, with password and SSL requirement.
- `Storage__S3__Bucket`, `Storage__S3__Region`, `Storage__S3__ServiceUrl`, `AWS_ACCESS_KEY_ID`, and `AWS_SECRET_ACCESS_KEY`: values from the private bucket's S3 settings.

The Blueprint keeps `Database__ApplyMigrationsOnStart=false`. Do not change it until the project, connection string, and backup have been verified. Do not run catalog sync as part of creating this service. Render Free can spin down after inactivity; the first request may be delayed. The local desktop catalog remains unchanged by this setup.

## Verify the production container

To enable the optional daily web push notification, follow [the reminder setup](today-reminders.md).

The Alpine runtime installs `tzdata`: the API validates `Europe/Madrid` at startup and needs the real winter/summer timezone rules. Do not replace that zone with UTC or a fixed offset to hide a missing runtime dependency.

Run `node --test deploy/oracle-free/runtime.test.mjs` from the repository root with Docker running. This builds the real production Dockerfile, starts the API with disposable SQLite/filesystem storage, checks `/health`, and verifies Madrid's January/July offsets. It needs no production credentials and removes only its own named test container/image. The Linux CI job runs the same check.
