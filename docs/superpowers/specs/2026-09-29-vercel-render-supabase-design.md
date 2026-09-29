# Despliegue Vercel + Render + Supabase

## Objetivo

Preparar el ropero para publicar su PWA en Vercel, ejecutar la API .NET existente en Render y usar Supabase para PostgreSQL y fotos privadas, manteniendo el uso offline y la autenticación por passkey de un solo propietario.

## Diseño aprobado

```text
Navegador / PWA
      │ mismo origen HTTPS: dominio estable de Vercel
      ├── archivos estáticos y service worker ──> Vercel CDN
      └── /api/* y /health ──rewrite/proxy──> API .NET en Render
                                                  ├── PostgreSQL ──> Supabase Session Pooler
                                                  └── fotos privadas ──S3──> Supabase Storage
```

Vercel servirá solamente los archivos estáticos del cliente Blazor WebAssembly. El proyecto .NET no se ejecutará como función de Vercel. Las rutas `/api/*` y `/health` se reescribirán al origen HTTPS de la API en Render sin cambiar la URL que ve el navegador. El fallback de rutas de la PWA apuntará al `index.html` estático y no debe interceptar las rutas de API ni los recursos existentes.

La API conservará su implementación, los contratos actuales, PostgreSQL con EF Core, sesiones propias y verificación WebAuthn con Fido2. Se reutilizará el contenedor Docker actual en Render. No se implementará CORS para el cliente web: navegador y API se comunicarán bajo el origen de Vercel mediante el proxy.

## Sesiones y passkeys

- El origen HTTPS estable de producción será el origen visible en Vercel; `Passkeys:Origin` debe coincidir exactamente y `Passkeys:Domain` será su hostname/RP ID.
- Se conservarán las cookies de sesión `HttpOnly`, `Secure`, `SameSite=Strict`, host-only y con `Path=/`. Al ser las llamadas same-origin, el navegador las enviará al proxy y Vercel las reenviará a Render.
- El dominio de producción debe decidirse antes del alta de passkey y de instalar la PWA en los dispositivos. Cambiar de hostname más adelante puede invalidar credenciales WebAuthn y deja el almacenamiento offline del navegador en otro origen.
- No se enviarán tokens, bootstrap secrets, códigos de recuperación, claves de Supabase ni credenciales S3 a Vercel como variables del cliente o al bundle estático.
- Los deployments de preview no recibirán secretos ni se considerarán origen válido de passkeys de producción.

## Datos y almacenamiento

- La API seguirá usando Npgsql/EF Core con el esquema existente; Supabase alojará PostgreSQL administrado. Como Render Free tiene conectividad IPv4 y el backend es persistente, se usará la cadena **Session Pooler** de Supabase con SSL, obtenida del Dashboard. No se sustituirá el acceso API privado por consultas directas desde el navegador ni se expondrá la contraseña de base de datos.
- Supabase Storage tendrá un bucket privado. La API seguirá validando la sesión de dispositivo, dueño y SHA-256 y seguirá siendo la única que lee o escribe objetos.
- Se configurará el adaptador S3 existente para el endpoint S3 de Storage, el bucket y región del proyecto, `ForcePathStyle=true` cuando se utilice un endpoint S3 personalizado y credenciales S3 solo en variables secretas de Render. Las claves S3 de servicio tienen acceso amplio y nunca irán al cliente.
- Se conservará el formato WebP para las nuevas fotos, compatible con los endpoints existentes. Los JPEG ya guardados no se convertirán en esta tarea.
- Las migraciones de esquema se habilitarán únicamente en el servicio Render y solo tras comprobar que la cadena apunta al proyecto Supabase correcto. La configuración local SQLite y las bases de datos ajenas al despliegue quedan fuera del alcance.

## Construcción y configuración del despliegue

- La salida estática se construirá con .NET 10 desde la solución y se preparará para el Build Output API/CLI de Vercel, de modo que Vercel no necesite compilar código .NET en su runtime. La publicación no incluirá base local, fotos locales, secretos ni archivos de configuración de desarrollo.
- Render compilará y ejecutará la API desde el Dockerfile existente. Sus valores sensibles se inyectarán desde Environment Groups/Secrets; no se añadirá ningún valor real al repositorio.
- Se añadirán plantillas sin secretos, instrucciones reproducibles y comprobaciones para URL del API, rutas proxy, hostname de passkey, PostgreSQL, almacenamiento privado, health check y migraciones.
- La publicación automática necesitará enlazar el repositorio a Vercel y Render. El checkout actual no tiene remoto Git; no se creará ni publicará un repositorio, ni se conectará una cuenta externa, sin autorización y destino concreto del usuario. El camino CLI seguirá disponible si no se configura CI.

## Disponibilidad y límites aceptados

La primera etapa podrá usar planes gratuitos para validar el flujo. Render Free puede suspender la API tras 15 minutos sin tráfico y tardar aproximadamente un minuto en reactivarse; Supabase Free puede pausar proyectos tras una semana de inactividad y tiene cuotas de almacenamiento/tráfico. En ese estado el cliente offline seguirá utilizable, pero la primera sincronización puede tardar o requerir reactivar Supabase. Estos planes se tratan como prueba personal, no como disponibilidad garantizada. No se configurarán pings para eludir límites de inactividad.

## Alternativas consideradas

1. **Elegida: Vercel como PWA/proxy, Render para la API, Supabase para datos y medios.** Conserva .NET, los contratos y cookies same-origin; requiere empaquetar la salida Blazor estática y configurar el proxy.
2. **Vercel con API reescrita a funciones/Edge Functions.** Reduce proveedores de ejecución, pero fuerza una reescritura grande de identidad, sesiones, sincronización, medios y contratos .NET; se descarta por riesgo y alcance.
3. **Render para PWA y API, Supabase para datos y medios.** Simplifica el origen y la build, pero abandona Vercel, una elección solicitada por el usuario; queda como alternativa si la publicación estática de Blazor resulta inviable.

## Manejo de fallos y privacidad

- El proxy no cacheará `/api/*`, `/health`, respuestas de sesión ni transferencias multimedia. La caché del CDN se limitará a archivos versionados e inmutables del cliente.
- Un error de API o Supabase no borrará ni invalidará el estado local, el outbox ni el cache offline. Los errores conservarán el comportamiento actual de conexión requerida/sincronización pendiente.
- Los buckets permanecerán privados; no se publicarán URLs de objetos permanentes. Se mantendrán autenticación, hash de medios, idempotencia de sync y secretos exclusivamente en servidor.
- La configuración de producción permanecerá separada de las plantillas y tests locales. Ninguna tarea de este diseño migra fotos/JPEG existentes ni sube automáticamente el catálogo local.

## Criterios de aceptación

1. Una publicación de prueba contiene la PWA Blazor completa (incluidos `_framework`, manifest y service worker), sirve rutas internas por fallback SPA y no expone archivos locales/secretos.
2. Vercel proxy pasa rutas y query strings de `/api/*` y `/health` al API en Render sin cachear respuestas privadas.
3. El flujo browser bootstrap/inicio de sesión con passkey recibe y reutiliza la cookie a través del proxy; los orígenes de preview no se autorizan como producción.
4. La API puede conectarse a Supabase Postgres mediante Session Pooler y ejecutar migraciones solo cuando el switch de despliegue esté habilitado.
5. La API puede leer, subir y descargar WebP en el bucket privado vía S3 y niega accesos no autenticados; ninguna clave de Storage llega a la PWA.
6. Las pruebas de desktop sync y las pruebas de modo offline existentes siguen pasando; no se modifica SQLite local ni se convierten fotos existentes.
7. Una guía permite a David enlazar el repo privado, crear servicios y añadir secretos desde los paneles sin pegar credenciales en el chat.

## Pruebas y validación

- Pruebas .NET para configuración S3 path-style, tipos de medios WebP, y aislamiento del comportamiento local frente al despliegue.
- Validación de JSON de Vercel, rutas de proxy, build estático Blazor y configuración Docker/Render sin secretos.
- Suite completa .NET y smoke tests WPF de desktop sync/offline.
- Prueba de aceptación en deployment preview con salud, passkey bajo el origen de producción cuando esté conectado, acceso de fotos privadas, dos dispositivos, cambios offline seguidos de sync y rechazo de sesión inválida.
- Antes de un primer despliegue productivo: confirmar manualmente el dominio final/RP ID, la región del proyecto Supabase, bucket privado, modo de plan y destino de la cadena PostgreSQL. No se realizará una sincronización inicial de datos sin confirmar el backup y el preflight de migración ya implementados.

## Referencias primarias

- [Vercel external rewrites](https://vercel.com/docs/routing/rewrites)
- [Vercel Build Output / prebuilt deploy](https://vercel.com/docs/cli/deploying-from-cli)
- [Render Docker deploy](https://render.com/docs/docker)
- [Render Free service limitations](https://render.com/docs/free)
- [Supabase Postgres connection modes](https://supabase.com/docs/guides/database/connecting-to-postgres)
- [Supabase S3 authentication and endpoint](https://supabase.com/docs/guides/storage/s3/authentication)
- [Supabase Free project pausing](https://supabase.com/docs/guides/platform/free-project-pausing)
