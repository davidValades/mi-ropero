# Activar la sincronización privada de escritorio

La aplicación de escritorio sigue siendo local hasta que prepares y autorices un entorno remoto privado. No sincroniza directamente `wardrobe.db`, sus archivos de diario de SQLite ni las carpetas de fotos: transmite operaciones del catálogo y fotografías identificadas por checksum a través de la API privada. Ninguna migración se inicia al abrir la aplicación.

## Antes de conectar nada

1. Desde **Gestionar → Papelera y copias**, crea una **Copia completa** y guárdala también fuera del PC. Conserva el ZIP hasta que hayas verificado la migración en ambos dispositivos.
2. Configura un despliegue privado siguiendo [cloud-configuration.md](cloud-configuration.md). Esta configuración, el proveedor y sus credenciales son una decisión separada y no se crean desde esta aplicación.
3. El servicio remoto debe ofrecer un emparejamiento de escritorio con passkey en el navegador y un intercambio de código de un solo uso hacia el listener local. Windows Hello se solicita en el navegador o sistema operativo; la aplicación WPF no recibe ni guarda datos biométricos.

## Emparejar y preparar la migración

1. En **Gestionar → Sincronización**, pulsa **Conectar este PC** cuando el endpoint privado compatible ya esté configurado.
2. Completa el registro de passkey con Windows Hello en el navegador. Cancela si la URL, el propietario o el dispositivo no son los esperados.
3. Vuelve a la aplicación y comprueba que muestra el dispositivo conectado y no un mensaje de error recuperable. El token de dispositivo se protege para el usuario actual de Windows mediante DPAPI; no se muestra ni se guarda en archivos de proyecto.
4. Pulsa **Preparar migración local** solo cuando quieras iniciar la migración. Es una acción explícita: antes de cualquier petición remota valida las prendas y cada foto original/de estudio y crea un ZIP local. Si aparece un error de preparación, corrígelo antes de volver a intentarlo.
5. La aplicación sube fotos antes de las fichas que las usan y conserva todos los bytes locales. El informe de migración verifica los recuentos del catálogo y los checksums antes de marcar el dispositivo como migrado.

## Verificar y recuperar

Al terminar, comprueba el informe: debe confirmar los recuentos del catálogo y cada checksum de foto antes de marcar la migración como verificada. Mantén el ZIP generado y compara el armario desde el otro dispositivo antes de depender de la sincronización.

Si cancelas el emparejamiento, se cierra el navegador o falla una petición, no se guarda un token de escritorio y el catálogo local no se modifica. Si la migración se interrumpe después de una subida, los originales y las copias de estudio siguen en `data/wardrobe/photos`; puedes reintentar cuando el servicio remoto esté disponible. Los conflictos se conservan como historial local para recuperar una versión mediante una nueva modificación, sin sobrescribir el historial remoto.

Para dejar de usar la sincronización, conserva la copia ZIP y los datos locales, desconecta el dispositivo desde el servicio remoto y elimina allí sus credenciales. No borres `wardrobe.db` ni las fotos locales como parte de esa desconexión.
