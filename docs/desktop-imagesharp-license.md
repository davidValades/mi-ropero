# Licencia privada para compilar las fotos del escritorio

ImageSharp 4.1.3 requiere una licencia válida al compilar sus referencias directas en Release. En este repositorio son `Wardrobe.Media` y `Wardrobe.Domain.Tests`; los demás proyectos no reciben una configuración de licencia por defecto.

En Windows, la configuración local usa `%LOCALAPPDATA%\MiRopero\licensing\sixlabors.lic`. El archivo debe permanecer fuera del repositorio. No se incluye como contenido, recurso ni archivo del paquete publicado. El usuario no tiene que introducir la licencia al abrir Mi Ropero.

`Directory.Build.props` se importa antes del cuerpo de los proyectos y establece solo valores predeterminados. Se puede suministrar una ruta absoluta mediante la propiedad MSBuild `SixLaborsLicenseFile` o la variable `SIXLABORS_LICENSE_FILE`. También se admite `SixLaborsLicenseKey` o `SIXLABORS_LICENSE_KEY`. No se debe incluir el valor de una clave en la línea de comandos, en registros, binlogs ni en archivos versionados.

Si se selecciona expresamente un archivo, una clave heredada de `SIXLABORS_LICENSE_KEY` no lo sustituye. La variable de clave se considera únicamente cuando no hay archivo seleccionado ni una clave explícita. Si se dan expresamente ambas propiedades MSBuild, el proveedor da prioridad a la clave; no suministrar las dos a la vez.

## CI, Linux y contenedores

Una máquina limpia no posee el archivo local de Windows. Antes de publicar estos cambios en un entorno que compile `Wardrobe.Media` o `Wardrobe.Domain.Tests`, hay que provisionar una licencia válida mediante un secreto privado autorizado y la ruta o variable correspondiente. Sin ello, la compilación Release se detiene. Que Debug continúe no demuestra una compilación Release válida.

No se han modificado workflows ni guardado la licencia en secretos cloud con esta actualización local. El contenedor actual que compila solamente API no referencia `Wardrobe.Media`; no se le atribuye un requisito que no tiene. Si cambia esa dependencia, usar un secreto de compilación efímero, nunca `COPY` ni argumentos Docker que persistan la licencia en capas.

Git y Docker excluyen extensiones `.lic` independientemente de mayúsculas y minúsculas. Esa exclusión es una segunda protección, no una invitación a guardar el archivo en el proyecto. No introducir la clave en un Dockerfile, `.csproj`, JSON, documentación o variable de entorno persistente de la aplicación.

## Verificación

Usar Release para que la validación del proveedor sea obligatoria. La auditoría NuGet debe consultar también dependencias transitivas; que su comando termine con salida 0 no basta: hay que leer si enumera vulnerabilidades. No suprimir NU1902/NU1903 para hacer pasar la actualización.

Fuentes: [configuración del fabricante](https://docs.sixlabors.com/articles/imagesharp/index.html), [versión 4.1.3](https://github.com/SixLabors/ImageSharp/releases/tag/v4.1.3).
