# NovaExplorer – Plan técnico

Navegador personal para Windows. Prioridades: rendimiento, bajo consumo y bloqueo de anuncios de primer nivel.

## Stack

| Capa | Tecnología | Motivo |
|---|---|---|
| UI / shell | C# .NET 10 + WPF (migrable a WinUI 3) | Nativo, arranque rápido, poca RAM |
| Motor web | WebView2 (Chromium del sistema, ya instalado) | No se empaqueta Chromium: ahorra ~200 MB y RAM |
| Bloqueador | Rust: `adblock` (motor de Brave) como DLL nativa vía P/Invoke | Mejor motor open source de filtrado en red + cosméticos |
| Datos locales | SQLite | Marcadores, historial, workspaces, ajustes |
| IA (Aria) | Ollama local (modelos gratuitos) | Resumen, chat y traducción sin costo ni envío de datos |
| Sync / Flow | Carpeta compartida (OneDrive, Dropbox, Syncthing…), cifrado AES-256-GCM | Sin servidor ni coste |

## Estructura

```
src/NovaExplorer.App    WPF: ventana, pestañas, sidebar, temas
src/NovaExplorer.Core   Modelos y servicios (Tabs, Workspaces, Storage, AdBlock, Settings)
native/nova-adblock     DLL Rust (cdylib) con el motor de bloqueo
docs/                   Documentación
```

## Bloqueador (prioridad máxima)

Referencia: Brave (adblock-rust nativo) y uBlock Origin son los mejores. Un navegador basado en WebView2 no
puede cargar uBO completo (Manifest V2), por lo que se implementa el motor propio:

1. **Red:** `CoreWebView2.WebResourceRequested` -> consulta a la DLL Rust (URL, tipo, origen) -> bloquear o permitir.
2. **Cosmético:** reglas `##selector` inyectadas con `AddScriptToExecuteOnDocumentCreated` / CSS por dominio.
3. **Scriptlets:** (`+js(...)`) de uBO para anuncios de YouTube y anti-adblock.
4. **Listas:** EasyList, EasyPrivacy, uBO filters, uBO Annoyances, AdGuard Base, Peter Lowe. Actualización diaria.
5. **Extras:** eliminar parámetros de rastreo en URLs, bloqueo de CNAME-cloaking (con DoH), HTTPS upgrade, panel con contador por sitio y lista blanca.

Limitación conocida: `WebResourceRequested` no ve todas las peticiones de workers/iframes en algunos casos; se mitiga con el filtrado cosmético y scriptlets.

### Estado de la Fase 2 (implementada)

- **Red:** `WebResourceRequested` -> `nova_engine_check`. Los documentos principales nunca se bloquean; las redirecciones `$redirect` se sirven como respuesta. ~10 µs por petición.
- **Cosméticos:** script estático registrado una vez por pestaña + objeto puente síncrono `chrome.webview.hostObjects.sync.nova`.
  Registrar un script por navegación **no funciona**: WebView2 lo aplica a la navegación siguiente (se comprobó con un servidor lento).
- **Genéricos:** el script envía clases/ids al host (mensaje con token de sesión) y recibe los selectores a ocultar.
- **Scriptlets:** biblioteca propia de 32 scriptlets compatibles con los de uBlock Origin (`src/NovaExplorer.Core/AdBlock/Scriptlets/*.js`, embebidos; la primera línea declara los alias y `_common.js` aporta las ayudas compartidas).
  uBlock Origin ya no publica sus scriptlets en un formato que `adblock-rust` ensamble, así que se reimplementan. Cubren `set`, `trusted-set`, `aopr`, `aopw`, `acs`, `aost`, `json-prune` (+ `-fetch-response`, `-xhr-response`),
  `trusted-replace-xhr-response`, `trusted-rpfr`, `no-fetch-if`, `no-xhr-if`, `nowoif`, `nostif`, `nosiif`, `aeld`, `rmnt`, `rpnt`, `nano-stb`, `nano-sib`, `noeval(-if)`, `ra`, `rc`, cookies, `localStorage`, `trusted-click-element`, `href-sanitizer`, `nowebrtc`.
  **No implementados:** `json-edit*`/`trusted-json-edit*` (JSONPath), `trusted-edit-inbound-object`, `trusted-replace-argument`, `trusted-prevent-dom-bypass`, `xml-prune`, `m3u-prune`, `spoof-css`, `prevent-*`; el borrado de entradas de anuncio en Shorts (`entries.[-]…isAd`) se limita a borrar la propiedad.
  - **Argumentos:** el motor los entrega sin las comillas externas y con `"` y `\` escapados para cadenas con comillas dobles, por eso las plantillas usan `"{{n}}"`. Solo sustituye la PRIMERA aparición de cada `{{n}}`.
  - **Cuándo se ejecutan:** `ExecuteScriptAsync` llegaba tarde en páginas grandes (YouTube trae `ytInitialPlayerResponse` en un script inline muy temprano). Ahora, al pedirse el documento principal, `WebResourceRequested` retiene la petición (deferral) y registra con DevTools (`Page.addScriptToEvaluateOnNewDocument`) el script del host; así corre antes que cualquier script de la página, sin depender de la CSP. El script solo actúa en el marco superior y en ese host, y se retira si el sitio está permitido o el bloqueador apagado. `ExecuteScriptAsync` queda como respaldo si el registro falla.
  - **Raíces compartidas:** varios `set` sobre la misma raíz (`ytInitialPlayerResponse.*`) se encadenan; antes la última regla sobrescribía a las demás (fallo corregido).
  - **Pruebas:** `tests/scriptlets/run.mjs` (Node, 66 casos, contexto vm con fetch/XHR/temporizadores simulados) se ejecuta desde `dotnet test`.
- **Bloqueador en la barra lateral:** cada app web usa el mismo motor (red, cosméticos, scriptlets, limpieza de URL). Clic derecho en el icono: «Bloquear anuncios y rastreadores en esta app» (usa la lista de sitios permitidos) y contador en el tooltip.
- **Listas:** EasyList, EasyPrivacy, uBlock (filters, badware, privacy, unbreak, quick-fixes, cookies) y Peter Lowe. Descarga con ETag,
  actualización cada 24 h, caché binaria del motor (arranque ~90 ms). Filtros propios en `%LOCALAPPDATA%\NovaExplorer\adblock\custom.txt`.
- **Extras:** lista de sitios permitidos (por dominio), limpieza de parámetros de rastreo, mejora a HTTPS con retroceso, panel del escudo.
- **Diagnóstico:** `NOVA_DIAG=<archivo>` activa un registro de eventos del bloqueador.
- **Línea de comandos:** `NovaExplorer.exe <url o búsqueda>`.

### Estado de la Fase 3 (implementada)

- **Workspaces:** barra lateral izquierda; cada workspace tiene sus pestañas (Ctrl+Mayús+↑/↓ para cambiar). Se pueden crear, renombrar, eliminar (sus pestañas pasan a otro) y mover pestañas entre ellos. Se persisten en SQLite (`workspaces`).
- **Grupos de pestañas ("islas"):** etiqueta de color con nombre y contador junto a las pestañas, subrayado de color en cada pestaña del grupo, plegar/desplegar, renombrar, cambiar color, desagrupar, cerrar grupo. Los grupos vacíos se eliminan solos. Limitación: las etiquetas van agrupadas a la izquierda de la barra, no intercaladas con sus pestañas.
- **Pestañas fijadas** (solo icono, siempre al inicio) y menú contextual de pestaña (duplicar, cerrar las demás…).
- **Sesión:** las pestañas, grupos y workspace activo se guardan (con retardo de 3 s) y se restauran al abrir. Al restaurar solo la pestaña activa crea un WebView2; el resto se crea al seleccionarla (arranque rápido y poca RAM). Solo la primera ventana normal guarda la sesión; las privadas nunca.
- **Búsqueda de pestañas** (Ctrl+Espacio): todas las pestañas de todos los workspaces; título pesa más que URL; cambia de workspace al elegir.
- **Ahorro de recursos:** pestañas inactivas 5 min → `TrySuspendAsync`; 30 min → se descarta el WebView2 (se recrea al seleccionarla). Con batería (`SystemParameters.PowerLineStatus`) los plazos bajan a 1 y 15 min. No se tocan las pestañas que reproducen audio. Ajuste en el menú. El "ahorro de datos" de Opera (proxy de compresión) no se implementa.
- **Barra lateral con apps web** (WhatsApp, Telegram, Spotify + páginas añadidas por el usuario): un WebView2 por app en un perfil aislado (`WebView2-sidebar`), creado al abrirla por primera vez. Pasan por el mismo bloqueador que las pestañas.
- **Atajos configurables** (menú → Atajos de teclado…): 19 acciones, avisa de conflictos, se guardan en JSON en ajustes. Los atajos dentro de la página llegan por JS; `IsShortcut` (objeto puente) decide en el host si la combinación está ligada, con copia de respaldo para iframes.
- **Tema:** color de acento a elegir (8 colores) además del oscuro/claro.
- **Pruebas:** `NOVA_NOSESSION=1` desactiva la sesión; en Debug, `NOVA_TEST_CMDS=<archivo>` permite dar órdenes a la app sin teclado simulado (`MainWindow.Debug.cs`); `NOVA_SUSPEND_SECS` / `NOVA_DISCARD_SECS` acortan los plazos.

### Estado de Aria (Fase 4, parte 1: implementada)

- **Local y sin costo:** habla con Ollama (`http://localhost:11434`, configurable en ajustes `ollama_url`). Sin claves ni cuentas; el texto de la página no sale del equipo.
- **Panel lateral nativo** (WPF, sin WebView2 extra) con botón propio en la barra lateral: chat con streaming, Resumir página, Explicar selección, Traducir selección (5 idiomas), «Usar la página como contexto», Detener y Limpiar.
- **Modelo:** selector con los modelos instalados (excluye embeddings); por defecto `qwen2.5:3b` (cabe en 4 GB de VRAM). Contexto limitado a 4096 y `keep_alive` de 2 min para liberar memoria rápido.
- **Páginas largas:** se limpian y se parten en trozos de 6000 caracteres; resumen por partes y luego resumen de resúmenes (tope de 36 000 caracteres).
- **Si Ollama no está activo:** el panel lo indica y ofrece «Iniciar Ollama» (`ollama serve`).
- Pendiente: proveedor gratuito opcional en la nube (API compatible con OpenAI, con clave del usuario), Aria en ventanas privadas, sync/Flow.

## Fases

**Fase 1 – Base (MVP)**
- Ventana con pestañas verticales/horizontales, barra de direcciones, buscador, atrás/adelante/recargar
- Marcadores, historial, descargas, modo privado, atajos de teclado
- Speed Dial, tema claro/oscuro

**Fase 2 – Bloqueador**
- DLL Rust + P/Invoke, listas, filtrado de red y cosmético, panel de estadísticas

**Fase 3 – Organización**
- Workspaces, Tab Groups / Islands, búsqueda de pestañas (Ctrl+Space)
- Suspensión de pestañas inactivas (modo ahorro de RAM/batería), ahorro de datos
- Sidebar con apps web (WhatsApp, Telegram, Spotify) en WebViews aisladas con perfil propio
- Temas y atajos personalizables

**Fase 4 – IA y sincronización**
- Aria: panel lateral con resumen de página, preguntas sobre el contenido, traducción
- Cuentas, sync de marcadores/historial/pestañas (E2E) y Flow (enviar notas/archivos a otro dispositivo)

## Riesgos

- Un WebView2 por pestaña consume RAM: mitigar con suspensión (`TrySuspendAsync`) y descarte de pestañas.
- Sin extensiones MV2; WebView2 admite extensiones MV3 de forma parcial.
- Flow y sync necesitan un segundo dispositivo/cliente: sin móvil, solo aplican entre PCs.

## Estado de la sincronización (carpeta compartida cifrada)

- **Sin servidor ni coste:** el usuario elige una carpeta que ya sincronice su nube (OneDrive, Dropbox, Syncthing…). Menú ⋯ → «Sincronización…».
- **Qué se sincroniza:** marcadores, accesos rápidos, apps de la barra lateral, sitios permitidos del bloqueador y ajustes (tema, buscador, HTTPS, rastreo, ahorro de recursos, acento, modelo de Aria, atajos). **No** historial, pestañas abiertas, cookies ni la URL de Ollama (es de cada equipo).
- **Cifrado:** PBKDF2-SHA256 (300 000 iteraciones, sal propia por archivo) + AES-256-GCM (detecta contraseña errónea y manipulación). La contraseña se guarda con DPAPI (solo ese usuario de Windows).
- **Diseño:** cada dispositivo escribe solo su archivo `nova-<id>.nsync` y lee los demás; nunca hay dos escritores sobre el mismo archivo (evita copias en conflicto de la nube). Cada elemento lleva la marca de su último cambio, también los borrados, y gana el más reciente (ver «Fiabilidad 1.2.6»). El archivo solo se reescribe si cambió.
- **Cuándo:** 15 s tras abrir, cada 10 min y al cerrar (la ventana principal). Con la contraseña errónea se avisa y no se toca nada local.
- **Código:** `Core/Services/SyncCrypto.cs`, `SyncService.cs`; `App/SyncManager.cs`, `Dialogs.Sync`. Pruebas: `SyncTests.cs`.
- **Límites:** una contraseña mal escrita en el primer dispositivo no se detecta hasta que otro la contradiga; no se sincronizan pestañas ni historial; no probado con una nube real (solo carpetas locales).

## Estado de Flow y de la IA en la nube

- **Flow (enviar pestaña):** clic derecho en una pestaña → «Enviar a mis otros dispositivos»; ⋯ → «Recibidos de otros dispositivos (n)» abre la pestaña y la marca como vista (o «Descartar todos»). Usa la carpeta y contraseña de la sincronización; cada equipo escribe solo su `flow-<id>.nflow` cifrado (50 envíos máx., 14 días). Solo http/https. Llega en la siguiente sincronización (hasta 10 min). Código: `Core/Services/FlowService.cs`, `App/SyncManager.cs`.
- **IA en la nube (opcional):** en Aria, ⚙ → «Proveedor gratuito en la nube». Cliente `OpenAiCompatClient` (SSE, API compatible con OpenAI) con ajustes para Groq, OpenRouter (solo modelos `:free`) y Gemini, o dirección propia. Exige https, clave y casilla de consentimiento (el texto SALE del equipo). La clave va cifrada con DPAPI y no se sincroniza. Por defecto sigue siendo Ollama local. Con la nube se trocea con 24 000 caracteres por parte (tope 120 000).
- **Límites:** los modelos y cupos gratuitos de cada proveedor los define el proveedor y cambian; no se probó contra ninguno real (no hay clave); Flow y la IA en la nube se probaron con pruebas automáticas (14 nuevas) y el diálogo en la app, no el flujo completo con dos instancias.

## Rendimiento (medido el 2026-12-08)

Condiciones: compilación **Debug**, un solo equipo (Windows 11, 4 GB de VRAM), una ejecución por medida, páginas reales (Wikipedia, GitHub, Reddit, Hacker News, BBC, Stack Overflow, The Verge, NYT, MDN, CNN). Sin comparar con otros navegadores: sirven como referencia propia, no como veredicto.

| Situación | Procesos | Memoria (working set) | Privada |
|---|---|---|---|
| Arranque, una pestaña nueva | 7 | 510 MB | 312 MB |
| 3 pestañas cargadas | 11 | 1234 MB | 916 MB |
| 10 pestañas cargadas (sin suspender) | 23 | 2053 MB | 1558 MB |
| …tras suspenderlas (5 min por defecto) | 24 | 1334 MB | 1611 MB |
| 10 pestañas con descarte (30 min por defecto; en la prueba 8 s) | 11 | ≈1160 MB | ≈750 MB |

- **Suspender recorta el working set (−35 %) pero no libera memoria privada; lo que de verdad libera es descartar** (con 10 pestañas, −45 % de working set y −52 % de privada). Para la RAM importa más el descarte que la suspensión.
- **Línea base alta:** ≈510 MB con una pestaña vacía (WebView2 aporta navegador, GPU, red y utilidades); no hay margen propio que recortar ahí.
- **Arranque:** ventana visible en ≈0,9 s (Debug). El motor del bloqueador se construye desde cero en ≈0,3 s con listas de 6 MB (normalmente se carga ya serializado).
- **Coste del bloqueador:** comprobar una petición de red ≈6 µs; consulta cosmética de una página 6–650 µs; el script de YouTube pesa 112 KB y se ejecuta en ≈0,3 ms (contexto simulado en Node); el registro por DevTools tarda 1–10 ms.

### Fallos encontrados y corregidos durante la medición
- WebView2 **no emite `WebResourceRequested` para el documento de YouTube** (probablemente lo sirve un service worker), así que el registro por DevTools basado en esa petición no se ejecutaba y solo actuaba el respaldo (`ExecuteScriptAsync`, tardío). Ahora el registro se lanza desde `NavigationStarting` (también en redirecciones), que sí se emite siempre. Verificado: YouTube registra los 115 KB en 7–10 ms y se ve sin anuncios.
- **Carrera de arranque:** si se navegaba antes de que el motor estuviera listo (p. ej. al restaurar la sesión), la página se abría **sin ninguna protección**. Ahora esa navegación se pospone (hasta 5 s) hasta que el motor esté construido.

## Iconos de workspace (2026-12-08)

- Al crear o editar un workspace (botón «+» del carril o clic derecho → «Editar nombre, icono y color…») se elige **nombre, icono y color** en un mismo diálogo (`Dialogs.WorkspaceEditor`). 32 glifos de Segoe Fluent Icons (toman el color elegido) y 24 emojis (Windows los dibuja en monocromo en WPF).
- Se guarda en las columnas `glyph` y `color` ya existentes (sin migración). `WorkspaceService.UpdateWorkspace` valida que no haya valores vacíos. La fuente se elige según el carácter (zona privada Unicode → Fluent; resto → Segoe UI Emoji).
- Los workspaces **no** se sincronizan entre dispositivos (decisión previa, no cambia).
- Nueva variable de entorno `NOVA_DATA_DIR` (`AppPaths.DataDir`): redirige base de datos, listas del bloqueador y perfiles de WebView2. Sirve para probar sin tocar los datos reales y para un uso portátil.

## Emojis de color, emoji libre y temas (2026-12-08)

- **Emoji libre:** el editor de workspace tiene un cuadro donde se escribe o pega cualquier emoji (se toma el primer carácter visible; Win + . abre el panel de Windows). Hay 96 emojis en la lista.
- **Emojis de color:** WPF solo dibuja emojis monocromos, así que `EmojiRenderer` los pinta con un WebView2 temporal (lienzo con `fillText`, que sí soporta fuentes de color) y guarda un PNG de 64 px por emoji en `emoji-cache\`. El WebView2 se libera tras cada tanda (cero procesos extra en reposo; con la caché llena no se crea nunca). Dos estilos: **Windows** (Segoe UI Emoji) y **Google** (Noto Color Emoji, OFL, incluida en `fonts\`, 25 MB). Ajuste `emoji_style`, sincronizado.
- **El estilo de WhatsApp (Apple) no se puede incluir:** es propietario. Noto es lo más parecido libre (WhatsApp en Android usa Noto o el propio de WhatsApp según versión).
- **Temas (como Opera):** `ThemeManager.All` define 12 temas (7 oscuros, 5 claros) más «Automático» (sigue a Windows en vivo). Cada uno trae sus colores de interfaz, color de acento y fondo de la nueva pestaña (degradado). Diálogo «Temas y fondos…»: tarjetas con vista previa, color de acento que sustituye al del tema e **imagen de fondo propia** (se reduce a JPEG ≤ 1,4 MB y se incrusta en la página; las tarjetas pasan a ser translúcidas). La barra de título de Windows también toma el tema (DWM). Ajustes `theme_id` (sincronizado), `accent` y `wallpaper` (local).
- Al cambiar de tema se rehacen el carril, las apps laterales y la nueva pestaña (tomaban los colores al construirse).

## Correcciones: Outlook e iconos de sitio (2026-12-10)

- **Outlook «Something went wrong» (`a[e] is not a function`):** la regla `outlook.live.com##+js(set, Object.prototype.showNativeAdFormat, 0)` creaba con nuestro `set-constant` una propiedad **enumerable** en `Object.prototype`, que aparecía en todos los `for..in` de la página. Ahora las propiedades nuevas en un prototipo no son enumerables (`enumFor` en `_common.js`); con prueba de regresión.
- **Iconos en pestañas:** nunca salían porque `BitmapImage.Freeze()` falla con el flujo de WebView2; se copia a memoria antes. `FaviconStore` guarda un PNG por host (accesos directos y pestañas restauradas); para accesos directos no visitados pide `/favicon.ico` al propio sitio. Sin icono se muestra un globo.

## Ventanas emergentes conectadas (2026-12-10)

- Antes, `window.open` y `target=_blank` se convertían en una pestaña suelta: la página recibía `null`, no había `window.opener` ni `postMessage`, y fallaban inicios de sesión y pagos. Ahora la pestaña nueva se entrega al motor (`NewWindowRequested` con *deferral* y `NewWindow`), con el mismo entorno y perfil que quien la abre.
- `window.close()`: el control WebView2 de WPF **cerraba el navegador entero**; se retira su manejador interno por reflexión (`WebViewClose`, revisar al actualizar el paquete WebView2) y solo se cierra la pestaña, volviendo a la que la abrió.
- Mientras haya conexión viva (`window.opener`), ni la emergente ni su abridora se suspenden o descartan. En las emergentes con tamaño propio no se reescribe la dirección (limpieza de rastreo / HTTPS).
- Apps laterales: las emergentes con tamaño propio quedan conectadas en el perfil de la app; los enlaces se abren como pestaña normal.

## Fiabilidad 1.2.6 (2026-12-29)

- **Sincronización:** la mezcla de tres vías usaba una sola base para todos los equipos; en la segunda sincronización, el archivo antiguo de un equipo apagado parecía un cambio nuevo y deshacía borrados y ajustes. Ahora `SyncState.Stamps` guarda por clave el momento del último cambio (una marca sin valor es un borrado) y gana el más reciente, sin depender del orden. Un equipo nuevo toma los ajustes compartidos y conserva sus propios elementos. Los archivos ≤ 1.2.5 se leen, pero los cambios de un equipo sin actualizar (salvo altas) no se propagan hasta que se actualice. Las marcas de borrado no caducan.
- **Atajos y sitios permitidos recibidos** se aplican sin reiniciar.
- **Direcciones sin esquema:** IP, `localhost`, `*.local`, `*.lan` e `*.internal` se abren por `http`.
- **Mensajes de la página:** se ignoran pulsaciones simuladas (`isTrusted`); `postMessage` se copia antes de los scripts de la página y el token ya no viaja en los mensajes que ella puede escuchar.
- **Historial:** solo páginas cargadas con éxito.
- **Pantalla completa:** `MainWindow.FullScreen.cs` (`ContainsFullScreenElementChanged`). No cubre las apps de la barra lateral.
- **Caídas:** `MainWindow.Recovery.cs` (`ProcessFailed`): aviso con «Recargar» en la pestaña actual; las demás se recargan al seleccionarlas. Una página bloqueada (`RenderProcessUnresponsive`) solo se registra.
- **Registro de errores:** `Core/Services/ErrorLog.cs`, siempre activo, 1 MB + anterior, sin direcciones web. Recoge también las excepciones no controladas.
- **Pruebas en la app real (Debug):** `NOVA_TEST_CMDS` admite además `cdp <método> <json>`, `go` y `reload`.

## Uso diario 1.3.0 (2026-12-29)

- **CI:** `.github/workflows/ci.yml` compila y prueba en cada push a `main` y en cada pull request, desde un clon limpio.
- **Sugerencias** (`SuggestionService`, `MainWindow.Suggest.cs`): pestañas, marcadores e historial; todas las palabras deben aparecer y pesan el comienzo del sitio, la frecuencia y lo reciente. La primera fila es lo escrito, así que Intro hace lo mismo que antes. No se consulta a ningún buscador.
- **Arrastrar pestañas** (`TabDrop`, `MainWindow.DragTabs.cs`): en la barra, a una etiqueta de grupo o a un workspace. Entre dos pestañas de un grupo entra en él; lejos del suyo, sale. Las fijadas no se mezclan con las demás. No se puede arrastrar entre ventanas.
- **Ajustes** (`SettingsWindow.cs`, menú ⋯): buscador (seis o uno propio con `%s`), bloqueador, rendimiento y accesos a los demás diálogos.
- **Ventana:** recuerda tamaño, posición y maximizado (`WindowPlacement`; ajuste local `window`). Si el monitor ya no está, se coloca en uno visible.
- **Pruebas en la app real (Debug):** órdenes nuevas `suggest`, `accept`, `drop`, `settings`, `size`, `exit` y `png`.

## Bloqueador a medida 1.4.0 (2026-12-29)

- **Listas** (`AdBlockService.ApplyAsync`, `FiltersWindow.cs`): se activan y desactivan; el ajuste `adblock_lists` guarda solo lo que difiere del catálogo. Tres opcionales nuevas, apagadas: AdGuard español/portugués, AdGuard redes sociales y uBlock otras molestias. Ni las listas elegidas ni `custom.txt` se sincronizan.
- **Reglas propias** (`CustomRules`): la interfaz crea `sitio##selector` y `@@||dominio^$domain=sitio`; «Quitar mis reglas de este sitio» las deshace. Una excepción no vence a una regla `$important`.
- **Selector de elementos** (`ElementPicker.cs`): corre en un mundo aislado creado por DevTools (`Page.createIsolatedWorld`), así que la página no puede alterarlo, y devuelve el resultado sin usar mensajes. Evita clases e ids con aspecto aleatorio; sin nombre reconocible, la regla lleva la ruta completa desde `body`. No entra en iframes (oculta el marco entero) ni en Shadow DOM.
- **Registro de lo bloqueado** (`BlockedLog`, `BlockedWindow`): por dominio y tipo, en memoria, máximo 300 entradas; se vacía al navegar. No indica la regla: el motor se construye sin guardar su texto (`FilterSet::new(false)`) para ahorrar memoria.
- **Pruebas en la app real (Debug):** órdenes nuevas `pick`, `allow`, `unrule` y `filters`.

## Marcadores y datos 1.4.0 (2026-12-29)

- **Esquema con versión** (`NovaDatabase.Migrations`, `PRAGMA user_version`): antes de migrar se guarda `nova.db.v0.bak`, sin el historial (si no, seguiría ahí después de borrarlo). Las migraciones publicadas no se modifican; se añaden otras.
- **Carpetas** (`BookmarkService`): la carpeta es una ruta en el propio marcador («Trabajo/Proyectos»); existe mientras tenga marcadores. Se sincroniza en la sección aparte `folders`, que un equipo con la 1.3 o anterior ignora sin borrarla.
- **Importación** (`BookmarkImporter`): archivos `Bookmarks` de Chromium y HTML «Netscape». No pisa los que ya existen y omite lo que no es http(s). Firefox: exportar a HTML.
- **Borrar datos** (`ClearDataWindow`): por periodo. El historial se borra con `secure_delete`. No afecta a las apps de la barra lateral, que tienen su propio perfil. No disponible en ventanas privadas.
- **Caducidad del historial** (`history_days`): se aplica al arrancar; por defecto se conserva siempre.
- **Pruebas en la app real (Debug):** órdenes nuevas `library` y `clear`.
