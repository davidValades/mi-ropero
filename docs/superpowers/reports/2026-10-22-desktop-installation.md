# Instalación del nuevo escritorio — 22 de octubre de 2026

## Estado exacto

Paquete publicado e instalado en `C:\Users\David\AppData\Local\MiRopero\releases\2026.10.22-gallery-48656a8`. Los dos accesos existentes de Mi Ropero, escritorio y barra de tareas, apuntan a este paquete. Se ha vuelto a leer cada `.lnk` después de guardarlo para verificar destino, icono y directorio de trabajo.

**La primera apertura del ejecutable instalado no está verificada.** La herramienta nativa devolvió dos veces `accessibility window-opened handler did not become ready`; no se encontró ningún proceso de la app tras esos intentos. La política de ejecución rechazó también el lanzamiento por terminal y la medición de reaperturas. No se han reintentado por otro mecanismo equivalente ni inventado resultados de rendimiento. El usuario debe abrir el icono existente para confirmar el primer arranque.

La activación de los accesos es una entrega local solicitada expresamente, no la declaración de que todo el roadmap esté terminado. Las capturas de diseño aceptadas proceden de pruebas anteriores; no se presentan como nuevas capturas de este paquete.

## Binario y pruebas actuales

- Fuente: `48656a8d7741ba67635d584b9e9b8b0f0dbcc1d1`, rama `codex/desktop-modernization`.
- `main` sigue en `2ea4125`; no se ha fusionado, hecho commit ni enviado nada en esta instalación. La mejora local de retención de estadísticas sí forma parte del paquete instalado.
- SHA256 de `Wardrobe.App.dll`: `B8E7F56A4E77A0C7AD4D5D386D80AA9272457D6264FB0FFB92C90134A7FF8F14`, idéntico en salida de compilación, publicación y copia preparada para revisión.
- Build Release del proyecto Smoke y aplicación: salida 0, 0 errores, 21 advertencias. No se ocultan los avisos NU1902/NU1903 de ImageSharp 3.1.12 ni el aviso de nulabilidad de las pruebas; la actualización de esa dependencia sigue pendiente.
- Dominio: **Passed: 546, Failed: 0, Skipped: 0**.
- Contratos: **Passed: 37, Failed: 0, Skipped: 0**.
- Gate completo de escritorio: salida 0, **26 bloques PASS**, además de las comprobaciones internas de memoria de imágenes. Última línea literal: `PASS: Desktop release gate completed offline-safe visual, photo, navigation and sync checks.`

Comandos ejecutados desde la copia de trabajo:

```powershell
dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --no-restore --logger "trx;LogFileName=installation-domain.trx" --results-directory artifacts/desktop-gallery-preview/installation-tests
dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj -c Release --no-restore --logger "trx;LogFileName=installation-contracts.trx" --results-directory artifacts/desktop-gallery-preview/installation-tests
dotnet build tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release --no-restore
& tests/Wardrobe.App.Smoke/bin/Release/net10.0-windows10.0.19041.0/Wardrobe.App.Smoke.exe "C:/Users/David/OneDrive - Digitech/OneDrive/Documentos/ChatGPT/wardrobe" --desktop-release-gate
dotnet publish src/Wardrobe.App/Wardrobe.App.csproj -c Release --no-build --no-restore --self-contained false -o "C:/Users/David/AppData/Local/MiRopero/releases/2026.10.22-gallery-48656a8"
```

Registros y TRX: `artifacts/desktop-gallery-preview/installation-{domain,contracts,build,release-gate,publish}.log` y `installation-tests/`. Las líneas originales de resultados son `Con error: 0, Superado: 546, Omitido: 0` y `Con error: 0, Superado: 37, Omitido: 0`.

Se ha comprobado la presencia de .NET Windows Desktop 10.0.9, dependencias administradas y los nativos x64 de SQLite/OpenCV. El paquete completo permanece instalado; no se ha copiado únicamente el EXE.

## Datos y recuperación

Directorio de trabajo conservado en ambos accesos:

`C:\Users\David\OneDrive - Digitech\OneDrive\Documentos\ChatGPT\wardrobe`

Esto mantiene el catálogo real `data\wardrobe` como primera ubicación de búsqueda; abrir el EXE desde otra ubicación no acredita el mismo catálogo, porque existe también una ubicación alternativa en LocalAppData. Se deben utilizar los accesos actualizados.

Copia de recuperación local:

`C:\Users\David\AppData\Local\MiRopero\backups\2026.10.22-gallery-48656a8`

- Base copiada mediante SQLite `.backup`, con la app cerrada. `PRAGMA integrity_check` devolvió `ok`; el volcado lógico completo del respaldo coincidió con el original.
- Se respaldaron los dos `.lnk` originales, preferencias presentes y credencial cifrada existente, sin mostrar ni cambiar su contenido.
- Catálogo original: 70 registros de prendas, 127 registros fotográficos, 6 outfits, 7 entradas de historial y 0 operaciones en la cola.
- Las 265 fotos/archivos auxiliares existentes conservaron sus hashes SHA256. No se recortó, regeneró, movió ni borró ninguna foto.
- La carpeta `releases\animated-icons-2026-10-15` sigue intacta.

Revertir los accesos recupera el binario anterior, **no** deshace operaciones posteriores ni garantiza compatibilidad de sincronización: la versión antigua no conoce `OutfitPreference`. Nunca restaurar automáticamente la base del respaldo después de que el usuario haya hecho cambios nuevos. La credencial original permanece en su ruta protegida independiente de la versión.

## Revisión independiente y límites

Revisión estática de seguridad de activación: sin hallazgos críticos. Se aplicaron sus salvaguardas de directorio de trabajo, respaldo consistente, conservación de credencial y paquete completo; no se atribuye ejecución de pruebas ni inspección visual al revisor.

La copia desechable física del catálogo/fotos está preparada en `wardrobe-package-check-1a44c119521a47c08f4ec0132baae5e5` bajo Temp; la app no llegó a ejecutarse sobre ella. No se afirma aislamiento total de red por desactivar únicamente la API del armario: el tiempo tiene un cliente independiente. No se lanzó sincronización ni migración cloud durante esta entrega.

Pendientes explícitos: primera apertura desde ambos accesos, refresco visual real de la barra de tareas, nuevas medidas del proceso publicado y arranques fríos reales, escalas físicas de Windows/texto grande y resto del roadmap de sesiones compartidas/rutas. Los números de rendimiento de paquetes anteriores no se atribuyen a este nuevo paquete. La validez de credenciales y disponibilidad/protocolo remoto no se han probado con estas comprobaciones locales.
