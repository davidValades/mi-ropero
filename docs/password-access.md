# Activar la entrada con contraseña

La entrada web `/signin` permite acceder al armario existente sin registrar una
passkey. Es una opción expresamente elegida por el propietario de esta app
personal; una contraseña corta sigue siendo adivinable aunque existan límites.

## Configuración privada

1. Verificar que la base de producción contiene exactamente el propietario
   esperado. No se crea ni sustituye el propietario para activar esta función.
2. Aplicar únicamente la migración EF `20261102212215_AddPasswordAccess`, desde
   `20261015213501_AddOutfitPreferences`, con el script generado y revisado.
   La migración no contiene contraseña ni hash: inicialmente está deshabilitada.
3. En el canal administrativo privado de la base, guardar en
   `PasswordAccess.PasswordHash` (fila `Id=1`) un hash con el formato de
   `RecoveryCodeHasher`: PBKDF2-SHA256, sal aleatoria de 16 bytes, 600.000
   iteraciones y 32 bytes de salida. No guardar el valor en repositorio, logs,
   assets web, configuración de Vercel ni archivos que se publiquen.
4. La activación o rotación debe reiniciar `FailedAttempts=0`, poner
   `LockedUntilUtc=NULL` e incrementar `Version`. Así una operación concurrente
   que haya leído el hash antiguo no puede aceptarlo sin revisión CAS.
5. Desplegar la API y el cliente de esta misma revisión. Comprobar el formulario,
   la cookie y la descarga del inventario antes de dar el acceso por disponible.

No requiere nuevas claves S3 ni cambiar la contraseña de PostgreSQL o Render.
Poner el hash a NULL deshabilita esta entrada; no elimina prendas ni sesiones.
La revocación de dispositivos existente invalida sus sesiones. La contraseña
autoriza registrar otro dispositivo, por lo que conocerla permite volver a
entrar incluso después de una revocación. Para impedirlo, rotar o desactivar la
contraseña y revocar las sesiones afectadas.

## Protección de las tablas

El backend usa acceso privado a PostgreSQL. La migración activa RLS y revoca
PUBLIC/anon/authenticated en PasswordAccess y las trece tablas antiguas internas
que aún no tenían esa protección. Brands, BrandKeys, BrandMigrations y
OutfitPreferences ya tienen RLS y permisos públicos revocados en sus migraciones.
El rol de la API debe ser propietario de estas tablas o disponer del bypass RLS
de backend; conservar un GRANT por sí solo no permite saltarse RLS sin políticas.
No se concede acceso anónimo a ninguna de ellas.

Cinco errores bloquean esta entrada quince minutos en todas las instancias.
Los errores durante el bloqueo no lo alargan. Al cumplirse el plazo se permite
otro intento; el éxito reinicia el contador. Además, cada proceso admite veinte
solicitudes por minuto, sin cola. La passkey y el emparejamiento temporal siguen
siendo alternativas independientes.

## Verificaciones

Los resultados locales y la captura móvil se guardan en
`artifacts/password-access/` (ignorado por Git). Las pruebas utilizan credenciales
sintéticas, nunca la contraseña configurada para producción. SQLite y el error
de serialización simulado prueban rollback y reintentos locales; no equivalen a
una ejecución concurrente contra PostgreSQL ni a una prueba de un iPhone físico.
