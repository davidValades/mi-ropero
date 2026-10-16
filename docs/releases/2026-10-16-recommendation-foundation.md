# Base compatible para recomendaciones — 16 de octubre de 2026

Actualización técnica incremental. No completa el rediseño de recomendaciones aprobado.

## Incluido

- Atributos opcionales de calzado, estampado y corte, con lectura de versiones anteriores y preservación del texto original.
- Evaluación compartida de coherencia, sin inferir atributos desde marca o precio. Todavía no se conecta al generador visible.
- API privada de preferencias de combinaciones exactas, con versiones, operaciones idempotentes y eliminación reversible.
- Persistencia y recuperación offline de preferencias en web y escritorio, sin registrar usos ni guardar outfits al reaccionar.
- Protección frente a sobrescrituras entre pestañas y separación entre estado aceptado y cambios locales pendientes.
- Actualización de las pruebas del flujo rápido de «Me lo pongo hoy».

## Límites de esta publicación

`/health` no anuncia `recommendationProtocol`. Los clientes normales no activan las escrituras nuevas ni muestran botones de reacción. El motor de recomendaciones actual sigue siendo el utilizado por Inicio, la ficha y el editor.

Quedan pendientes el contexto de recomendaciones/historial, la nueva búsqueda y selección diversa, la integración visual y la validación final del plan completo. No se actualiza la instalación de escritorio ni se modifica el inventario o las fotografías del usuario.

## Base de datos

La migración EF `20261015213501_AddOutfitPreferences` añade únicamente la tabla de preferencias, activa RLS sin políticas públicas y revoca permisos de acceso directo de clientes. La API continúa realizando el control por propietario con su conexión de servidor. No se reescriben prendas existentes.

Aplicar la migración compatible antes de verificar el endpoint nuevo. Mantener la capacidad desactivada hasta completar el resto del plan.

## Verificación previa a la fusión

- Dominio: 523 pruebas superadas; API: 199; contratos: 37; PostgreSQL real temporal: 10; web completa: 723. Sin fallos ni pruebas omitidas en estas ejecuciones finales.
- Rutas y empaquetado de Vercel: 8 pruebas superadas. Escritorio: compilación Release sin errores; instalación local sin cambios.
- La prueba de caché antigua reprodujo el fallo antes de corregirlo y pasó después. La revisión independiente cerró el bloqueo de compatibilidad.
- Se estabilizó únicamente la prueba de geometría de la foto en pantalla corta: lectura conjunta y espera acotada, sin alterar el diseño ni relajar sus límites. La batería web completa posterior pasó.

## Mantenimiento pendiente

Las compilaciones notifican avisos de vulnerabilidad previos en `Microsoft.AspNetCore.Components.WebAssembly.Server` 10.0.12 y en `SixLabors.ImageSharp` 3.1.12 (escritorio). Esta entrega no actualiza esas dependencias. Los avisos de Blazor afectan al depurador/servidor de desarrollo; el contenedor de producción se ejecuta en `Production` sin habilitar el depurador de WebAssembly.

Referencias oficiales: [Blazor, expresiones del depurador](https://github.com/advisories/GHSA-g27p-qf6j-c96c), [Blazor, página de depuración](https://github.com/advisories/GHSA-qjpx-jqm5-h2c4).
