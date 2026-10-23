# Salida segura de Mi Ropero para escritorio

## Antes de generar una versión

Configurar primero la licencia privada de ImageSharp para las referencias directas. Seguir [la guía de compilación](desktop-imagesharp-license.md); no guardar el archivo en el repositorio, el contexto Docker o el paquete publicado. Una máquina CI limpia necesita su propia provisión autorizada antes de publicar los cambios.

1. Ejecutar el gate sin conexión desde la raíz del repositorio:

   ```powershell
   dotnet run --project tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release -- "C:\ruta\a\wardrobe" --desktop-release-gate
   ```

2. Confirmar que el comando termina con `PASS: Desktop release gate completed...`.
   El gate no sincroniza, no envía operaciones y utiliza copias temporales del catálogo para las comprobaciones visuales.
   Incluye las carreras de fotos, restauración de vistas, arranque incompleto, editor contextual y limpieza de descendientes aunque haya terminado su padre.
3. Compilar la aplicación Release y ejecutar las pruebas de dominio y contratos.

## Empaquetado y medición

1. Publicar en una carpeta nueva con versión, por ejemplo `C:\Users\David\AppData\Local\MiRopero\releases\2026.10.21.1`.
2. Nunca sobrescribir la carpeta de la versión anterior.
3. Medir primero la versión publicada contra una copia desechable del catálogo real, sin API, y anotar memoria privada y de trabajo. Las herramientas `tools/desktop-gallery-preview/measure-startup.ps1` y `measure-navigation.ps1` conservan las muestras y cierran sus propios procesos.
4. Visitar Hoy, Armario, Mis outfits y Ajustes; anotar el máximo de ambas medidas y confirmar que no aparecen fotos antiguas al navegar rápido.
5. Comparar el resultado con la medición anterior y revisar que el panel de sincronización sigue permitiendo navegar aunque muestre un error recuperable.
6. Distinguir caché caliente de arranque frío real, UI Automation de render visual, y tamaño lógico de resolución física. No llamar cumplida una meta que aún exceda la peor muestra.

## Activación y reversión

1. Solo después de los pasos anteriores, apuntar el acceso directo existente a la nueva carpeta publicada.
2. Conservar la carpeta y el acceso a la versión previa hasta una prueba manual satisfactoria.
3. Para revertir, volver a apuntar el acceso directo a la carpeta anterior. No borrar datos, fotos ni la cola de sincronización durante una reversión.
