# Componentes de terceros

Jet se publica con la licencia [GPL-3.0](LICENSE). Estos componentes son de otros autores y cada uno
conserva la suya, compatible con ella. Jet no incluye en este repositorio los filtros de anuncios ya compilados; se descargan y se
generan al compilar (`tools/build-filters.ps1`) o en el primer arranque.

| Componente | Uso en Jet | Licencia |
|---|---|---|
| [Microsoft Edge WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) (SDK NuGet `Microsoft.Web.WebView2`) | Motor web | BSD de 3 cláusulas (Microsoft). El motor en sí es un componente de Windows y no se distribuye con Jet |
| [adblock-rust](https://github.com/brave/adblock-rust) (crate `adblock`) | Motor del bloqueador (`native/adblock-ffi`) | MPL-2.0 |
| `serde`, `serde_json` | `native/adblock-ffi` | MIT / Apache-2.0 |
| [Mozilla Readability](https://github.com/mozilla/readability) | Modo lectura (`src/Pluma/Assets/lector/Readability.js`) | Apache-2.0 (ver `LICENSE-Readability.md`) |
| [Inter](https://rsms.me/inter/) | Letras «et» del logotipo, contorneadas | SIL Open Font License 1.1 (`marca/jet/final/Inter-OFL.txt`) |
| [acorn](https://github.com/acornjs/acorn) | Solo al compilar (`tools/build-resources.mjs`) | MIT |

## Listas de filtros y recursos (se descargan; no están en el repositorio)

| Origen | Licencia |
|---|---|
| [uBlock Origin — uAssets](https://github.com/uBlockOrigin/uAssets) (filtros) | GPL-3.0 |
| [uBlock Origin](https://github.com/gorhill/uBlock) (scriptlets y redirecciones, `recursos-ubo.json`) | GPL-3.0 |
| [EasyList / EasyPrivacy / EasyList Spanish](https://easylist.to) | GPL-3.0 o CC BY-SA 3.0 |
| [Brave adblock-lists](https://github.com/brave/adblock-lists) y [adblock-resources](https://github.com/brave/adblock-resources) | MPL-2.0 y las de cada lista |
| [Fanboy](https://secure.fanboy.co.nz) (Cookie Monster, notificaciones) | CC BY 3.0 / licencias de EasyList |
| [AdGuard Spanish/Portuguese](https://github.com/AdguardTeam/AdguardFilters) | GPL-3.0 |
| [malware-filter (URLhaus)](https://gitlab.com/malware-filter/urlhaus-filter) | CC0 / MIT |

Si distribuyes una compilación de Jet con estos archivos, deben ir acompañados de sus licencias.
