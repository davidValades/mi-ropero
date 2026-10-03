# Revisión del estilo de las prendas

El perfil describe el diseño y uso real, nunca se deduce de la marca. Las prendas dudosas quedan **Sin revisar** y se pueden elegir manualmente. La clasificación no modifica fotografías, outfits, tallas ni otros datos.

## Preparar y comprobar sin modificar el catálogo

```powershell
dotnet run --project tools/Wardrobe.StyleReview -- export --database "ruta/wardrobe.db" --output "ruta/review.json"
dotnet run --project tools/Wardrobe.StyleReview -- check --database "ruta/wardrobe.db" --manifest "ruta/review.json"
```

Export y check leen una instantánea consistente mediante la API de backup SQLite, incluyendo WAL confirmado. Cualquier migración necesaria ocurre únicamente en una copia temporal. Nunca inicializan la base instalada. Export no sobrescribe un manifiesto existente.

Cada fila contiene `itemId`, `expectedFingerprint`, `profile` y `evidence`. Perfil: 0 Sin revisar, 1 Entrenamiento, 2 Casual urbano, 3 Casual arreglado, 4 De vestir, 5 Playa. Anota qué fotografía o dato justifica el perfil. Un perfil conocido sin evidencia, una huella incorrecta, un ID repetido o un valor inválido se rechazan antes de escribir. Conserva el manifiesto en un lugar privado, fuera de Git.

Las filas con perfil 0 y evidencia vacía son **Pending**: no producen cambios, ni siquiera si la prenda ya estaba clasificada. Para restablecer explícitamente un perfil a Sin revisar, añade evidencia y usa una huella actual. Si necesitas revisar una ficha cambiada, vuelve a exportar a otro archivo y revisa la nueva evidencia; no fuerces una huella antigua.

## Aplicar después de publicar la API compatible

Para conservar una instantánea de la revisión visual, export admite `--snapshot-output "ruta/review-snapshot.db"`. El catálogo original se abre en modo de solo lectura; el archivo de copia y el manifiesto deben ser nuevos y distintos. También esta copia contiene datos privados: no subirla a Git.

Guarda y cierra Mi Ropero. No aplicar antes del gate de publicación ni mientras se esté sincronizando.

```powershell
dotnet run --project tools/Wardrobe.StyleReview -- apply --database "ruta/wardrobe.db" --manifest "ruta/review.json" --backup-directory "ruta/backups" --confirm
```

Apply exige confirmación, rechaza la app de escritorio abierta y crea una copia SQLite con nombre único, verificada con `quick_check`, antes de migrar o editar. No guarda fotografías porque no las modifica; conserva las copias de seguridad completas existentes.

Cada prenda se compara y cambia dentro de una transacción junto con la operación de la cola de sincronización. `Applied` cambia solo el perfil. `AlreadyApplied` significa únicamente que el perfil ya coincide: no confirma el resto de los metadatos y no añade operaciones. `Stale` o `Missing` dejan esa fila sin tocar. No hay atomicidad global entre filas: pueden aplicarse las válidas aunque otras diverjan. Salida 0: revisión sin rechazos; 2: divergencias; 1: error o argumentos inválidos. Repetir un manifiesto aplicado no duplica operaciones.

Después, sincroniza con el flujo de escritorio ya emparejado y verifica que no queden operaciones rechazadas o pendientes, los perfiles lleguen a la web y las fotos de estudio y los outfits previos permanezcan intactos. No borres IndexedDB para actualizar la web. Conserva el backup y el resultado de la aplicación para recuperación.

Una copia web antigua que aún no guardaba `styleProfile` vuelve a descargar el catálogo completo al cargar la versión nueva. Conserva el resto de la copia local y las operaciones pendientes; la comparación transaccional sigue rechazando escrituras desactualizadas. Un perfil explícitamente **Sin revisar** no provoca descargas completas repetidas. Guarda primero cualquier borrador abierto antes de recargar una pestaña antigua.

## Prueba local sin datos reales

```powershell
dotnet test tests/Wardrobe.Domain.Tests --filter StyleReview
dotnet run --project tests/Wardrobe.App.Smoke -- .superpowers/sdd/2026-10-03-outfit-style-compatibility/artifacts --style-regression-check
```

El segundo comando crea un catálogo y fotografías sintéticos y prueba edición, recomendaciones, elección manual, búsqueda, cancelación y creación de outfits. No usa la app instalada.
