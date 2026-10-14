# Mi Ropero web mobile shell Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rediseñar la carcasa web móvil de Mi Ropero para que Inicio, Armario, Outfits y Ajustes sean claros, visuales y cómodos en iPhone.

**Architecture:** Se mantendrán rutas y estado Blazor existentes. `AppNavigation` será el único dueño de la navegación global, `MainLayout` alojará la cabecera mínima y CSS añadirá capas responsivas con mejora progresiva para blur y movimiento reducido.

**Tech Stack:** .NET 10, Blazor WebAssembly, CSS nativo, Microsoft Playwright, xUnit.

**Spec:** `docs/superpowers/specs/2026-10-14-web-mobile-shell-design.md`

## Global Constraints

- Conservar exactamente cuatro destinos globales: Inicio, Armario, Mis outfits y Ajustes.
- No modificar prendas, outfits, autenticación, sincronización ni semántica offline.
- Usar blur con alternativa sólida para navegadores sin `backdrop-filter`.
- Respetar `prefers-reduced-motion` y objetivos táctiles de al menos 44px.
- Mantener la experiencia de escritorio dentro de la cabecera, sin duplicar navegación.

## Review Focus

- Viewports 320px y 390px no introducen scroll horizontal ni ocultan el contenido tras la barra segura.
- Texto al 200% mantiene las cuatro acciones globales utilizables.
- Navegadores sin blur ven superficies opacas legibles.
- La preferencia de movimiento reducido elimina transformaciones animadas.
- El modo offline sigue exponiendo navegación, catálogos guardados y acciones locales.

---

## File structure

- `src/Wardrobe.Web/Components/AppNavigation.razor`: enlaces, iconos y estado activo de la navegación global.
- `src/Wardrobe.Web/Layout/MainLayout.razor`: carcasa de marca y ubicación de navegación por breakpoint.
- `src/Wardrobe.Web/wwwroot/css/app.css`: tokens, cápsula flotante, cabecera mínima, hojas contextuales y reglas responsivas.
- `src/Wardrobe.Web/Pages/Home.razor`, `Armario.razor`, `Outfits.razor`, `Ajustes.razor`: jerarquía visual y acciones contextuales de sus pantallas.
- `tests/Wardrobe.Web.Tests/PublishedTodayNavigationTests.cs`: interacción y geometría de navegación en dispositivos reales simulados.
- `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`: compatibilidad offline, zoom y ausencia de scroll horizontal.

### Task 1: Navegación global móvil y cabecera ligera

**Files:**
- Modify: `src/Wardrobe.Web/Components/AppNavigation.razor`
- Modify: `src/Wardrobe.Web/Layout/MainLayout.razor`
- Modify: `src/Wardrobe.Web/wwwroot/css/app.css`
- Test: `tests/Wardrobe.Web.Tests/PublishedTodayNavigationTests.cs`

**Interfaces:**
- Consumes: las rutas existentes `/`, `/armario`, `/outfits` y `/ajustes`.
- Produces: `.app-navigation` con cuatro enlaces, estado `aria-current="page"` y navegación responsiva.

- [ ] **Step 1: Write the failing mobile-shell test**

Añadir `HoyMobileShellUsesFloatingFourDestinationNavigation` que, en 390×844, compruebe cuatro enlaces, altura táctil mínima, cápsula separada del borde por el área segura y único enlace activo.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~HoyMobileShellUsesFloatingFourDestinationNavigation"`

Expected: FAIL porque la navegación actual está pegada al borde y no expone la nueva superficie.

- [ ] **Step 3: Implement the responsive global shell**

Actualizar `AppNavigation.razor`, `MainLayout.razor` y `app.css` para conservar los cuatro destinos y convertir la navegación móvil en cápsula flotante; en escritorio mantenerla integrada en la cabecera.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~HoyMobileShellUsesFloatingFourDestinationNavigation"`

Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/Wardrobe.Web/Components/AppNavigation.razor src/Wardrobe.Web/Layout/MainLayout.razor src/Wardrobe.Web/wwwroot/css/app.css tests/Wardrobe.Web.Tests/PublishedTodayNavigationTests.cs
git commit -m "feat: add mobile-first web navigation shell"
```

### Task 2: Capas visuales y superficies contextuales

**Files:**
- Modify: `src/Wardrobe.Web/wwwroot/css/app.css`
- Modify: `src/Wardrobe.Web/Pages/Home.razor`
- Modify: `src/Wardrobe.Web/Pages/Armario.razor`
- Modify: `src/Wardrobe.Web/Pages/Outfits.razor`
- Modify: `src/Wardrobe.Web/Pages/Ajustes.razor`
- Test: `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`

**Interfaces:**
- Consumes: clases `.page-heading`, `.catalog-controls`, `.security-card` y los componentes de estado existentes.
- Produces: clases de superficie reutilizables para Inicio, Armario, Outfits y Ajustes sin alterar operaciones de estado.

- [ ] **Step 1: Write the failing visual-resilience test**

Añadir `MobileShellRemainsLegibleWithReducedMotionAndLargeText` para cargar Inicio, Armario, Outfits y Ajustes a 320px y 390px, con zoom al 200% y preferencia de movimiento reducido; comprobar ancho, navegación y contenido principal accesibles.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~MobileShellRemainsLegibleWithReducedMotionAndLargeText"`

Expected: FAIL porque aún no existen las reglas explícitas de superficie y movimiento reducido del shell.

- [ ] **Step 3: Implement visual layering without behavior changes**

Crear tokens y clases CSS para paneles translúcidos con fallback sólido, cabecera contextual, tarjetas de acciones de Inicio y grupos de Ajustes. Reordenar solo markup de presentación en las cuatro páginas; conservar enlaces, eventos y componentes de estado.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~MobileShellRemainsLegibleWithReducedMotionAndLargeText"`

Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/Wardrobe.Web/wwwroot/css/app.css src/Wardrobe.Web/Pages/Home.razor src/Wardrobe.Web/Pages/Armario.razor src/Wardrobe.Web/Pages/Outfits.razor src/Wardrobe.Web/Pages/Ajustes.razor tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs
git commit -m "feat: layer mobile web wardrobe surfaces"
```

### Task 3: Verificación de app web

**Files:**
- Modify: `tests/Wardrobe.Web.Tests/PublishedTodayNavigationTests.cs`
- Modify: `tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs`

**Interfaces:**
- Consumes: carcasa publicada localmente y las cuatro rutas principales.
- Produces: evidencia reproducible de que el diseño no rompe navegación, accesibilidad táctil ni modo offline.

- [ ] **Step 1: Write the failing fallback test**

Añadir al test del shell una comprobación de que `@supports not (backdrop-filter: blur(1px))` mantiene un fondo opaco en la barra de navegación.

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~HoyMobileShellUsesFloatingFourDestinationNavigation"`

Expected: FAIL por ausencia del fallback CSS verificable.

- [ ] **Step 3: Implement the blur fallback and visual captures**

Añadir `@supports` en `app.css`; ampliar los escenarios Playwright de móvil, paisaje y 200% para guardar capturas de revisión sin depender de datos externos.

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/Wardrobe.Web.Tests/Wardrobe.Web.Tests.csproj -c Release --no-restore --filter "FullyQualifiedName~HoyMobileShellUsesFloatingFourDestinationNavigation|FullyQualifiedName~MobileShellRemainsLegibleWithReducedMotionAndLargeText"`

Expected: PASS.

- [ ] **Step 5: Commit**

```powershell
git add src/Wardrobe.Web/wwwroot/css/app.css tests/Wardrobe.Web.Tests/PublishedTodayNavigationTests.cs tests/Wardrobe.Web.Tests/PublishedPwaOfflineTests.cs
git commit -m "test: cover mobile web shell fallbacks"
```

### Task 4: Integración, fusión y publicación

**Files:**
- Merge: `codex/desktop-navigation-refine`
- Merge target: `main`

**Interfaces:**
- Consumes: commits verificados de la carcasa web y el commit de navegación de escritorio `cd3ec04`.
- Produces: una única `main` publicada con la mejora web y el rediseño de escritorio.

- [ ] **Step 1: Verify the whole solution before integration**

Run: `dotnet build Wardrobe.sln -c Release --no-restore` and the focused web and desktop smoke commands.

Expected: build passes; report pre-existing unrelated test failures separately if the full suite still has them.

- [ ] **Step 2: Merge the verified desktop branch into the web branch**

Run: `git merge --no-ff codex/desktop-navigation-refine -m "merge: modernize desktop navigation"`

Expected: clean merge or explicit conflict resolution limited to shared files.

- [ ] **Step 3: Merge to main and push**

Run: `git switch main`, `git merge --no-ff codex/web-mobile-shell`, `git push origin main`.

Expected: `main` contains both designs and the configured Vercel deployment begins from the push.

- [ ] **Step 4: Verify the published web app**

Check the deployment and perform the existing mobile navigation smoke against the production URL before reporting it as published.
