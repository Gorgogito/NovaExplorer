<p align="center"><img src="assets/NovaExplorer-512.png" width="140" alt="NovaExplorer"></p>

# NovaExplorer

[![CI](https://github.com/Gorgogito/NovaExplorer/actions/workflows/ci.yml/badge.svg)](https://github.com/Gorgogito/NovaExplorer/actions/workflows/ci.yml)

Navegador personal para **Windows** (C# .NET 10 + WPF + WebView2) con un **bloqueador de anuncios y rastreadores integrado**. Está pensado para ser ligero y no tener costes: la IA corre en local y la sincronización usa una carpeta que ya tengas, sin servidores de pago.

## Qué incluye

- **Bloqueador** (la prioridad del proyecto): el motor de Brave ([adblock-rust](https://github.com/brave/adblock-rust)) envuelto en una DLL de Rust, con las listas EasyList, EasyPrivacy, uBlock filters (+ Badware, Privacidad, Unbreak, Quick fixes, Avisos de cookies) y Peter Lowe. Filtros de red y cosméticos, **32 scriptlets propios** compatibles con los de uBlock Origin (anuncios de YouTube incluidos), mejora automática a HTTPS, limpieza de parámetros de rastreo y lista de sitios permitidos. También protege las apps de la barra lateral.
- **Bloqueador a tu medida** (menú del escudo): oculta cualquier elemento de una página con un clic, mira qué se ha bloqueado y permite un dominio solo en ese sitio, elige las listas y escribe tus propias reglas.
- **Marcadores con carpetas** (clic derecho en la estrella para editar) e importación desde Chrome, Edge, Brave, Vivaldi, Opera o un archivo HTML.
- **Tus datos**: borra historial, caché y cookies del periodo que elijas (Ctrl+Mayús+Supr) y, si quieres, haz que el historial caduque solo (Ajustes).
- **Barra de direcciones** con sugerencias de pestañas abiertas, marcadores e historial (sin enviar lo que escribes), y buscador a elegir en Ajustes.
- **Pestañas:** se arrastran para reordenarlas, agruparlas o moverlas de espacio; espacios de trabajo (con el icono y el color que elijas), grupos de pestañas, pestañas fijadas, restauración de sesión, búsqueda de pestañas, suspensión y descarte automático de pestañas inactivas, ventana privada, atajos configurables y color de acento.
- **Barra lateral:** apps web (WhatsApp, Telegram, Spotify… o las que añadas) con perfil aislado, y **Aria**, un asistente de IA que resume, explica y traduce páginas. Funciona con [Ollama](https://ollama.com) en local (nada sale del equipo) o, opcionalmente, con un proveedor gratuito en la nube (Groq, OpenRouter, Gemini).
- **Sincronización sin servidor:** marcadores, accesos rápidos, apps laterales, sitios permitidos y ajustes entre tus PC mediante una carpeta compartida (OneDrive, Dropbox, Syncthing…), cifrada con AES-256-GCM. **Flow**: envía una pestaña a tus otros dispositivos.

## Requisitos

| Para | Necesitas |
|---|---|
| Usar el instalador | Windows 10/11 de 64 bits con el [runtime de WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) (ya viene con Windows 11) |
| Compilar | [.NET SDK 10](https://dotnet.microsoft.com/download), [Rust](https://rustup.rs) (`cargo`) con el destino MSVC |
| Pruebas de scriptlets | [Node.js](https://nodejs.org) 20 o superior (se ejecutan desde `dotnet test`) |
| Generar el instalador | [Inno Setup 6](https://jrsoftware.org/isdl.php) |
| Aria local (opcional) | [Ollama](https://ollama.com) y un modelo, p. ej. `ollama pull qwen2.5:3b` |

## Compilar

### 1. La DLL de Rust (`nova_adblock.dll`)

```powershell
cd native\nova-adblock
cargo build --release          # genera target\release\nova_adblock.dll
cargo test --release           # 4 pruebas
```

No hace falta hacerlo a mano: `NovaExplorer.Core.csproj` ejecuta `cargo build --release` antes de cada compilación y copia la DLL junto a los ejecutables. Si falta `cargo`, la compilación de .NET falla.

### 2. La aplicación

```powershell
dotnet build                   # toda la solución (Debug)
dotnet run --project src\NovaExplorer.App
dotnet test                    # 197 pruebas de .NET + 66 de scriptlets en Node
```

La primera vez, la app descarga las listas del bloqueador (unos segundos); después las actualiza sola cada día.

### 3. Instalador

```powershell
powershell -File tools\build-installer.ps1
```

El script compila la DLL, publica la app **autocontenida** (x64, no requiere instalar .NET) y genera `installer\Output\NovaExplorer-Setup-<versión>.exe` (≈45 MB). La versión sale de `NovaExplorer.App.csproj`.

El instalador es **por usuario**: no pide administrador y se instala en `%LOCALAPPDATA%\Programs\NovaExplorer`. Instalación silenciosa: `NovaExplorer-Setup-1.0.0.exe /VERYSILENT /CURRENTUSER`. Al desinstalar **no** se borran tus datos.

### Navegador predeterminado

El instalador registra NovaExplorer como navegador. Para elegirlo: Configuración de Windows > Aplicaciones > Aplicaciones predeterminadas > NovaExplorer > **Establecer como predeterminado** (Windows exige que lo haga el usuario). Los enlaces de otros programas se abren como pestaña en la ventana ya abierta.

### Icono

El icono lo dibuja `tools\icon` como vector, en cada tamaño (16–256 px), a partir del diseño de `icono.png` pero en rojo y naranja para que se distinga con el tema oscuro. Para regenerar `assets\NovaExplorer.ico` y `assets\NovaExplorer-512.png`: `dotnet run --project tools\icon -- assets`.

## Datos del usuario

Todo queda en `%LOCALAPPDATA%\NovaExplorer`: la base `nova.db` (marcadores, historial, ajustes), `adblock\` (listas y motor serializado) y los perfiles de WebView2. Los errores se anotan en `logs\errores.log` (sin direcciones web; menú ⋯ → «Abrir registro de errores»). Para empezar de cero, cierra la app y borra esa carpeta.

## Estructura

```
src/NovaExplorer.Core/   Lógica sin interfaz: bloqueador, scriptlets (JS embebido), datos, Aria, sincronización, Flow
src/NovaExplorer.App/    Aplicación WPF + WebView2
native/nova-adblock/     DLL de Rust sobre adblock-rust
tests/                   Pruebas de .NET y de comportamiento de scriptlets (Node)
tools/                   Generador del icono y script del instalador
installer/               Script de Inno Setup
docs/PLAN.md            Plan, decisiones, estado de cada fase y medidas de rendimiento
```

## Limitaciones conocidas

- Solo Windows (WebView2).
- Faltan algunos scriptlets de uBlock Origin (`json-edit*`, `xml-prune`, `m3u-prune`…); el bloqueo de anuncios de YouTube se verificó con dos vídeos y puede requerir ajustes si YouTube cambia.
- Los navegadores basados en WebView2 consumen más memoria base que uno nativo (≈500 MB con una pestaña vacía); las pestañas inactivas se descartan para compensarlo.
- Los scriptlets y la IA en la nube no se han probado contra todos los sitios y proveedores. Detalles y medidas en [docs/PLAN.md](docs/PLAN.md).

## Temas y emojis

- **Temas:** menú ⋯ → «Temas y fondos…». 12 temas, modo automático (sigue a Windows), color de acento e imagen de fondo para la nueva pestaña.
- **Iconos de workspace:** glifos, 96 emojis o cualquier emoji que escribas; en color, estilo Windows o Google (Noto).
- La fuente *Noto Color Emoji* (Google, licencia SIL OFL 1.1, ver `src/NovaExplorer.App/fonts/OFL-NotoColorEmoji.txt`) se distribuye con la aplicación.
