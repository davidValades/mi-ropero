# Descubrir en una pantalla Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Mostrar todo el conjunto y los controles en una pantalla, sin scroll en Descubrir.
**Architecture:** CSS de ruta delimita el shell y el espacio útil. La página organiza cabecera, tarjeta y acciones; DiscoverCardView distribuye las imágenes sin recortar. Un diálogo reutiliza la gestión de foco existente.
**Tech Stack:** Blazor WASM .NET 10, CSS, JavaScript collocated, Playwright/xUnit.
**Spec:** `docs/superpowers/specs/2026-11-09-discover-screen-design.md`.

## Global Constraints
- Petición posterior del usuario: sustituir la pulsación de 320 ms por arrastre directo (plan `2026-11-09-discover-direct-drag.md`), conservando tolerancia de dirección 16 px y subida 80 px; votos, pesos y datos intactos.
- Navegación visible y desbloqueo del scroll al salir de Descubrir.
- Skeleton y fotos con la misma geometría; fotos completas con contain.
- No tocar API, paquetes, workflows ni inventario real.

## Review Focus
- 320×568 y horizontal: acciones visibles sin solapamiento ni scroll.
- 3 a 12 prendas: imágenes completas, ninguna fuera de la tarjeta.
- Ayuda: foco, Escape, retorno y scroll solo dentro del diálogo.
- Navegar fuera: volver a poder hacer scroll y usar navegación.
- Carga/fallos de foto: tamaño estable y acción de reintentar disponible.

### Task 1: Pantalla y collage
**Files:** Descubrir.razor/.razor.cs/.razor.css/.razor.js, DiscoverCardView.razor/.razor.css, wwwroot/css/app.css, nuevo diálogo de ayuda, PublishedDiscoverViewportTests.cs y guardas táctiles existentes.
**Interfaces:** conservar DiscoverGestureInterop y DiscoverCardView(Card,Garments); diálogo recibe RenderFragment de valoración opcional y OnClosed.
- [x] Añadir y observar fallar las mediciones de viewport en Chromium/WebKit.
- [x] Acotar shell y página, compactar controles y mover explicaciones al diálogo.
- [x] Adaptar collage por número de prendas y posición del pantalón.
- [x] Medir capturas, skeleton, gestos, ayuda y navegación posterior.
- [x] Revisión independiente y comprobación del diff final.

### Task 2: Entrega
- [x] Documentar resultados, límites y capturas.
- [x] Dejar el cambio preparado para integrar/publicar conforme a la autorización del usuario.

Ejecución y revisión completadas. Resultados, decisiones de horizontal/texto ampliado y límites en `2026-11-09-discover-screen-verification.md`.
