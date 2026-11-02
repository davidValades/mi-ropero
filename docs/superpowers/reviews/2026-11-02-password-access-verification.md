# Verificación de entrada con contraseña

Fecha: 2 de noviembre de 2026. Rama `codex/password-access`, base `main` 9b147d5.
Implementación aislada del calendario y de los módulos de escritorio pendientes.

## Resultado y límites

- API completa: **240/240**, exit 0, `password-api-final.trx`.
- Identidad/formulario web más navegador móvil: **32/32**, exit 0,
  `password-web-reviewed.trx`.
- Rutas/publicación estática: **9/9**, exit 0, `vercel-routing.log`.
- `git diff --check`: exit 0. Sin ficheros de licencia, credenciales o logs en
  los cambios destinados a Git. El password real no está en producto o fixtures.
- Playwright Chromium, 390×844: contraseña incorrecta, recuperación, entrada
  correcta sin passkey, cookie privada, descarga del armario y cero contraseña
  en IndexedDB. Captura: `artifacts/password-access/mobile-password-signin.png`.
- No se ejecutó la batería completa de la web; se verificaron los flujos de
  identidad afectados. No se prueba un iPhone físico ni su autofill de Safari.
- Concurrencia real de login contra PostgreSQL no verificada: los tests de API
  usan SQLite y un error Npgsql de serialización simulado para el rollback.

Los resultados y logs se conservan en `artifacts/password-access/`, ignorado.

## Cobertura

| Requirement | Evidence |
|---|---|
| Entrar desde un navegador nuevo sin passkey en el mismo armario | `PasswordSignsIntoExistingWardrobeWithoutPasskey`; `MobileBrowserCanUsePasswordWithoutPasskeyAndOpenSyncedWardrobe` |
| Sin contraseña por defecto ni token bearer expuesto | `PasswordMigrationContainsNoDefaultCredentialOrDestructiveDataChanges`; `HttpPasswordSignInUsesBrowserContractWithoutBearer`; cookie real en Playwright |
| Cinco fallos, bloqueo compartido y vencimiento exacto | `FiveFailuresPersistAcrossApplicationInstancesAndUnlockAfterFifteenMinutes`; `ValidLoginResetsEarlierFailures`; `RequestLimitDoesNotReplacePersistentFailureLockout` |
| Origen exacto y configuración segura | `OriginMustMatchBeforePasswordIsChecked`; `DisabledPasswordFailsClosedWithoutRequiringPasskey`; `MissingOrAmbiguousOwnerFailsClosed` |
| No reactivar dispositivos revocados/ajenos ni dejar huérfanos | `DeviceReuseNeverReactivatesRevokedOrForeignDevice`; `FailedSessionIssuanceRollsBackSuccessfulLogin`; `SerializationRetryDoesNotCreateDuplicateDevices` |
| Conservar pendientes y sus identificadores | `PasswordSignInReusesLocalDeviceAndPreservesPendingOperations`; `PasswordSignInRetriesCasWithoutLosingConcurrentLocalOperation`; `ExhaustedLocalSaveNeverReportsSuccessfulPasswordSignIn` |
| Formulario sin doble envío ni revelación del secreto | `PasswordFormPreventsDuplicateRequestsAndClearsPasswordAfterSuccess`; `PasswordFormShowsSafeSpanishErrorsAndClearsPassword`; `PasswordFormRecoversFromNonApiFailuresWithoutDisclosingCredentials` |
| Datos privados fuera del acceso público de Supabase | `PasswordAndExistingBackendTablesCannotBeAccessedViaPublicRoles`; verificación SQL real posterior a la migración: cero tablas de la app públicas |

## Revisión independiente

API revisada sin defectos importantes del flujo de contraseña. Se señaló una
posible omisión de Brands/BrandKeys/BrandMigrations en el cierre de permisos.
Ruling: no aplicaba a esta instalación; sus migraciones previas ya activaban RLS
y revocaban anon. Se confirmó en el catálogo real: RLS=true, anon_select=false,
propietario postgres para esas tres tablas y OutfitPreferences.

Web revisada sin regresión importante de implementación. Se reforzaron las
pruebas ante agotamiento CAS, transporte/almacenamiento no disponibles y cliente
antiguo; se añadieron recuperación tras fallo y comprobaciones específicas de
los controles deshabilitados. Resultado final 32/32 sin advertencias nuevas.

## Preparación real de producción

- Confirmado exactamente un propietario existente y ninguna sesión aún vigente;
  no se han creado cuentas ni prendas/outfits durante la preparación.
- Aplicada migración EF `20261102212215_AddPasswordAccess` en Supabase mediante
  la migración administrativa `wardrobe_password_access_and_private_tables`.
  Precondición: esquema anterior exacto; límites de espera/bloqueo; sin DROP o
  modificaciones de datos de inventario.
- Configurado únicamente el hash privado pedido por el propietario, con sal
  aleatoria y 600.000 iteraciones. No se incluye aquí ni en el repositorio.
- Consulta de verificación: password_configured=true, owners=1,
  ef_migration_recorded=true, tables_still_public=0.
- Advisor de seguridad posterior: cero avisos ERROR. Permanecen dieciocho
  avisos INFO de RLS sin políticas, intencionados para tablas de backend.
- `/health` responde 200 y `/api/auth/begin` crea una ceremonia tras el cierre
  de permisos; el backend existente conserva acceso. Una comprobación inicial
  expiró a los quince segundos; el reintento acotado respondió correctamente.

El propietario confirmó el 2 de noviembre de 2026 hacer commit, fusionar en main
y publicar esta corrección. La preparación de DB es compatible con 9b147d5.
Este informe registra las comprobaciones previas a la publicación; la entrega
solo se da por disponible tras comprobar API, frontend y entrada real en la web.
No se modifica el disparo o coste de los workflows existentes ni se ejecuta el
workflow manual de verificación de Windows para esta corrección web.
