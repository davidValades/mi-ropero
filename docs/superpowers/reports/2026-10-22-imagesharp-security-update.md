# ImageSharp y licencia privada: actualización local verificada

## Resultado

Licencia Community recibida del usuario, copiada fuera del repositorio y validada por el proveedor al compilar en Release. Caduca el 20 de enero de 2028. No se ha impreso ni añadido a fuentes su contenido, clave o identificador. Archivo local: `%LOCALAPPDATA%\MiRopero\licensing\sixlabors.lic`.

El escritorio publicado usa **ImageSharp 4.1.3**. Se han actualizado los accesos existentes de escritorio y barra de tareas para el paquete `C:\Users\David\AppData\Local\MiRopero\releases\2026.10.22-gallery-imagesharp-4.1.3`, conservando el directorio de trabajo real del armario y el paquete anterior. No se han hecho commit, fusión, push, cambios de workflows ni despliegue web.

## Cambios limitados

- Versiones de ImageSharp en `Wardrobe.Media` y `Wardrobe.Domain.Tests`.
- `Directory.Build.props`: valores predeterminados de licencia únicamente para esos dos proyectos. Admite fichero o clave suministrados externamente; una clave de entorno no reemplaza un fichero seleccionado expresamente.
- `.gitignore` y `.dockerignore`: excluir archivos `.lic` en cualquier combinación de mayúsculas/minúsculas. El archivo real sigue fuera del árbol de trabajo y de las entradas de Docker.
- Tres constructores de imágenes sintéticas en `ThumbnailChecks.cs` y `ComposerLayoutChecks.cs` ahora convierten explícitamente `Color` a `Rgba32`. Dimensiones, colores y todas las afirmaciones se conservaron; no cambia código C# de producción.
- Guía de compilación privada en `docs/desktop-imagesharp-license.md`.

## Reproducción y evidencia

| Requirement | Evidence |
| --- | --- |
| Validación genuina de licencia en Release | `imagesharp-license-missing-red.log`: el proveedor rechazó 3.2.0 sin licencia. `imagesharp-license-green.log`: aceptó la copia privada con la configuración común. No se desactivó su validación. |
| Evitar conservar la versión aún marcada | 3.2.0 conservaba cinco avisos NuGet. Se eligió 4.1.3; `imagesharp-audit-after.json` enumera el proyecto de escritorio sin paquetes vulnerables, también transitivos. No se suprimen NU1902/NU1903. |
| Compatibilidad de miniaturas y compositor | Build con 4.1.3 reprodujo seis CS1503 en tres argumentos `Color`; después de las tres conversiones explícitas compiló. `RunThumbnailChecks` y `RunComposerLayoutChecks` pasan dentro del gate completo. |
| Precedencia explícita del archivo de licencia | La evaluación MSBuild con un valor de entorno ficticio y un archivo explícito mostró primero la clave heredada; tras corregir la condición, el archivo se conserva y la clave queda vacía. Nunca se utilizó una clave real para esta sonda. |
| Conservar fotos, datos y cola | Respaldo SQLite `.backup`, integridad `ok`, volcado lógico antes/después idéntico y 265 hashes fotográficos sin cambios. |

Pruebas de dominio: **Passed: 546, Failed: 0, Skipped: 0**. Contratos: **Passed: 37, Failed: 0, Skipped: 0**. Ambos TRX de esta ejecución se analizaron como XML: cuentan todos los casos y resultado `Completed`.

Gate de escritorio: salida 0, **26 bloques PASS**. Última línea literal: `PASS: Desktop release gate completed offline-safe visual, photo, navigation and sync checks.` El gate también comprueba carga diferida, WebP de gran tamaño, fotos corruptas, caché, navegación, borradores, uso y sincronización local mediante fixtures.

Compilación completa `dotnet build Wardrobe.sln -c Release --no-incremental`: salida 0 y 13 advertencias, correspondientes a dos avisos distintos de la dependencia web/API y una nulabilidad preexistente en las pruebas. Compilación final no incremental del escritorio: salida 0, 0 errores, una advertencia de nulabilidad; los tres DLL publicados coinciden con los de esa compilación final. No se trasladan las advertencias del backend al escritorio ni se declara libre de avisos todo el repositorio.

Comandos principales:

```powershell
dotnet test tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj -c Release --logger "trx;LogFileName=imagesharp-domain.trx" --results-directory artifacts/desktop-gallery-preview/imagesharp-tests
dotnet test tests/Wardrobe.Contracts.Tests/Wardrobe.Contracts.Tests.csproj -c Release --no-restore --logger "trx;LogFileName=imagesharp-contracts.trx" --results-directory artifacts/desktop-gallery-preview/imagesharp-tests
dotnet build Wardrobe.sln -c Release --no-incremental -v minimal
dotnet list src/Wardrobe.App/Wardrobe.App.csproj package --vulnerable --include-transitive --format json
& tests/Wardrobe.App.Smoke/bin/Release/net10.0-windows10.0.19041.0/Wardrobe.App.Smoke.exe "C:/Users/David/OneDrive - Digitech/OneDrive/Documentos/ChatGPT/wardrobe" --desktop-release-gate
dotnet publish src/Wardrobe.App/Wardrobe.App.csproj -c Release --no-build --no-restore --self-contained false -o "C:/Users/David/AppData/Local/MiRopero/releases/2026.10.22-gallery-imagesharp-4.1.3"
dotnet build tests/Wardrobe.App.Smoke/Wardrobe.App.Smoke.csproj -c Release --no-incremental --no-restore -v minimal
```

Registros: `artifacts/desktop-gallery-preview/imagesharp-*.log`, auditoría `imagesharp-audit-after.json` y TRX bajo `imagesharp-tests/`.

## Paquete y recuperación

| Archivo | SHA256 |
| --- | --- |
| Wardrobe.App.dll | `0C076F4EAE3338ED0483C3DCB56E8A6A8E3CCD15092148C600E25CD38FD2C846` |
| Wardrobe.Media.dll | `9A91A1C7DF9D1E17A80242EAD2043B4C10AA80EC9D657B3E9C580D23E48627C9` |
| SixLabors.ImageSharp.dll | `9B5DFF93AA996351A5F3A507FB0F4C98F0065794F4A40874C1EDD45FB9476EAE` |

Cero archivos `.lic` en el paquete publicado. Se comprobaron además 26 archivos binarios/textuales de su raíz para rechazar la presencia literal del contenido de licencia o su campo de clave; no se encontró. Esta comprobación acotada no se presenta como auditoría universal de secretos.

Respaldo: `%LOCALAPPDATA%\MiRopero\backups\2026.10.22-imagesharp-4.1.3`, con base, preferencias presentes, hashes de fotos y ambos accesos previos. Se mantiene `releases\2026.10.22-gallery-48656a8`; no se borraron versiones, prendas ni fotos. Catálogo preservado: 70 registros de prendas, 127 registros fotográficos, 6 outfits, 7 entradas de historial y 0 operaciones pendientes en el momento comprobado.

Ambos `.lnk` se guardaron y releyeron para confirmar el nuevo destino y el directorio de trabajo `C:\Users\David\OneDrive - Digitech\OneDrive\Documentos\ChatGPT\wardrobe`. No se ha verificado la primera apertura del EXE desde esos accesos ni el refresco visual de la barra de tareas. La restricción de lanzamiento registrada en la instalación anterior no se ha intentado eludir. Tampoco se atribuyen al nuevo paquete medidas de memoria o latencia del anterior.

## Revisión independiente y trabajo separado

Revisión estática de este delta: ningún hallazgo crítico ni bloqueo para la actualización local condicionado a pruebas/auditoría correctas. La protección adicional de Docker se aplicó; también se corrigió con una evaluación antes/después la precedencia entre fichero explícito y clave heredada. No se pidió otra revisión de esas mismas correcciones.

**Antes de publicar o ejecutar CI en una máquina limpia** falta provisionar una licencia privada válida con autorización para ese destino; no hay un archivo local en los runners y un build Debug permisivo no demuestra Release válido. No se ha enviado la clave a GitHub ni a otros servicios. El contenedor API actual no referencia Media y no recibe por inferencia ese requisito. Los derechos de uso se basan en la licencia facilitada y validada; el revisor no inspeccionó su contenido.

El build completo detectó avisos independientes de `Microsoft.AspNetCore.Components.WebAssembly.Server` 10.0.12: GHSA-g27p-qf6j-c96c y GHSA-qjpx-jqm5-h2c4. Se dejan explícitos para una tarea de seguridad del backend web, sin cambiar ni desplegar ese componente aquí. No se realizaron pruebas contra bases reales ni se verificaron credenciales o disponibilidad cloud.

Fuentes del proveedor: [ImageSharp 4.1.3](https://github.com/SixLabors/ImageSharp/releases/tag/v4.1.3), [licencia de compilación](https://docs-v3.sixlabors.com/articles/imagesharp/index.html).
