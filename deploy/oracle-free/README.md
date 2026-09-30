# Despliegue personal gratuito en Oracle Cloud

Esta carpeta prepara un único servidor ARM64 con Oracle Cloud Always Free. La API .NET sirve también la PWA, Caddy termina HTTPS y redirige al contenedor privado, PostgreSQL guarda el estado sincronizado y las fotos se guardan en un volumen de datos separado.

## Límites y seguridad

- El plan gratuito no ofrece una garantía de disponibilidad. Oracle puede recuperar instancias Always Free que considere inactivas; este servicio puede dejar de estar accesible y requerir recuperación manual.
- La instancia, la base y las fotos remotas vivirán en Oracle. El armario actual del PC y sus fotos no se copian automáticamente: la migración sigue siendo una acción separada desde la aplicación de escritorio.
- No abras los puertos 5432 (PostgreSQL) ni 8080 (API). Solo Caddy publica 80/443. Restringe SSH (22) a tu IP cuando sea posible.
- Usa una DNS A que apunte a la IP pública de la VM. Face ID/passkeys requieren un origen HTTPS con nombre DNS; una IP sola no sirve.
- El `.env` guarda el hash del token inicial y la contraseña de PostgreSQL. No lo envíes por chat, correo, repositorios ni capturas. `create-secrets.sh` lo crea con permisos `600` e imprime el token inicial una única vez.
- Antes de migrar ropa, prepara y verifica una copia del PC y configura copias del volumen de Oracle. La disponibilidad del plan gratuito no sustituye a una copia independiente.

## Aprovisionamiento en OCI

1. Crea la cuenta Oracle Cloud Free Tier y escoge con cuidado la región de inicio: los recursos Always Free dependen de esa región y puede faltar capacidad ARM gratuita.
2. Crea una VM Ubuntu ARM64 Ampere A1 dentro de los límites Always Free. Guarda la clave SSH privada únicamente en tu PC.
3. En la red de la VM, permite entrada TCP 80 y 443 desde Internet. Permite TCP 22 solo desde tu IP si puedes. No abras puertos de base de datos ni API.
4. Asigna una IP pública estable y configura una DNS A para el nombre HTTPS que quieras usar.
5. Adjunta un volumen de bloques Always Free y móntalo en `/srv/wardrobe`. Antes de formatear cualquier dispositivo, comprueba cuidadosamente su nombre, tamaño y UUID con `lsblk`; nunca supongas que un dispositivo concreto es el nuevo volumen. Añade el montaje persistente por UUID a `/etc/fstab` y comprueba que `mountpoint -q /srv/wardrobe` funciona tras reiniciar.
6. Instala Docker Engine y el complemento Docker Compose desde la documentación oficial para Ubuntu. Configura el servicio Docker para que dependa del montaje `/srv/wardrobe`, así no arrancará con datos en el disco de sistema si el volumen falta.
   Copia `deploy/oracle-free/docker.service.d/requires-data-volume.conf` a `/etc/systemd/system/docker.service.d/requires-data-volume.conf` y ejecuta `sudo systemctl daemon-reload`. Hazlo antes de arrancar Docker por primera vez con este despliegue.
7. Con el volumen montado, prepara las carpetas y permisos para los contenedores:

   ```bash
   sudo mkdir -p /srv/wardrobe/postgres /srv/wardrobe/photos
   sudo chown 999:999 /srv/wardrobe/postgres
   sudo chmod 700 /srv/wardrobe/postgres
   sudo chown 1654:1654 /srv/wardrobe/photos
   ```

   La imagen PostgreSQL Debian usa el UID 999 y la imagen ASP.NET usa `APP_UID` 1654. Si cambias las imágenes base, vuelve a comprobar estos UID antes de ajustar permisos.

## Copiar el código y arrancar

Transfiere solo el código fuente y `deploy/oracle-free` a `~/wardrobe` (la carpeta de tu usuario). **No copies `data/`, `staging/`, la base SQLite ni las fotos locales.** La API puede construir la PWA desde este mismo código; el contenedor no necesita el proyecto WPF.

Desde `/opt/wardrobe`, crea los secretos. El token que se imprime es necesario una sola vez para registrar la primera passkey; guárdalo temporalmente fuera del servidor y no lo incluyas en un comando ni en el historial del shell:

```bash
bash deploy/oracle-free/create-secrets.sh
```

Después, inicia el servicio solo cuando DNS apunte a la VM, el volumen esté montado y los secretos estén creados:

```bash
bash deploy/oracle-free/start.sh
```

La API aplicará las migraciones **solo a la PostgreSQL del despliegue** (`Database__ApplyMigrationsOnStart=true` en Compose). La configuración por defecto de desarrollo/local no activa migraciones automáticas. Comprueba `https://TU-DOMINIO/health`, abre la web y completa el alta inicial con el token y una passkey. Guarda el código de recuperación que la app muestre en ese momento.

Para actualizar el código, copia la nueva versión sin sobrescribir `.env` ni los directorios montados y vuelve a ejecutar `start.sh`. Para detener servicios: `docker compose --env-file deploy/oracle-free/.env -f deploy/oracle-free/compose.yaml down` (no uses `down -v`, porque eliminaría los volúmenes Docker de Caddy).

## Copias y recuperación

Los metadatos PostgreSQL y las fotos quedan en `/srv/wardrobe`, en el volumen de bloques adjunto; el script `start.sh` se niega a arrancar si ese montaje no está presente. Mantén una política de copia de volumen que quepa en la cuota Always Free y revisa en OCI que cada copia haya finalizado. Antes de migrar el inventario, practica la restauración en un volumen separado, no encima del único volumen activo.

Una copia guardada solo en la misma VM no protege contra la pérdida de esa VM. Conserva además la copia local completa del armario. No elimines ni reemplaces los datos locales tras una primera sincronización: primero verifica las prendas, las fotos y los checksums en el otro dispositivo.
