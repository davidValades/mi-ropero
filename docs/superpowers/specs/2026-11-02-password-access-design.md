# Entrada con contraseña fija

El 2 de noviembre de 2026 el usuario eligió explícitamente entrar desde cualquier
navegador usando únicamente su contraseña de cuatro dígitos, tras conocer que
quien la adivine podría entrar. No requiere passkey ni dispositivo ya vinculado.

- `POST /api/auth/password`: `{ password, deviceName, existingDeviceId? }`.
  Devuelve el `SessionResponse` web existente y una cookie HttpOnly/Secure/
  SameSite=Strict; nunca devuelve un bearer token al navegador.
- La contraseña se configura como hash PBKDF2 con sal en una tabla privada de la
  base del backend. Sin hash o sin propietario único, el acceso falla cerrado.
  No hay contraseña por defecto ni valor en el código o los archivos públicos.
- Se usa el propietario existente, sin crear otro armario. Un dispositivo propio
  activo puede reutilizarse; uno revocado o de otro propietario nunca se reactiva.
- Cinco fallos bloquean globalmente esta entrada quince minutos. Contador y
  bloqueo persisten en DB con transacción serializable y versión CAS. Éxito
  reinicia el contador; fallos durante el bloqueo no lo prolongan.
- Límite adicional por proceso: 20 solicitudes/minuto, sin cola. Nunca sustituye
  al bloqueo compartido de DB. Origen exacto requerido según `Passkeys:Origin`;
  sin caché ni registro del cuerpo o la contraseña.
- Alta/renovación de sesión y dispositivo es atómica. Los cambios locales y sus
  claves de idempotencia se conservan al recordar el dispositivo.
- Pantalla «Entrar»: formulario de contraseña principal; passkey y código
  temporal siguen disponibles. El formulario no precarga la contraseña y utiliza
  `autocomplete=current-password`, campo de al menos 16px y mensajes de error.
- La nueva tabla tiene RLS y ninguna concesión a PUBLIC, anon o authenticated;
  solo la API privada la lee. Migración aditiva EF siguiendo el patrón existente.
- Se detectaron y verificaron permisos públicos indebidos en tablas internas de
  la instalación actual. La misma migración cierra esa ruta en las trece tablas
  antiguas de identidad/sincronización, conservando propietario y roles backend.
  No modifica sus filas ni vuelve a abrirlas al desinstalar esta función.
- El paquete de servidor Blazor se actualiza de 10.0.12 a la corrección de
  seguridad 10.0.13; no se modifica el resto de dependencias o workflows.

Entrega aislada desde `main` 9b147d5. No incluye calendario/selectores pendientes.
No se hacen commits, fusión ni publicación sin la confirmación final del usuario.
No se limpia almacenamiento local ni se modifica ropa/outfits para reparar acceso.
