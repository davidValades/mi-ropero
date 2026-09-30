# Configuración privada de `Wardrobe.Api`

Esta API es la base de sincronización privada. No inicia ni migra la base de datos local `data/wardrobe/wardrobe.db`, ni publica fotografías. Antes de ejecutarla fuera de pruebas hay que proporcionar su configuración desde secretos del entorno o del proveedor, nunca desde el repositorio ni desde la PWA.

## Valores necesarios

| Configuración | Uso | Tratamiento |
| --- | --- | --- |
| `ConnectionStrings__Wardrobe` | PostgreSQL gestionado de la API | Secreto |
| `Passkeys__Domain` | Dominio WebAuthn, sin protocolo ni ruta | Configuración de despliegue |
| `Passkeys__Origin` | Origen HTTPS exacto, por ejemplo `https://ropero.ejemplo.es` | Configuración de despliegue |
| `Security__BootstrapTokenHash` | Hash PBKDF2 del token de alta única del propietario | Secreto |
| `Storage__Provider` | `FileSystem` para desarrollo o `S3` para objetos remotos | Configuración de despliegue |
| `Storage__RootPath` | Directorio privado si se usa `FileSystem` | Configuración de despliegue |
| `Storage__S3__Bucket` | Bucket privado si se usa `S3` | Configuración de despliegue |
| `Storage__S3__Region` | Región S3 | Configuración de despliegue |
| credenciales AWS estándar | Rol administrado, identidad de carga de trabajo o variables seguras para S3 | Secreto |

`Storage__S3__ServiceUrl` solo es necesario para un endpoint compatible con S3. `Sessions__LifetimeDays` es opcional y queda limitado de 1 a 90 días.

## Vercel + Render + Supabase

La definición de Render está en [`deploy/render/render.yaml`](../deploy/render/render.yaml), con la guía de alta en [`deploy/render/README.md`](../deploy/render/README.md). Usa el Dockerfile existente, el contexto de repositorio, `PORT=8080` (el puerto que escucha el contenedor), `/health`, almacenamiento S3 y migraciones automáticas desactivadas. No añade un disco persistente a Render.

Para este backend persistente en Render Free, usa en Supabase la cadena **Session pooler** del Dashboard (puerto 5432) con `sslmode=require`; copia el hostname y usuario que Supabase muestra, ya que no se deben deducir del project ref. El endpoint S3 se copia de la configuración S3 de Storage y usa el host `*.storage.supabase.co`; activa un bucket privado. La región de firma también se copia de Supabase. Al usar `Storage__S3__ServiceUrl`, la API firma con `Storage__S3__Region` y activa path-style.

En el primer alta del Blueprint, Render solicitará los valores marcados `sync: false`. Introduce la URL de Postgres, hash PBKDF2 de bootstrap, ajustes S3 y el origen final de passkeys desde el Dashboard. `Passkeys__Domain` es solo el hostname y `Passkeys__Origin` es el origen HTTPS exacto. La guía del Blueprint explica la generación segura del hash; no guardes la clave S3 ni la cadena de base en el repositorio.

El código está en el repositorio privado [`davidValades/mi-ropero`](https://github.com/davidValades/mi-ropero), en la rama `main`. Aún no se han creado ni enlazado los servicios de Vercel, Render o Supabase. Antes del primer despliegue habrá que confirmar el hostname permanente y revisar la configuración de producción; no se ha realizado ninguna migración ni sincronización del catálogo local.

La automatización de Vercel está en `.github/workflows/vercel-deploy.yml`: publica únicamente a producción desde `main` o por despacho manual en esa rama. Antes de que el despliegue automático funcione, configura las variables de GitHub `VERCEL_ORG_ID`, `VERCEL_PROJECT_ID` y `WARDROBE_API_ORIGIN`, y el secreto `VERCEL_TOKEN`. No hay despliegues preview ni API de staging en esta etapa.

El valor de arranque es el hash, no el token en claro. El token se entrega una única vez por un canal seguro al primer dispositivo; después del alta, la API impide otro propietario aunque la configuración continúe presente. Los códigos de recuperación y las sesiones se generan aleatoriamente, se devuelven solo en el momento correcto y se guardan como hashes.

## Desarrollo local controlado

La configuración de ejemplo no contiene contraseñas ni una conexión real. En PowerShell, define valores temporales fuera de los archivos del proyecto antes de iniciar la API:

```powershell
$env:ConnectionStrings__Wardrobe = "[cadena de conexión PostgreSQL de desarrollo]"
$env:Passkeys__Domain = "localhost"
$env:Passkeys__Origin = "https://localhost:7168"
$env:Security__BootstrapTokenHash = "[hash PBKDF2 del token de arranque]"
dotnet tool restore
dotnet run --project src/Wardrobe.Api/Wardrobe.Api.csproj --launch-profile Wardrobe.Api
```

Solo después de revisar el destino de `ConnectionStrings__Wardrobe`, aplica las migraciones a esa base controlada:

```powershell
dotnet ef database update --project src/Wardrobe.Api/Wardrobe.Api.csproj --startup-project src/Wardrobe.Api/Wardrobe.Api.csproj
```

No ejecutes ese comando contra la base SQLite local del ropero. La API utiliza PostgreSQL y un almacenamiento de objetos independiente.

## Requisitos de seguridad del despliegue

- Sirve la API y la futura PWA por HTTPS; el origen configurado debe coincidir exactamente con el usado por Face ID, Touch ID o Windows Hello.
- Mantén el bucket S3 privado: no ACL pública, no listado público y ninguna URL permanente de foto. Los objetos se guardan separados por propietario y checksum.
- Usa cookies `HttpOnly`, `Secure` y `SameSite=Strict` para navegador. El cliente de escritorio recibirá un token opaco únicamente tras completar una passkey y lo protegerá localmente en la siguiente fase.
- No registres retos WebAuthn, códigos de recuperación, tokens de sesión, URLs firmadas ni rutas de fotografías.
- No actives un proveedor cloud, DNS ni una URL pública hasta aprobar explícitamente ese despliegue.
