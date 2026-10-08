# Fotos seguras y escritorio coherente con la web

Fecha: 2026-10-07. David aprobó la especificación, los tres planes y su ejecución nativa en conversación. La implementación comienza por el recorte seguro. No autoriza instalación, integración ni publicación.

## Objetivo y límites

David quiere que una foto de ropa conserve la prenda, en vez de quedarse únicamente con sus letras; poder elegir la versión original o la de estudio como foto principal del escritorio; y disponer en escritorio de Hoy, tiempo local, sugerencias y los accesos acordados de estadísticas y preferencias. Se mantiene la app Windows nativa, el inventario existente y la sincronización actual con la web.

El trabajo se divide en tres bloques verificables: recorte; elección de foto; paridad funcional del escritorio. No convierte la app en una ventana de navegador, añade un nuevo OCR de etiquetas, genera prendas con IA, regenera el armario en lote ni incorpora calendarios o recomendaciones de tiendas. La paridad aquí tiene el alcance concreto descrito abajo; no promete trasladar cualquier función futura de la web automáticamente.

## Evidencia y diagnóstico pendiente

En el flujo revisado, `StudioPhotoProcessor` separa el fondo mediante GrabCut y un recorrido conectado desde el borde. Ese recorrido compara colores de píxeles vecinos, por lo que puede avanzar gradualmente a través de una prenda clara; después se conserva el componente restante mayor. El umbral de superficie actual permite aceptar un fragmento que ocupe algo más del 1 % de la imagen. Este camino puede explicar que sobrevivan letras oscuras y desaparezca la tela, pero todavía no se ha reproducido con una foto real que David haya señalado como defectuosa.

Además, `ProcessManualCrop` vuelve a ejecutar la separación automática y borra la advertencia de revisión si se escribió el archivo. `PhotoViewer` permite alternar Original/Estudio solo durante la visualización; las tarjetas siguen escogiendo Estudio por existencia de archivo. `LocalPhotoProvider` sincroniza exclusivamente las versiones de estudio. Los servicios de Hoy y meteorología están actualmente en el proyecto web y dependen de adaptadores de navegador.

Se conservará esta distinción entre lo observado en código, los defectos reproducidos por tests y la calidad comprobada visualmente. No se afirmará que un recorte comprende semánticamente cualquier prenda.

## 1. Recorte seguro, sin IA

### Flujo y protección de archivos

- La fuente se conserva. Un nuevo resultado se escribe en un archivo temporal propio, nunca directamente encima de una foto aprobada.
- Antes de guardar una nueva foto preparada o reemplazar una existente, mostrar Original y Resultado y exigir una acción explícita: Aplicar resultado, Conservar imagen completa o Cancelar. La vista previa no constituye aprobación.
- Si la separación es dudosa, conservar la imagen completa en la previsualización, explicar el motivo y proponer encuadre manual. No activar silenciosamente un fragmento ni presentarlo como un recorte válido.
- Aplicar publica únicamente el resultado revisado. Un fallo de archivo o persistencia conserva la versión anterior y la fuente, deja un error claro y no marca la revisión como resuelta.
- Las fotografías ya aprobadas, incluidas las generadas con IA anteriormente, no se reemplazan al arrancar ni al actualizar el procesador. Rehacer una foto es una acción individual del usuario.

### Separación y encuadre

Corregir el recorrido de fondo para que la similitud local no permita invadir indefinidamente una región de tela a través de gradientes. La validación del resultado debe considerar superficie conservada, extensión espacial, fragmentación y coherencia con la imagen de entrada; conservar el componente mayor o superar el 1 % no acredita una prenda completa. La validación no elimina logos ni letras que estén dentro de una prenda conservada.

Separar dos acciones en el editor: Encuadrar conserva todos los píxeles del rectángulo elegido y no ejecuta después otra eliminación de fondo; Separar fondo es una operación opcional, con su propia vista previa y revisión. El encuadre manual no debe suprimir una advertencia de separación por el mero hecho de guardar un archivo.

Mantener formato vertical 4:5, fondo crema existente y WebP para nuevos resultados. Encajar sin deformar ni cortar mangas, perneras o zapatos; el usuario puede ajustar el encuadre. En Conservar imagen completa se mantiene visible su fondo original dentro del lienzo: no se promete haberlo eliminado. No se suavizan tejidos o estampados para aparentar un recorte correcto.

Las fotos de etiqueta siguen disponibles para consulta, pero no se seleccionan automáticamente como portada ni se someten a una supuesta detección de prenda para usarlas como portada.

## 2. Foto principal del escritorio

En el visor/editor añadir Usar como principal. El usuario puede elegir una foto de la prenda y su variante Original o Estudio, comparar ambas y confirmar. Los cambios se reflejan en tarjetas del armario, detalles, selectores y propuestas de outfits del escritorio, y persisten al cerrar y volver a abrir la app.

Guardar una preferencia local por prenda: identificador, ruta relativa de la foto perteneciente a esa prenda y variante. No almacenar rutas externas arbitrarias. Validar pertenencia al catálogo y al conjunto de fotos de la prenda antes de leer o guardar. Reutilizar un único resolvedor de presentación para que las superficies no elijan variantes contradictorias.

Sin preferencia, usar una foto de estudio aprobada frontal; después una alternativa de prenda disponible, nunca una etiqueta por defecto. Si falta la variante elegida, informar y mostrar una alternativa disponible sin borrar ni sobrescribir la elección persistida. Si falta el original, deshabilitar su selección y explicarlo; no reconstruirlo a partir de Estudio. Una preferencia malformada no bloquea el catálogo y una escritura fallida no se presenta como guardada.

### Límite explícito de sincronización

Esta elección es de presentación local del escritorio. No modifica por sí sola el payload de prendas ni la política aceptada de subir solo fotos de estudio. La web continuará mostrando las fotografías de estudio sincronizadas; elegir Original en Windows no sube originales al servidor. Una foto pendiente de revisión no se publicará como estudio aprobado: la sincronización mostrará el motivo y conservará la operación pendiente, sin fallback a original.

Compartir también la elección de originales con móvil/web requeriría acordar expresamente esa nueva política de subida y su contrato de sincronización; queda fuera de esta entrega. No se borran originales, versiones preparadas ni fotos remotas al cambiar la selección.

## 3. Paridad funcional del escritorio

### Arquitectura compartida

Mantener WPF para ventanas, controles, editor, acceso a archivos y almacenamiento local. Extraer la lógica independiente de plataforma de Hoy y sus modelos a un módulo compartido consumible por Windows y web: clasificación meteorológica, validez de pronóstico, generación de propuestas y evaluación de oportunidades cromáticas. Adaptar las entradas de catálogo al dominio existente, sin llevar IndexedDB, JSInterop o componentes Blazor a WPF.

Web y escritorio usarán las mismas reglas para un mismo catálogo, fecha, ocasión y clima. Los adaptadores de ubicación, almacenamiento, navegación y presentación seguirán siendo específicos de plataforma. La extracción exige pruebas de regresión de la web; no reescribe las reglas de compatibilidad de estilos ni la rotación de alternativas.

Conservar el contrato de Cambiar: solo modifica prendas marcadas, mantiene la prenda base, las no marcadas, el abrigo vacío y Fácil/Tonal/Contraste. La interfaz de escritorio tendrá la misma capacidad y etiquetas comprensibles, adaptadas al tamaño de una ventana, no una copia píxel a píxel del móvil.

### Inicio Hoy y meteorología

- Inicio Hoy muestra fecha local, tarjeta de tiempo, hasta tres conjuntos completos disponibles y accesos a Armario, Añadir prenda, Crear outfit, Estadísticas y Preferencias.
- El usuario puede elegir una ciudad/zona manualmente o pulsar Usar mi ubicación. Consultar el servicio de ubicación de Windows solo tras esa acción y con el permiso correspondiente. Si no está disponible, se deniega o tarda demasiado, ofrecer ciudad manual sin bloquear la app.
- Reutilizar el cliente meteorológico y las reglas existentes. La consulta transmite solo la zona aproximada necesaria al proveedor público, no prendas, fotos, identificadores privados ni credenciales. No cambiar proveedor ni introducir cuentas o claves nuevas.
- Mantener coordenadas aproximadas a una décima, no un historial de movimientos. Zona y pronóstico son datos locales; no se sincronizan con el armario privado.
- Caché online reutilizable durante 30 minutos. Solo orientar conjuntos con pronóstico de la misma zona y día, ubicación confirmada y antigüedad menor de 24 horas. Mostrar Tiempo guardado cuando se usa caché; un dato de otro día, otra zona o fecha futura no se presenta como tiempo actual.
- Sin internet ni pronóstico válido, mantener catálogo y creación de conjuntos operativos y mostrar ideas Sin ajuste meteorológico. No inventar temperatura ni bloquear recomendaciones por un fallo de red.
- Cancelar consultas al cambiar zona/catálogo o cerrar la vista. Una respuesta antigua no reemplaza la zona elegida después ni datos de una identidad distinta.

Abrir una idea de Hoy conserva exactamente sus prendas y permite editarla en el flujo existente; no la guarda como outfit por abrirla. Respetar disponibilidad, ocasión, estilo, capas y compatibilidad cromática actuales. Si no hay una propuesta completa, explicar el estado vacío y ofrecer creación manual.

### Sugerencias, estadísticas y preferencias

Las sugerencias de colores que faltan reutilizan el análisis del armario: explicar con qué prendas ayudaría un color y ofrecer ver esas prendas. Son orientativas, no compras automáticas, enlaces a tiendas, cambios de stock ni garantías de que el usuario necesite comprar.

Estadísticas visuales: distribución por tipo de prenda, familia de color y marca, total de prendas y métricas de uso/coste por uso ya definidas. Excluir prendas eliminadas; la ropa en lavado sigue contando como posesión, aunque no sea candidata a ponerse hoy. Agrupar datos ausentes bajo etiquetas explícitas, no adivinar marca, precio o color. No mostrar coste por uso inventado cuando no hay precio o usos.

Preferencias de esta entrega: ocasión predeterminada, modo inicial Fácil/Tonal/Contraste y zona meteorológica. Persistencia local y posibilidad de restablecerlas; no alteran metadatos de ropa ni fuerzan combinaciones incompatibles. No se añade un perfil de gustos inferido ni un recomendador diferente. Los controles existentes de la web mantienen su comportamiento; no se promete sincronizar estas preferencias personales entre dispositivos en esta fase.

La información de prenda y las propuestas se separan en Información/Conjunto en el escritorio, con las acciones de editar foto en Información. Mantener modales dentro de la app, accesibilidad por teclado, foco al cerrar, panel lateral ajustable y controles adaptables a ventanas pequeñas y escalado de Windows.

## Verificación exigida

1. Reproducir primero los defectos de máscara y encuadre con imágenes sintéticas: prenda clara, fondo claro/gradual, impresión oscura, prenda oscura y par de zapatos. Comprobar píxeles y extensión de la prenda, no solo que exista un WebP. Si David facilita un original defectuoso, verificar también ese caso sin modificar la fuente; sin ese ejemplo, declarar la limitación de calidad real.
2. Verificar que resultados dudosos conservan la imagen completa, requieren aprobación y no se sincronizan inadvertidamente; encuadrar no elimina tela ni estampado. Cancelar, fallar o repetir Aplicar no deja media publicación ni sustituye fotos aprobadas al arrancar.
3. Selección de foto persistida al reiniciar y consistente en todas las superficies de escritorio; casos de archivo ausente, etiqueta, ruta manipulada, preferencia corrupta y fallo de guardado. Confirmar que escoger Original no crea subidas de originales.
4. Mismo catálogo/fecha/ocasión/clima produce las mismas propuestas en web y escritorio. Cubrir frío, calor, lluvia, capas opcionales, ropa en lavado, datos de estilo desconocidos, armario vacío y ausencia de un conjunto completo. Mantener tests de Cambiar y rotación.
5. Meteorología: permisos denegados/no soportados, timeout, offline, medianoche, cambio de zona, caché antigua, reloj hacia atrás, cierre de ventana y respuestas tardías. Usar adaptadores falsos y datos sintéticos para tests; no pedir ubicación real sin acción del usuario.
6. Estadísticas y preferencias: datos ausentes, prendas eliminadas/en lavado, precios nulos, cero usos, restauración de preferencias y fallo de almacenamiento. No modificar inventario por consultar estadísticas o sugerencias.
7. Build Release, suites afectadas y suite completa; smoke Windows sintético y regresiones web publicadas localmente. Capturas de ventanas pequeñas/grandes, escalado/texto grande y teclado. No afirmar pruebas de un iPhone o de servicios reales de ubicación si no se realizaron.

## Preservación y salida

Trabajar con datos sintéticos antes de probar el catálogo real. Conservar las ediciones nativas ajenas y los nueve archivos staged del trabajo anterior; no resetear, limpiar ni incluirlos incidentalmente en un commit del diseño. La candidata de Deshacer protegido mantiene sus puertas pendientes de PostgreSQL real y revisión; sus tests locales aprobados no prueban estas mejoras nuevas ni autorizan integrar aquella candidata.

No cambiar autenticación, passkeys, RLS, secretos, buckets ni esquema de Supabase por este trabajo. Guardar preferencias locales fuera del catálogo sincronizado. El diseño no autoriza instalar dependencias, sustituir la app abierta, subir ramas, fusionar ni desplegar. Actualizar la aplicación instalada y publicar la web son entregas separadas, con verificaciones y autorización explícitas.

Tras la aprobación de esta especificación, elaborar un plan por los tres bloques, con pruebas RED/GREEN y una estrategia de ejecución elegida por David. La corrección de fotos se implementará antes de integrar la pantalla Hoy. No se presentará como arreglado ningún defecto por la mera existencia de esta documentación.
