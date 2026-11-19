# Avisos de Ideas para hoy

1. Genera un par VAPID P-256 y un secreto aleatorio para el programador. Guarda en Supabase Vault `wardrobe_today_public_key`, `wardrobe_today_private_key`, `wardrobe_today_subject` (un `mailto:` de contacto real o la URL HTTPS de la app) y `wardrobe_today_dispatch_secret`. El backend lee esas cuatro entradas mediante su conexión privada durante el arranque. Conserva el par VAPID entre despliegues para que sigan funcionando las suscripciones.

   También admite las variables de Render `TodayPush__PublicKey`, `TodayPush__PrivateKey`, `TodayPush__Subject` y `TodayPush__DispatchSecret`. Si existe alguna de ellas, se utiliza la configuración explícita de Render y deben estar completas las cuatro.
2. Aplica a Supabase la migración `AddTodayPushReminders` mediante el proceso habitual de producción. Genera el SQL incremental desde la última migración aplicada. Por ejemplo, si es `AddPasswordAccess`:

   ```powershell
   dotnet ef migrations script AddPasswordAccess AddTodayPushReminders --idempotent --project src/Wardrobe.Api/Wardrobe.Api.csproj --context WardrobeDbContext --output artifacts/today-reminder.sql
   ```

3. Habilita Cron y `pg_net` en Supabase. En Vault crea `wardrobe_today_dispatch_url` con la URL HTTPS del API terminada en `/api/today-reminder/dispatch`. El programador utiliza `wardrobe_today_dispatch_secret` para autenticar esa llamada. Si configuraste las variables de Render, usa el mismo valor que `TodayPush__DispatchSecret`. `pg_net` mantiene la cabecera temporalmente en la cola de la base de datos.
4. Tras desplegar el API, ejecuta [today-reminder-cron.sql](today-reminder-cron.sql). Cada cinco minutos comprueba si hay avisos vencidos antes de llamar a Render. Para detener la tarea, usa `SELECT cron.unschedule('mi-ropero-today-reminder');` en Supabase.
5. En el iPhone, abre Mi Ropero desde su icono en la pantalla de inicio. En **Ajustes → Notificaciones**, activa el aviso y pulsa **Enviar prueba**. Comprueba que al tocar la notificación se abre Inicio. Para verificar el envío diario, elige una hora cercana en un día en el que todavía no hayas registrado un outfit.

El aviso usa la zona horaria del dispositivo al guardar. Al cambiar de zona, vuelve a guardar la hora para usar la zona nueva. Si se registró un outfit hoy, sincronízalo para que el servidor pueda omitir el aviso. El envío puede tardar unos minutos desde la hora elegida.

## Generar claves localmente

Este ejemplo para PowerShell escribe los valores en `artifacts/today-push.local.json`, que está ignorado por Git. Guarda el archivo en un lugar privado hasta terminar la configuración.

```powershell
@'
import { generateKeyPairSync, randomBytes } from 'node:crypto';
import { mkdirSync, writeFileSync } from 'node:fs';

const { privateKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' });
const { x, y, d } = privateKey.export({ format: 'jwk' });
const publicKey = Buffer.concat([Buffer.from([4]), Buffer.from(x, 'base64url'), Buffer.from(y, 'base64url')]);
mkdirSync('artifacts', { recursive: true });
writeFileSync('artifacts/today-push.local.json', JSON.stringify({
  TodayPush__PublicKey: publicKey.toString('base64url'),
  TodayPush__PrivateKey: d,
  TodayPush__DispatchSecret: randomBytes(32).toString('base64url')
}, null, 2), { flag: 'wx' });
'@ | node --input-type=module -
```

[Web Push en iPhone](https://webkit.org/blog/13878/) · [Supabase Cron](https://supabase.com/docs/guides/cron) · [Vault y pg_net](https://supabase.com/docs/guides/functions/schedule-functions)
