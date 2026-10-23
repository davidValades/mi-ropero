# Seguimiento de seguridad de imágenes

Fecha: 22 de octubre de 2026. Continuación de la actualización local de escritorio, sin cambios en la aplicación instalada.

## Auditoría reproducida

```powershell
dotnet list src/Wardrobe.App/Wardrobe.App.csproj package --vulnerable --include-transitive --format json
```

Salida 0; registro completo en `artifacts/desktop-gallery-preview/imagesharp-audit-before.json`. El comando finaliza correctamente aunque encuentre vulnerabilidades; su salida 0 no significa ausencia de ellas.

ImageSharp 3.1.12 presenta cinco avisos: GHSA-gwg2-r3hj-4w44, GHSA-j3p4-wp97-rph4, GHSA-j9gm-c75j-xc9q, GHSA-wmxv-xphr-5c9g y GHSA-jjfr-hcj7-qf5w. Referencias directas actuales: `src/Wardrobe.Media/Wardrobe.Media.csproj` y `tests/Wardrobe.Domain.Tests/Wardrobe.Domain.Tests.csproj`.

## Requisito externo confirmado antes de modificar paquetes

La versión 3.2.0 incorpora correcciones y validación de licencia al compilar las referencias directas. Así lo indican la [versión oficial](https://github.com/SixLabors/ImageSharp/releases/tag/v3.2.0) y la [documentación de la rama v3](https://docs-v3.sixlabors.com/articles/imagesharp/index.html). La [corrección oficial de ICC](https://github.com/SixLabors/ImageSharp/security/advisories/GHSA-gwg2-r3hj-4w44) indica 3.2.0 como versión corregida. No se presume que todos los metadatos de auditoría de NuGet hayan sido corregidos: habrá que comprobarlos tras una actualización válida, sin suprimir avisos.

No hay `SIXLABORS_LICENSE_KEY` en el entorno actual ni se encontró archivo de licencia en las fuentes del repositorio. Solo se comprobó presencia, sin imprimir contenido de secretos. No se buscaron claves en carpetas personales ajenas al proyecto.

El fabricante permite [solicitar una licencia Community gratuita](https://licensing.sixlabors.com/) para proyectos personales elegibles. Su formulario solicita nombre, correo y datos del proyecto; enviar esa solicitud registra datos con terceros. No se ha enviado ni rellenado, no se ha creado una cuenta ni aceptado condiciones en nombre del usuario.

## Estado de esta continuación

- No se modificaron las dos referencias NuGet ni se desactivaron validaciones de licencia o seguridad.
- No se recompiló ni sustituyó el paquete instalado, ni se movieron fotos o datos.
- No se hizo commit, fusión, push o despliegue web.
- Hace falta una decisión del usuario: obtener una licencia Community válida y mantener esta librería, o aprobar un cambio de librería con su propia planificación y verificación. No se inicia una migración mayor por inferencia.
- La primera apertura de la versión instalada sigue sin estar confirmada; esta auditoría no resuelve ni disimula esa limitación previa.

## Solicitud posterior autorizada por el usuario

El usuario eligió solicitar la licencia Community y proporcionó el nombre y correo de destino. Se envió el formulario oficial con tipo `Hobbyist`, proyecto `Mi Ropero`, uso personal privado no comercial, web `https://mi-ropero.vercel.app/` y descripción de los dos proyectos con referencia directa, `Wardrobe.Media` y `Wardrobe.Domain.Tests`. No se publicó el repositorio privado ni se asumieron datos de facturación.

Resultado observado: navegación a `https://licensing.sixlabors.com/Home/ThankYou`, encabezado `Thank You for Your Application`. El fabricante confirma recepción y revisión; si la aprueba, enviará una licencia de un año al correo indicado. **Solicitud enviada no equivale a licencia ya concedida o instalada.** Captura de confirmación: `artifacts/desktop-gallery-preview/sixlabors-community-application-confirmation.png`. No se guarda el correo personal en este informe ni se ha recibido/configurado ninguna clave.

### Actualización posterior: archivo recibido y configuración local terminada

El usuario adjuntó después la licencia. Se validó al compilar en Release, se configuró fuera del repositorio y se instaló el paquete de escritorio con ImageSharp 4.1.3. La clave no se ha enviado a GitHub ni se incluye en el paquete. Evidencia, límites y requisitos pendientes para CI: [informe de la actualización](2026-10-22-imagesharp-security-update.md).
