# Mi Ropero web: navegación móvil y superficies visuales

## Objetivo

Hacer que Mi Ropero se sienta nativa en iPhone: navegación inmediata, contenido fotográfico dominante y controles visibles solo cuando aportan una decisión. El rediseño no modifica prendas, outfits, sincronización ni el modelo de autenticación.

## Estructura de navegación

La navegación principal contiene cuatro destinos: Inicio, Armario, Outfits y Ajustes. En móvil será una cápsula flotante fijada sobre el área segura inferior. Cada destino conserva icono y etiqueta; el activo usa una pastilla con contraste alto. En escritorio la misma navegación permanece integrada en la cabecera, sin duplicarse.

La cabecera móvil solo muestra la marca y una acción contextual cuando existe. Los enlaces secundarios, como Estadísticas, seguirán dentro de la sección a la que pertenecen, no como un quinto destino principal.

## Capas y movimiento

El fondo conserva la paleta crema y verde del armario. La cápsula de navegación, cabecera contextual y modales emplean una superficie semitransparente con `backdrop-filter` cuando el navegador lo admite; el color sólido equivalente cubre los navegadores sin soporte. Las tarjetas no usarán blur para proteger la legibilidad y el rendimiento de iPhone.

Las transiciones se limitan a opacidad y desplazamiento corto. Se desactivan para `prefers-reduced-motion`.

## Pantallas

- Inicio: el contenido de Hoy abre con una superficie principal y accesos táctiles a Armario, Crear outfit y Estadísticas.
- Armario: el catálogo prioriza las fotografías. Búsqueda y filtros se muestran desde un botón contextual como hoja móvil, en lugar de mantener controles altos en la página.
- Outfits: mantiene su flujo actual y gana la misma cabecera y ritmo visual.
- Ajustes: organiza cuenta, sincronización, datos y seguridad en tarjetas breves y separadas.

## Compatibilidad y verificación

Se reutilizan las rutas, componentes y estado Blazor existentes. Las pruebas deben comprobar rutas principales, que la barra tiene cuatro destinos, que el destino activo es distinguible y que no se rompe el modo sin conexión. La verificación visual incluirá viewport móvil y escritorio, además de `prefers-reduced-motion`.
