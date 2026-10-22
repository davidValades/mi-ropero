# Activación local del lateral renovado — 22 de octubre de 2026

## Paquete instalado

Los accesos existentes del escritorio y de la barra de tareas se actualizaron y se volvieron a leer para verificar destino, icono y directorio de trabajo:

- Destino: `C:/Users/David/AppData/Local/MiRopero/releases/2026.10.22-sidebar-refresh/Wardrobe.App.exe`.
- Directorio de trabajo: `C:/Users/David/OneDrive - Digitech/OneDrive/Documentos/ChatGPT/wardrobe`.
- Icono: el ejecutable nuevo, índice 0.
- SHA256 de `Wardrobe.App.dll`: `2C34C96C2131C82C009CC8AE5EFE46821177E8F55030A54473FBFAB095E7732B`, igual en compilación y publicación.

Se publicó el paquete completo, no solamente el EXE. Conserva ImageSharp 4.1.3 de la actualización local ya autorizada; no contiene ningún archivo `.lic`. La licencia de compilación sigue fuera del repositorio y del paquete. Los cambios de dependencia/licencia para máquinas de CI permanecen separados del commit de interfaz: requieren preparar la licencia privada de esos agentes. El paquete local incorpora esa actualización; no se presupone que la rama compartida la incorpore.

La instalación es paralela y no sobrescribe el ejecutable anterior. No se terminó a la fuerza ningún proceso ni se ejecutó el paquete nuevo por un mecanismo alternativo. La primera apertura del nuevo destino por el usuario sigue pendiente de confirmación; la revisión del `.lnk` no se presenta como una medición de arranque ni como prueba de su representación visual en pantalla.

## Copia de recuperación y datos

Ruta: `C:/Users/David/AppData/Local/MiRopero/backups/2026.10.22-sidebar-refresh`.

Incluye una copia SQLite consistente creada con `.backup` sobre una conexión de solo lectura, los dos accesos anteriores, las preferencias presentes y un manifiesto SHA256 de las 265 fotos/archivos auxiliares. `PRAGMA integrity_check` devuelve `ok`. Tras cerrar la app, el volcado lógico completo de la copia coincidió con el catálogo actual y la comparación de las fotos dio 0 cambios, 265 archivos presentes.

No se editaron prendas, outfits, fotos ni credenciales. Las versiones anteriores siguen en `releases/`. Revertir los accesos recupera el binario anterior, no deshace cambios de datos posteriores; nunca restaurar la base del respaldo automáticamente después de nuevos usos o ediciones.

## Verificación de integración

La batería nativa completa, repetida antes de integrar, terminó con salida 0 y 27 bloques `PASS: Release gate`. Registro: `artifacts/desktop-sidebar-preview/pre-merge-release-gate-green.log`.

Se conservan también el fallo anterior de la aserción de foco y su reproducción/solución en `pre-merge-release-gate.log`, `picker-focus-diagnostic.log` y `picker-focus-green.log`. La corrección de prueba `PickerTabStaysWithinTheSelectorOrItsVisibleSplitCompositionNotTheUnderlyingEditor` mantiene el foco dentro del selector o de su composición visible, con el editor subyacente deshabilitado y sin foco. La revisión independiente no detectó problemas Critical / Important; la mejora opcional de comprobar los valores devueltos por `Focus()` / `MoveFocus()` es una carencia anterior, no un requisito relajado por esta corrección.

La fusión, la comprobación del árbol fusionado y el envío autorizado a GitHub se verifican por separado al cerrar la integración. Este informe registra la activación local, no declara anticipadamente que se haya realizado un despliegue remoto.
