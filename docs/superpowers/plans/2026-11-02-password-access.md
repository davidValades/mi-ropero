# Password Access Implementation Plan

> **For agentic workers:** Use executing-plans inline, with an independent final review. Steps use checkbox syntax.

**Goal:** Entrar desde cualquier navegador con la contraseña elegida y recuperar el armario existente sin passkey.
**Architecture:** Identidad existente, hash y bloqueo global persistente en DB; formulario Blazor WASM; cookie de sesión actual.
**Tech Stack:** .NET 10, EF Core, PostgreSQL/SQLite de pruebas, xUnit, Playwright.
**Spec:** docs/superpowers/specs/2026-11-02-password-access-design.md.

## Constraints

Sin literal de contraseña en producto, configuración pública ni documentación.
Cinco fallos, quince minutos; veinte solicitudes por minuto adicionales.
Sin nueva cuenta ni cambios de inventario; sin commit o publicación aún.

## Review focus

Bloqueo compartido entre instancias/reinicios; origen distinto; contraseña
deshabilitada; dispositivo revocado/ajeno; sesión fallida sin dispositivos huérfanos;
operaciones offline pendientes conservadas.

## Task 1: API y persistencia

- [x] Añadir pruebas del endpoint y ver fallo por ausencia de endpoint.
- [x] Crear PasswordAccessEntity/DbSet con fila singleton, hash, fallos, bloqueo y versión CAS.
- [x] PasswordAccessService valida, cuenta fallos en transacción y emite sesión atómica.
- [x] PasswordAccessEndpoints aplica origen/no-store y limitador; registrar en Program.
- [x] Generar migración EF aditiva con RLS/revoke y sin hash incluido.
- [x] Verificar acceso, errores, límites, recuperación, rollback, revocación y reintentos.

## Task 2: formulario web y conservación local

- [x] Pruebas RED de WebAuthenticationState.SignInWithPasswordAsync y transporte sin passkey.
- [x] IIdentityApiClient.SignInWithPasswordAsync(password, deviceName, existingDeviceId, ct),
      con implementación HTTP y método por defecto deshabilitado para fakes antiguos.
- [x] WebAuthenticationState recuerda sesión mediante el CAS existente.
- [x] SignIn.razor y Home.razor muestran entrada con contraseña; no se rellena ni guarda.
- [x] Verificar estados de error, doble envío, teclado móvil y cambios pendientes.

## Task 3: revisión y entrega

- [x] Ejecutar las baterías API e identidad web afectadas; prueba Playwright del formulario.
- [x] Revisar cambios y secretos, migración y assertions con contexto independiente.
- [x] Preparar activación del hash en DB privada sin imprimir contraseña o hash.
- [x] Confirmación de commit/fusión/publicación recibida del propietario el 2 de noviembre de 2026.
- [ ] Verificar backend y frontend publicados y acceso real sin passkey.
