# Activar la sincronización privada de escritorio

La aplicación de escritorio sigue siendo local hasta que la conectes y confirmes la migración inicial. El destino predeterminado es `https://mi-ropero.vercel.app`; para usar otro origen HTTPS, configura `WARDROBE_API_BASE_URL` antes de iniciar la app. No sincroniza directamente `wardrobe.db`, su diario SQLite ni la carpeta de fotos: transmite operaciones y fotografías identificadas por checksum a través de la API privada. Nada se envía al abrir la aplicación.

## Antes de conectar nada

1. Desde **Gestionar → Papelera y copias**, crea una **Copia completa** y guárdala también fuera del PC. Conserva el ZIP hasta que hayas verificado la migración en ambos dispositivos.
2. Confirma que puedes entrar en la PWA privada con tu passkey y que la API está disponible. La app no crea cuentas ni cambia la configuración de Render, Vercel o Supabase.
3. Al conectar, se abre `/desktop-pair` en el navegador del sistema. Desde la PWA del móvil donde ya tienes acceso, entra en **Seguridad → Crear código / QR** y pega el código en el ordenador. No necesitas otra passkey ni Windows Hello. La autorización se envía una vez mediante un formulario POST al listener `127.0.0.1`; el token no aparece en la URL y se protege con DPAPI para tu usuario de Windows. WPF no recibe ni guarda datos biométricos. El flujo con passkey sigue disponible como alternativa.

## Emparejar y preparar la migración

1. En **Gestionar → Sincronización**, pulsa **Conectar**.
2. En el móvil, abre **Seguridad → Crear código / QR**. En la pestaña que abrió la app, pega ese código y pulsa **Conectar con código**. Caduca a los diez minutos y solo sirve una vez; no lo compartas. Si cancelas, cierras el navegador o no vuelve la autorización correcta, no se guarda la credencial en el PC. Crea otro código y vuelve a pulsar Conectar si el intento anterior caducó.
3. Vuelve a la aplicación y comprueba que muestra el dispositivo conectado y no un mensaje de error recuperable. El token de dispositivo se protege para el usuario actual de Windows mediante DPAPI; no se muestra ni se guarda en archivos de proyecto.
4. Pulsa **Revisar y migrar armario…**. Primero se comprueban las prendas y las fotos sin subir nada; después aparece una confirmación con el alcance. Solo al aceptar se crea un ZIP local y comienza el envío. Si aparece un error de preparación, corrígelo antes de volver a intentarlo.
5. La aplicación sube fotos antes de las fichas que las usan y conserva todos los bytes locales. El informe de migración verifica los recuentos del catálogo y los checksums antes de marcar el dispositivo como migrado.

## Verificar y recuperar

Si el navegador mostró **No se pudo validar el emparejamiento**, cierra esa pestaña local y empieza un intento nuevo desde **Conectar**. El código puede haberse consumido antes de que llegara la autorización al escritorio: crea otro código, no reutilices el anterior. Si acabas de actualizar la web, recarga la nueva página de emparejamiento antes de introducirlo; no borres los datos del navegador ni los outfits sin sincronizar. El envío HTTPS al receptor local conserva únicamente el origen público de la web, nunca la ruta ni los parámetros en el referrer; el escritorio sigue validando el origen exacto, el estado aleatorio y la caducidad.

La identidad del diario local se vincula al dispositivo autorizado tanto al conectar como al abrir la app con una credencial guardada. Al renovar la conexión se conservan las claves de las operaciones pendientes para recuperar cualquier confirmación perdida sin duplicar cambios. Si el servidor confirma que un intento anterior fue rechazado por identidad (`invalid_operation`), se conserva el recibo histórico y se crea un nuevo intento local con el mismo contenido y fecha; solo se reintenta una vez por sincronización. Las operaciones aceptadas y los conflictos no renuevan sus claves por este mecanismo.

Para entrar solo en el navegador del ordenador, abre `https://mi-ropero.vercel.app/emparejar` y usa otro código nuevo del móvil. Esa sesión utiliza una cookie HttpOnly/Secure; no se entrega el token al almacenamiento local del navegador. La sesión del navegador y la de la app de escritorio son dispositivos independientes y se pueden revocar desde Seguridad. La sesión caduca según la configuración del servidor (30 días por defecto); entonces necesitarás un código nuevo. Los códigos caducados, usados o creados por un dispositivo revocado no autorizan ningún acceso. No hay cambios en la base de datos para activar este flujo.

Al renovar un navegador, se conserva su identidad y su cola de outfits pendientes. Si lo revocaste y quieres autorizarlo otra vez, marca **Registrar como dispositivo nuevo** al emparejar: se crea un acceso distinto sin reactivar el revocado y se conservan las operaciones pendientes con sus claves de idempotencia.

Al terminar, comprueba el informe: debe confirmar los recuentos del catálogo y cada checksum de foto antes de marcar la migración como verificada. Mantén el ZIP generado y compara el armario desde el otro dispositivo antes de depender de la sincronización.

Si cancelas el emparejamiento, se cierra el navegador o falla una petición, no se guarda un token de escritorio y el catálogo local no se modifica. Si la migración se interrumpe después de una subida, los originales y las copias de estudio siguen en `data/wardrobe/photos`; puedes reintentar cuando el servicio remoto esté disponible. Los conflictos se conservan como historial local para recuperar una versión mediante una nueva modificación, sin sobrescribir el historial remoto.

Para dejar de usar la sincronización, conserva la copia ZIP y los datos locales, desconecta el dispositivo desde el servicio remoto y elimina allí sus credenciales. No borres `wardrobe.db` ni las fotos locales como parte de esa desconexión.
