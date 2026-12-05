<div align="center">
  <img src="assets/branding/redotter-logo.png" alt="RedOtter" width="128" />
  <h1>RedOtter</h1>
  <p><strong>Anteriormente OptiScalerNR (<code>dlss-5-amd-project</code>)</strong></p>
  <p>Kit de herramientas gráficas para GPUs AMD Radeon</p>
  <p>
    <a href="https://github.com/TheAutomatic/dlss-5-amd-project/releases"><img src="https://img.shields.io/github/v/release/TheAutomatic/dlss-5-amd-project?include_prereleases&label=Release&color=007ec6" alt="Release" /></a>
    <a href="https://github.com/TheAutomatic/dlss-5-amd-project/releases"><img src="https://img.shields.io/github/downloads/TheAutomatic/dlss-5-amd-project/total?label=Downloads&color=4c1" alt="Downloads" /></a>
    <img src="https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20Linux-555555" alt="Platform: Windows x64 | Linux" />
    <img src="https://img.shields.io/badge/GPU-AMD%20RDNA%204%20%2F%203.5%20%2F%203-ED1C24" alt="GPU: AMD RDNA 4 / 3.5 / 3" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-PolyForm%20Noncommercial-007ec6" alt="License: PolyForm Noncommercial" /></a>
  </p>
  <p><a href="README.md">中文</a> · <a href="README.en.md">English</a> · <strong>Español</strong></p>
</div>

> [!IMPORTANT]
> **Código disponible · Totalmente gratuito · Prohibida la reventa y la eliminación de créditos**: El lanzador y los scripts de este repositorio se distribuyen bajo **[PolyForm Noncommercial License 1.0.0](LICENSE)** solo para uso personal no comercial (se prohíbe la reventa, paquetes/grupos de pago e instalación de pago). **Las obras derivadas y modificaciones no comerciales deben cumplir con [NOTICE](NOTICE)**: pueden añadir el nombre de sus propios autores, pero DEBEN conservar intactos los créditos del autor original (`TheAutomatic`), de todos los autores upstream, el enlace al repositorio oficial y todas las líneas `Required Notice:`; se prohíbe eliminar créditos o alterar los metadatos/números de versión binarios para hacerse pasar por autor original. ¡Si pagó por esta herramienta, solicite un reembolso de inmediato! Véase la [sección 6](#6-aviso-de-gratuidad-atribuciones-y-licencias).
>
> **📌 Nota sobre ramas e historial**: El historial de desarrollo anterior se conserva en la rama **`main`**. A partir de **`v2.0`**, el proyecto se reconstruyó como un lanzador ligero para facilitar el uso diario y mantener un desarrollo más limpio. Documentación anterior v1.x: **[Documentación anterior en español (Legacy README)](docs/legacy-readme/README.es.md)**.
>
> **🎉 Arquitectura y ecosistema completo v2.x**: Arquitectura **"OptiScaler oficial sin modificar + Suite modular de plugins `.asi` gráficos + Rutas de compatibilidad multimodo + Lanzador gráfico todo-en-uno"** que gestiona **OptiScaler + OptiPatcher**, **DLSSNR-AMD (DLSS Neural Rendering)**, **OpenRR (DLSS Ray Reconstruction)**, el **diagnóstico/soporte de la capa Vulkan RedRT**, el **parche AMD para RTX Remix for Minecraft**, **CameraFilters** y **OpenSR (DLSS Super Resolution)**, compatible con **OptiScaler / Standalone / ReShade (D3D9–D3D12 y Vulkan, 32 y 64 bits) / RTX Remix for Minecraft (Java Edition)**, además de paquetes independientes con lanzador gráfico para **Linux / SteamOS (Proton)**.

**Agradecimiento especial** a todos los usuarios por sus pruebas y comentarios, y a las decenas de miembros de la comunidad de Bilibili que colaboraron en el diseño del icono de la nutria.

Este repositorio incluye un lanzador gráfico **Fluent UI** (Windows **`OptiScalerNRLauncher.exe`** / Linux **`OptiScalerNR-Launcher.sh`**) que escanea automáticamente las bibliotecas de Steam / Epic / GOG / XBOX / Heroic / Lutris, analiza las importaciones PE y arquitectura del juego para recomendar el modo y DLL proxy óptimos, gestiona la extracción sin conexión y actualizaciones de componentes, y despliega **OptiScaler oficial sin modificar**, **OptiPatcher**, **DLSSNR-AMD (`dlssnr-amd.asi`)**, **OpenRR (`openrr-amd.asi`)**, el **parche AMD para RTX Remix for Minecraft**, **CameraFilters (`CameraFilters.asi`)** y **OpenSR (`opensr-amd.asi`)**, junto con **diagnóstico y sincronización de la capa Vulkan RedRT**.

**Página del proyecto: [github.com/TheAutomatic/dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)**

---

## Índice
- [1. Arquitectura principal y créditos](#1-arquitectura-principal-y-créditos)
- [2. ⚡ Guía de instalación rápida (Windows y Linux)](#2--guía-de-instalación-rápida-windows-y-linux)
- [3. Capacidades de los plugins y componentes](#3-capacidades-de-los-plugins-y-componentes)
- [4. Atajos de teclado y menús en el juego](#4-atajos-de-teclado-y-menús-en-el-juego)
- [5. Reparación de compatibilidad, registros y desinstalación](#5-reparación-de-compatibilidad-registros-y-desinstalación)
- [6. Aviso de gratuidad, atribuciones y licencias](#6-aviso-de-gratuidad-atribuciones-y-licencias)

---

## 1. Arquitectura principal y créditos

La serie `2.x` deja atrás las compilaciones modificadas de `OptiScaler.dll` y adopta una arquitectura desacoplada basada en **OptiScaler oficial + plugins `.asi` independientes + rutas de compatibilidad multimodo**:

| Componente | Origen y autor | Función y características |
|---|---|---|
| **[OptiScaler](https://github.com/optiscaler/OptiScaler)** + **[OptiPatcher](https://github.com/optiscaler/OptiPatcher)**<br>(Puente oficial y desbloqueo DLSS) | Compilaciones oficiales Nightly / Rolling upstream (verificadas por SHA-256; reemplazable por otras compilaciones) | Conversión universal de reescalado (DLSS/XeSS/FSR → FSR 3.1 / FSR 4 / XeSS) y generación de fotogramas (DLSSG → FSR3 FG / XeFG), cargando `OptiScaler\plugins\*.asi`; `OptiPatcher.asi` desbloquea opciones DLSS nativas en más de 270 juegos |
| **`dlssnr-amd.asi`**<br>(DLSSNR-AMD · DLSS Neural Rendering) | **[mochizuki0323 / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)**<br>**[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)** | Ejecuta DLSS Neural Rendering en GPUs AMD **RX 9000 (RDNA4)** y **RX 7000 / 700M / 800M / 8000S (RDNA3 / 3.5)**; soporta **D3D12 Direct-ELF**, **puente D3D11→D3D12** y **Vulkan ACO**, con rutas OptiScaler / Standalone / ReShade (32 y 64 bits) |
| **`openrr-amd.asi`**<br>(OpenRR · DLSS Ray Reconstruction) | **[Storm (Matheus) / OpenRR](https://github.com/OpenNeuralRendering/OpenRR)**<br>**[TheAutomatic / OpenRR-ASI](https://github.com/TheAutomatic/OpenRR-ASI)** | Ejecuta la red **DLSS Ray Reconstruction (DLSS-RR)** de forma nativa en GPUs AMD **RDNA4 (probado)** y **RDNA3 / RDNA3.5 (experimental)**; soporta **D3D12 Direct-ELF** y **Vulkan**, coexistiendo con `dlssnr-amd.asi` y ReShade / RenoDX |
| **[RedRT](https://github.com/TheAutomatic/RedRT)**<br>(Diagnóstico y capa Vulkan RT, Windows) | **[TheAutomatic / RedRT](https://github.com/TheAutomatic/RedRT)** | Capa de aceleración de trazado de rayos Vulkan (Wave32 sparse RT en AMD RDNA4); el lanzador integra comprobación de estado, diagnóstico y sincronización de la capa junto con OpenRR / RTX Remix |
| **[rtx-remix-minecraft-amd-patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)**<br>(Parche RTX Remix for Minecraft) | **[NVIDIAGameWorks / rtx-remix-minecraft](https://github.com/NVIDIAGameWorks/rtx-remix-minecraft)** (Apache-2.0)<br>**[TheAutomatic / rtx-remix-minecraft-amd-patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)** | Escanea instancias de PrismLauncher / `.minecraft\remix-sdk`, despliega `OptiScaler.dll` sin renombrar, respalda y parchea `remixbridge.dll` desbloqueando **Wave32 RTX Sparse Rendering (~2.5× más rápido en PT)** (restaurable al desinstalar) y activa `VulkanExtensionSpoofing = true` |
| **`CameraFilters.asi`**<br>(CameraFilters · Filtros y posprocesado) | **[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)**<br>**[TheAutomatic / CameraFilters](https://github.com/TheAutomatic/CameraFilters)** | Plugin ASI de filtros de cámara, color y posprocesado en tiempo real; accesible en el juego vía `Insert` → `PLUGINS` → `Camera Filters` |
| **`opensr-amd.asi`**<br>(OpenSR · DLSS Super Resolution, Windows) | **[TheAutomatic / OpenSR](https://github.com/TheAutomatic/OpenSR)** | Ejecuta DLSS Super Resolution de forma nativa en GPUs AMD vía OptiScaler (`Dx12Upscaler=OpenSR`), cargando automáticamente `nvngx_dlss.dll` desde `opensr-amd/` o la carpeta del juego (`310.5.3+` para Preset K/L/M) |
| **[ReShade](https://github.com/crosire/reshade) / [DXVK](https://github.com/doitsujin/dxvk) / [Vulkan Loader](https://github.com/KhronosGroup/Vulkan-Loader)**<br>(Runtimes de compatibilidad) | Incluidos vía `DLSSNR-AMD` bajo sus licencias originales (ver `Licenses/`) | Habilitan las rutas ReShade Feeder de 32 y 64 bits para juegos D3D9 / D3D10 / D3D11 / D3D12 / Vulkan sin DLSS / FSR / XeSS nativo |

---

## 2. ⚡ Guía de instalación rápida (Windows y Linux)

### Instalación con el lanzador gráfico en Windows (Recomendado)

1. **Descargar y descomprimir**: Descargue `OptiScaler-NR-Windows-<version>.zip` desde [Releases](https://github.com/TheAutomatic/dlss-5-amd-project/releases) y descomprímalo por completo.
2. **Abrir el lanzador**: Haga doble clic en **`OptiScalerNRLauncher.exe`** para abrir el lanzador **`RedOtter`**.
3. **Seleccionar juego y modo de despliegue**:
   - Elija el juego en la lista izquierda (o pulse **`+`** arriba a la derecha para añadir el `.exe` del juego o una instancia de RTX Remix Minecraft; en Unreal Engine suele ser `<Game>\Binaries\Win64\*-Shipping.exe`);
   - El lanzador recomendará automáticamente el modo (**OptiScaler** / **Standalone** / **ReShade [32 y 64 bits]** / **RTX Remix for Minecraft**) y el proxy óptimo (`dxgi.dll` o `winmm.dll`).
4. **Marcar los plugins `.asi` y componentes que desee instalar**:
   - **[☑] `dlssnr-amd.asi` (DLSS Neural Rendering · Mochizuki)**:
     - La primera vez, pulse **"Import model source file…"** y elija su `nvngx_dlssnr.dll` (`310.9.16` o `310.8.0`). El lanzador lo copiará en su carpeta y extraerá los modelos automáticamente para todos los juegos futuros.
   - **[☑] `openrr-amd.asi` (OpenRR Ray Reconstruction)**:
     - Compatible con juegos con Ray Reconstruction nativo. Si ya existe `nvngx_dlssd.dll` `310.9.1.0` o `310.9.16.0` en algún juego instalado, se detecta automáticamente; si se solicita, pulse **"Import nvngx_dlssd.dll…"** una vez y elija `nvngx_dlssd.dll` versión **`310.9.1.0` o `310.9.16.0`**.
   - **Capa Vulkan RedRT (Windows, Opcional)**: Diagnóstico integrado y sincronización en un clic para paquetes RedRT.
   - **[☐] `CameraFilters.asi` (CameraFilters)**: Instala filtros de cámara y posprocesado en tiempo real (`Insert` → `PLUGINS` → `Camera Filters`).
   - **[☐] `opensr-amd.asi` (OpenSR Super Resolution, Windows)**: Activa `Dx12Upscaler=OpenSR` y carga automáticamente `nvngx_dlss.dll` (`310.5.3+` para Preset K/L/M).
   - **[☐] Instalar OptiPatcher (Opcional)**: Desbloquea opciones DLSS nativas en más de 270 juegos.
5. **Instalar en un clic**: Pulse **"Install RedOtter"** (o **"Update RedOtter"**) arriba a la derecha.

### Lanzador gráfico en Linux / SteamOS (Proton, experimental)

Descargue `OptiScaler-NR-Linux-x86_64-<version>.tar.gz` (juegos de 64 bits: OptiScaler con DLSSNR-AMD + OpenRR + CameraFilters + OptiPatcher + ReShade + RTX Remix MC experimental) o `OptiScaler-NR-Linux-i686-<version>.tar.gz` (juegos de 32 bits: solo ReShade Feeder):

```bash
tar -xzf OptiScaler-NR-Linux-x86_64-<version>.tar.gz && cd OptiScaler-NR-Linux-x86_64-<version>
./OptiScalerNR-Launcher.sh                   # lanzador gráfico (python3 >= 3.8; escanea Steam / Heroic / Lutris)
./OptiScalerNR-Launcher.sh --install-desktop # añadir al menú de aplicaciones
bash uninstall.sh "/ruta/a/la/carpeta/del/juego"
```
En las **Opciones de lanzamiento** de Steam, copie la línea mostrada por el lanzador, por ejemplo: `WINEDLLOVERRIDES="dxgi=n,b" %command%`.

---

## 3. Capacidades de los plugins y componentes

- **`dlssnr-amd.asi` (DLSSNR-AMD · DLSS Neural Rendering)**: Soporta **RX 9000 (RDNA4)** y **RX 7000 / 700M / 800M / 8000S (RDNA3 / RDNA3.5)** en las 4 redes (`CC_SMALL_FP8`, `CC_SMALL_FP8_OPTIMIZED`, `CC_SILVER_AARDWOLD`, `CC_SILVER_AARDWOLD_OPTIMIZED` con INT4), con ejecución **D3D12 Direct-ELF**, **puente D3D11→D3D12** y **Vulkan**.
- **`openrr-amd.asi` (OpenRR · DLSS Ray Reconstruction)**: Soporta **RDNA4 (probado)** y **RDNA3 / RDNA3.5 (experimental)** (con `nvngx_dlssd.dll` `310.9.1.0` o `310.9.16.0`), ejecutando reconstrucción de rayos neuronal en **D3D12 Direct-ELF** y **Vulkan** sin conflictos con `dlssnr-amd.asi` ni ReShade / RenoDX, además de compatibilidad con Linux / Proton (`vkd3d-proton`, Mesa RADV ≥ 26.3).
- **`RedRT` y `RTX Remix for Minecraft`**: Diagnóstico y sincronización de la capa Vulkan RT **RedRT** (Wave32 sparse RT en AMD RDNA4, Windows) y despliegue/restauración limpia de `OptiScaler.dll` + `remixbridge.dll` parcheado para Minecraft RTX Remix.
- **`CameraFilters.asi` (CameraFilters)**: Filtros de cámara, color y posprocesado en tiempo real accesibles desde `Insert` → `PLUGINS` → `Camera Filters`.
- **`opensr-amd.asi` (OpenSR · DLSS Super Resolution, Windows)**: Activa `Dx12Upscaler=OpenSR` para ejecutar DLSS Super Resolution de forma nativa en AMD cargando `nvngx_dlss.dll` desde `opensr-amd/` o la carpeta del juego (`310.5.3+` para Preset K/L/M).

---

## 4. Atajos de teclado y menús en el juego

(El lanzador de Windows incluye un menú de configuración de atajos de Mochizuki y muestra pistas en línea junto a cada plugin.)

| Tecla | Menú / Función | Descripción |
|---|---|---|
| **`Insert (Ins)`** | **Menú OptiScaler** + **Panel OpenRR** | Ajusta el reescalado y la generación de fotogramas; si `openrr-amd.asi` está instalado, el **panel de OpenRR se abre y cierra junto con `Insert`** |
| **`End`** | **NR Control (Panel Mochizuki NR)** | Ajusta todos los parámetros de `dlssnr-amd.asi`: cambio de red en vivo, estilo RenoDX / wilsjo2, Passes (1–3), HUD fix y diagnóstico |
| **`Ctrl + F11`** | Cambiar red NR | Alterna rápidamente entre las redes neuronales instaladas |
| **`F5`** | Captura comparativa NR | Guarda capturas con y sin NR en la carpeta `NR Screenshots\` del juego |

---

## 5. Reparación de compatibilidad, registros y desinstalación

- **Reparación de compatibilidad (XeSS / FidelityFX)**: Permite respaldar y actualizar `libxess.dll` / `libxell.dll` / `amd_fidelityfx_*.dll` del juego en un clic y restaurarlos cuando quiera.
- **Registros de reporte de errores (Bug report logs)**: Pulse el botón superior en el lanzador para generar un archivo `.zip` en el Escritorio con `OptiScaler.log`, `dlssnr-amd.log`, `openrr-amd.log`, archivos `.ini`, información del sistema y eventos recientes de fallos del controlador.
- **Desinstalación limpia**: Pulse **"Uninstall"** en el lanzador (o ejecute `Uninstall_OptiScaler_NR.bat` en la carpeta del juego) para eliminar todos los archivos instalados y restaurar el `remixbridge.dll` original en RTX Remix MC.

---

## 6. Aviso de gratuidad, atribuciones y licencias

Este software es completamente gratuito para uso personal no comercial. **Se prohíbe la reventa comercial, paquetes/grupos/descargas de pago o servicios de instalación/ajuste de pago.** Si pagó por él, solicite un reembolso de inmediato.

**Las modificaciones no comerciales, reempaquetados y obras derivadas DEBEN cumplir con [NOTICE](NOTICE)**: pueden acreditar a sus propios autores, pero DEBEN conservar intactos los créditos del autor original (`TheAutomatic`), todos los avisos de derechos de autor upstream, la URL del repositorio oficial y todas las líneas `Required Notice:`. **Se prohíbe eliminar créditos o alterar los metadatos/números de versión binarios para hacerse pasar por autor original.**

Los textos completos de licencia de todos los componentes upstream y de terceros se incluyen en `Licenses/` junto con [NOTICE](NOTICE):

- **[TheAutomatic / dlss-5-amd-project](https://github.com/TheAutomatic/dlss-5-amd-project)** — **[PolyForm Noncommercial License 1.0.0](LICENSE)** (ver [NOTICE](NOTICE))
- **[RTX Remix for Minecraft AMD Patch](https://github.com/TheAutomatic/rtx-remix-minecraft-amd-patch)** (`remixbridge.dll`) — **PolyForm Noncommercial License 1.0.0** (derivado de [NVIDIAGameWorks/rtx-remix-minecraft](https://github.com/NVIDIAGameWorks/rtx-remix-minecraft), **Apache License 2.0**; cabecera C API **MIT License**)
- **[OptiScaler](https://github.com/optiscaler/OptiScaler)** — **GPL-3.0 License** (agregado independiente sin modificar; código fuente correspondiente en `Licenses/OptiScaler_SOURCE.txt`)
- **[TheAutomatic / DLSSNR-AMD](https://github.com/TheAutomatic/DLSSNR-AMD)** (`dlssnr-amd.asi`) — **PolyForm Noncommercial License 1.0.0** (modificaciones de TheAutomatic), derivado de **[Mochizuki / DLSSNR-AMD](https://gitlab.com/mochizuki0323/DLSSNR-AMD)** (**MIT License**, © mochizuki0323)
- **[TheAutomatic / OpenRR-ASI](https://github.com/TheAutomatic/OpenRR-ASI)** (`openrr-amd.asi`) — **PolyForm Noncommercial License 1.0.0** (modificaciones de TheAutomatic), derivado de **[Storm (Matheus) / OpenRR](https://github.com/OpenNeuralRendering/OpenRR)** (**MIT License**, © 2026 OpenNR)
- **[TheAutomatic / RedRT](https://github.com/TheAutomatic/RedRT)** — capa Vulkan RT para AMD RDNA4 (diagnóstico y sincronización integrados en el lanzador)
- **[D-PhoebeFOX / CameraFilters](https://github.com/D-PhoebeFOX/CameraFilters)** / **[TheAutomatic / CameraFilters](https://github.com/TheAutomatic/CameraFilters)** (`CameraFilters.asi`) — licencia en `Licenses/CameraFilters_LICENSE.txt`
- **[TheAutomatic / OpenSR](https://github.com/TheAutomatic/OpenSR)** (`opensr-amd.asi`) — licencia y avisos en `Licenses/OpenSR_LICENSE.txt` y `Licenses/OpenSR_THIRD_PARTY.md`
- **[RenoDX / clshortfuse](https://github.com/clshortfuse/renodx)** — **MIT License** (`Licenses/RenoDX_MIT.txt`)
- **[OptiPatcher](https://github.com/optiscaler/OptiPatcher)** — **GPL-3.0 License** (agregado independiente sin modificar; código fuente correspondiente en `Licenses/OptiPatcher_SOURCE.txt`)
- **[ReShade](https://github.com/crosire/reshade)** — **BSD-3-Clause License** (`Licenses/ReShade-LICENSE.md`)
- **[DXVK](https://github.com/doitsujin/dxvk)** — **zlib License** (`Licenses/DXVK-LICENSE.txt`)
- **[Vulkan Loader](https://github.com/KhronosGroup/Vulkan-Loader)** — **Apache License 2.0** (`Licenses/Vulkan-Loader-LICENSE.txt`, parches en `vulkan/Vulkan-Loader-PATCHES.diff`)
- **[DLSS5-Feeder](https://github.com/jlrouzies-fr/DLSS5-Feeder)** (`DLSS5_Feed.fx`) & **[vort_Shaders](https://github.com/vortigern11/vort_Shaders)** — **MIT License** (`Licenses/DLSS5_Feed-LICENSE.txt`, `Licenses/vort-LICENSE.txt`)
- **[Dear ImGui](https://github.com/ocornut/imgui)** (**MIT License**, `Licenses/DearImGui-LICENSE.txt`), **[Inter Font](https://github.com/rsms/inter)** (**SIL OFL 1.1**, `Licenses/Inter-LICENSE.txt`), **AMD FidelityFX / Intel XeSS / DirectX Agility SDK** (licencias originales en `Licenses/`)
