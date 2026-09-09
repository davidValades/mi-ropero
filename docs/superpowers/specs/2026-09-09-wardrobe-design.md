# Ropero digital local — diseño aprobado

## Objetivo

Crear una aplicación de escritorio local para consultar y mantener un inventario personal de ropa. La primera batería se importa manualmente desde el iPhone conectado por USB; no se usa IA y el iPhone no se modifica.

## Arquitectura

- Aplicación Windows de escritorio con .NET 10 y WPF.
- Persistencia local con SQLite.
- Imágenes almacenadas en el propio directorio de datos de la aplicación, no en una nube.
- Importación explícita desde una carpeta seleccionada por el usuario; la app no intentará adivinar prendas ni clasificar imágenes automáticamente.

## Biblioteca de fotos

Cada prenda tiene un identificador estable y una carpeta propia:

```text
data/wardrobe/photos/W001/front.jpg
data/wardrobe/photos/W001/back.jpg
data/wardrobe/photos/W001/label-01.jpg
data/wardrobe/photos/W001/detail-01.jpg
```

Reglas:

- `front.jpg`: vista principal.
- `back.jpg`: vista trasera cuando exista.
- `label-01.jpg`, `label-02.jpg`: etiquetas, marca, talla, composición o precio.
- `detail-01.jpg`, `detail-02.jpg`: detalles, segunda vista o fotografía que aún no se puede asignar con seguridad.
- Los archivos de trabajo se normalizan a JPG para que la app los pueda mostrar de forma consistente.
- La base de datos conservará `sourceFileName` y `sourceRelativePath` para poder auditar el origen y volver a asignar el papel de una foto sin tocar el original.
- La nomenclatura es una convención de presentación, no una afirmación de que una foto dudosa sea realmente frontal, trasera o de etiqueta. Las fotos provisionales quedan marcadas para revisión.

## Tratamiento de estudio

La app generará una copia final de presentación para cada foto, manteniendo la prenda real y sin usar IA:

- lienzo vertical 4:5;
- fondo crema neutro uniforme;
- orientación corregida y proporción original preservada;
- prenda completa centrada dentro de un margen seguro, sin deformarla ni cortarla;
- acabado visual propio y consistente para catálogo, aplicable también a etiquetas y detalles.

La fuente se conservará durante el procesamiento y se registrará una huella de cada archivo. La app solo podrá limpiar las copias locales de origen después de generar correctamente la versión final y de que el resultado haya sido validado. Las fotografías del iPhone no se borrarán ni modificarán desde la app.

## Datos de una prenda

Campos iniciales:

- `id`: identificador local, por ejemplo `W001`.
- `category` y `subcategory`: camiseta, pantalón, sudadera, calzado, etc.
- `brand`, `model`, `size`, `materials`.
- `colors`: uno o varios colores con nombre y valor cromático opcional.
- `season` y `uses`: temporada y ocasiones de uso.
- `price`: precio de compra, opcional.
- `purchaseYear`: año de compra, opcional; entero validado entre 1900 y el año actual más uno.
- `condition`: estado editable, inicialmente `unknown`.
- `notes`: observaciones y dudas de revisión.

Estados disponibles:

`unknown`, `new`, `like-new`, `good`, `worn`, `damaged`.

El estado se editará desde la ficha de la prenda y se guardará en SQLite. El año de compra también será editable, pero podrá permanecer vacío cuando no se conozca.

## Interfaz prevista

1. Catálogo con tarjetas, búsqueda y filtros por categoría, color, temporada, estado y año de compra.
2. Ficha editable con datos de la prenda, galería de fotos y asignación de papel (`front`, `back`, `label`, `detail`).
3. Importador manual para seleccionar fotos y datos al registrar nuevas prendas.
4. Vista de combinaciones y guía cromática basada en datos introducidos por el usuario, sin generación automática.

5. Vista de recomendaciones por reglas: una prenda base podrá sugerir prendas superiores, inferiores y calzado compatibles por familia cromática, contraste, temporada y ocasión. Cada sugerencia mostrará el motivo de la combinación y podrá marcarse como favorita o descartarse.

## Primera batería

La clasificación inicial se considera provisional. Las agrupaciones de baja confianza y las fotos cuya correspondencia no es segura se mantienen separadas y con una nota de revisión. La app no debe ocultarlas ni fusionarlas automáticamente.
