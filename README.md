<p align="center"><img src="marca/jet/final/icon-192.png" width="96" alt="Jet"></p>
<h1 align="center">Jet</h1>
<p align="center">Navegador para Windows rápido, ligero y sin anuncios.</p>

## Qué es

- **Ligero**: interfaz propia en C# sobre el motor WebView2 de Windows; nada se carga si no se usa.
- **Sin anuncios**: el motor de bloqueo de Brave (adblock-rust) con sus listas, uBlock Origin y
  EasyList, incluidos los anuncios de vídeo de YouTube.
- **Modo oscuro** para todas las webs, **modo ligero** para YouTube y Twitch.
- **Personalizable**: temas, pestañas verticales, espacios, vista dividida, paleta de comandos
  (Ctrl+K), atajos y gestos, panel lateral, extensiones de la Chrome Web Store…
- **Cómodo**: sugerencias al escribir, sesión que se recupera aunque se vaya la luz, varias ventanas,
  capturas, modo lectura, vídeo flotante, notas y sincronización con una carpeta tuya.
- **Siempre al día**: las versiones nuevas se descargan de GitHub y se instalan al cerrar (se puede apagar).
- **Privado**: Jet no recoge ningún dato tuyo. Lo que escribes en la barra no sale del equipo hasta que pulsas Intro.

> **In English:** Jet is a fast, light, ad-free web browser for Windows, built with C# on WebView2 and
> Brave's adblock engine. The interface is in Spanish. Free software under the GPL-3.0; pull requests welcome.

## Compilar

Requisitos: Windows 10/11, [.NET 10 SDK](https://dotnet.microsoft.com/), [Rust](https://rustup.rs/)
y [Node.js](https://nodejs.org/) (solo para generar los filtros).

```powershell
# 1. Motor del bloqueador (Rust)
cargo build --release --manifest-path native/adblock-ffi/Cargo.toml
New-Item -ItemType Directory -Force native/bin | Out-Null
Copy-Item native/adblock-ffi/target/release/pluma_adblock.dll native/bin/

# 2. Navegador
dotnet publish src/Pluma -c Release -o dist

# 3. (Opcional) Filtros incluidos en la compilación; sin ellos se descargan en el primer arranque
./tools/build-filters.ps1 -Out dist
```

Ejecuta `dist/Jet.exe`. Para probar sin tocar tu perfil normal: `$env:PLUMA_HOME="C:\ruta\perfil-de-pruebas"`.

## Estructura

| Carpeta | Contenido |
|---|---|
| `src/Pluma` | El navegador (C# / WinForms). «Pluma» es el nombre interno heredado. |
| `src/Pluma/Assets` | Páginas internas (ajustes, bienvenida, historial…) y scripts de página. |
| `native/adblock-ffi` | Puente en Rust con adblock-rust. |
| `tools` | Herramientas de compilación de filtros. |
| `marca/jet/final` | Logo, iconos y guía de marca. |

## Contribuir

Los pull requests son bienvenidos: lee [CONTRIBUTING.md](CONTRIBUTING.md).

## Licencia

Copyright © 2026 CrushedDEV y quienes contribuyen a Jet.

Jet es software libre: puedes redistribuirlo y modificarlo según los términos de la
[Licencia Pública General de GNU, versión 3](LICENSE). Si distribuyes una versión modificada, tienes
que publicar también su código con esta misma licencia. Se ofrece **sin ninguna garantía**.
Los componentes de terceros conservan sus licencias: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
