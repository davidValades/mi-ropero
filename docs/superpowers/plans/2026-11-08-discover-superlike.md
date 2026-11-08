# Superlike en Descubrir Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Ejecutar por tareas con pruebas y revisión independiente.

**Goal:** Superlike reversible, sincronizado y con gesto protegido en la web publicada.
**Architecture:** Indicador aditivo sobre Like; perfil compartido y capacidad independiente. Mantener la seguridad causal existente.
**Tech Stack:** .NET 10, Blazor WASM, IndexedDB, ASP.NET Core, SQLite/PostgreSQL, Playwright.
**Spec:** docs/superpowers/specs/2026-11-08-discover-superlike-design.md

## Global Constraints

- Peso 2 antes de suavizar; soporte independiente sigue contando cada combinación una vez; 65/25/10.
- Mantener 320 ms, tolerancia unificada de 16 px y subida mínima 80 px. No escribir superlikes al hacer scroll o cancelar. Ajuste posterior documentado en la especificación para corregir la cancelación por pequeños movimientos.
- No tocar inventario real, workflows ni paquetes. No instalar/cerrar el escritorio para esta entrega web.
- Guardar, deshacer y sincronizar manteniendo identificadores/versiones. APIs incompatibles retienen operaciones de intensidad y sus dependientes.

## Review Focus

- Clientes anteriores no pueden recibir un enum desconocido.
- Deshacer like→superlike debe recuperar el like anterior sin perder intensidad en otros casos.
- Un solo superlike no satisface soporte de tres conjuntos diferentes.
- El navegador debe permitir scroll vertical antes de armar el gesto y bloquearlo solo durante un arrastre deliberado.
- Desconectar o cambiar identidad durante animación nunca guarda un voto ajeno.

## Tarea 1: Perfil compartido (trabajador independiente)

Archivos: Domain/OutfitPreference.cs y OutfitTasteProfile.cs; RecommendationSearch; TodayOutfitService; mapeadores WebCatalogMapper y WardrobeDashboard; pruebas del dominio y Today.
Interfaz: `OutfitPreference.IsSuperLike` bool init (default false), `OutfitTasteProfile.ExactRank` distingue el like fuerte sin cambiar los rangos existentes.

- [ ] Escribir regresiones de peso, soporte independiente, reemplazo y orden; observar fallo antes de implementación.
- [ ] Implementar peso y propagar intensidad a los consumidores compartidos.
- [ ] Ejecutar pruebas focalizadas y documentar los nombres y resultados.

## Tarea 2: Contrato y sincronización

Archivos: OutfitPreferenceContracts, SyncCapabilities, API de preferencias/health, estado local/persistido, WebSyncClient y PwaWardrobeState.DiscoverPreferences; suites API/Web/PostgreSQL.
Interfaz: snapshot `IsSuperLike` y `SuperLikeProtocol`; capacidad `SuperLikeProtocol`; receipt con intensidad actual/anterior. Setter conserva llamada existente y añade bool opcional tras CancellationToken.

- [ ] Añadir pruebas de roundtrip, entrada inválida, replay y recuperación de intensidad mediante deshacer.
- [ ] Incorporar campos aditivos y validación. Propagar capacidad por identidad a IndexedDB.
- [ ] Retener operaciones de intensidad y deshacer frente a API anterior sin bloquear el resto.
- [ ] Comprobar suites focalizadas API/Web, almacén serializado y PostgreSQL temporal nativo.

## Tarea 3: Gesto y presentación

Archivos: Descubrir.razor/.cs/.css/.js y DiscoverGestureInterop; PublishedDiscoverTests.
Interfaz: callback separado `SuperLikeDiscover(key)`, botón y ArrowUp; `dismiss(key,liked,superLiked=false)`.

- [ ] Añadir pruebas de botón, teclado, gesto CDP real y scroll/cancelación sin escritura; observar fallo antes del cambio.
- [ ] Añadir estrella/rótulo azul y salida hacia arriba. Entrada táctil distingue scroll rápido de mantener 320 ms.
- [ ] Verificar movimiento reducido, fallo de almacenamiento y regresiones de los votos laterales.

## Tarea 4: Integración y publicación

- [ ] Revisión independiente focalizada de sincronización, pesos y gesto. Resolver hallazgos importantes.
- [ ] Ejecutar verificaciones necesarias, analizar TRX y compilar escritorio compartido.
- [ ] Commit y fusión sobre main remoto comprobando igualdad del árbol; usar conectores si Git carece de autenticación.
- [ ] Verificar Render `/health` con capacidad nueva y Vercel READY para el commit publicado. Comparar módulo público con fuente verificada y registrar recibo local.
