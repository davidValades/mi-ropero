-- Run as the project database administrator after applying AddTodayPushReminders.
-- Requires Supabase Cron, pg_net, and both Vault entries described in today-reminders.md.
SELECT cron.schedule(
    'mi-ropero-today-reminder',
    '*/5 * * * *',
    $job$
        SELECT net.http_post(
            url := (SELECT decrypted_secret FROM vault.decrypted_secrets WHERE name = 'wardrobe_today_dispatch_url'),
            headers := jsonb_build_object(
                'Authorization', 'Bearer ' || (SELECT decrypted_secret FROM vault.decrypted_secrets WHERE name = 'wardrobe_today_dispatch_secret'),
                'Content-Type', 'application/json'
            ),
            body := '{}'::jsonb,
            timeout_milliseconds := 90000
        )
        WHERE EXISTS (
            SELECT 1
            FROM public."TodayPushReminders" AS reminder
            JOIN public."Devices" AS device ON device."Id" = reminder."DeviceId"
            WHERE reminder."NextDueUnixSeconds" <= floor(extract(epoch FROM now()))::bigint
              AND reminder."Endpoint" <> ''
              AND device."RevokedAtUtc" IS NULL
        );
    $job$
);
