# Plan de implementación — ropero digital local

## Alcance

Construir la primera versión de escritorio sin IA, usando la biblioteca local de fotos ya preparada y permitiendo editar el estado de cada prenda desde la aplicación.

## Fases

1. Crear la solución WPF .NET 10 y los proyectos de dominio, persistencia y aplicación.
2. Escribir primero las pruebas del modelo: validación de año, estados permitidos, rutas de foto y conservación del nombre original.
3. Implementar el modelo `ClothingItem`, `ClothingPhoto` y los valores de `Condition`.
4. Implementar SQLite, repositorio y migración/seed de la primera batería con `condition = unknown` y `purchaseYear = null`.
5. Implementar la pantalla de catálogo y la ficha editable; verificar que cambiar el estado persiste después de cerrar y abrir.
6. Implementar la clasificación jerárquica por tipo de prenda y sus filtros.
7. Implementar el procesador local de estudio: salida 4:5, fondo crema, orientación corregida, centrado sin deformación, fuente conservada hasta validación y limpieza local opcional.
8. Implementar importación manual de una prenda con fotos `front`, `back`, `label` y `detail`.
9. Añadir familias cromáticas, guía visual y un recomendador determinista de conjuntos con explicación.
10. Ejecutar build, pruebas, una prueba de persistencia en disco y una verificación visual de la interfaz.

## Criterios de aceptación

- Las 42 prendas de la primera batería tienen 99 imágenes locales accesibles por rutas estables.
- Ninguna operación de importación modifica o elimina las fotos originales del iPhone.
- Una prenda puede guardarse sin año de compra y puede actualizarlo posteriormente.
- El estado se puede cambiar desde la ficha, se valida y se conserva al reiniciar la app.
- Las fotos se muestran por papel y mantienen su nombre de origen para auditoría.
- No hay llamadas de red ni clasificación mediante IA.
