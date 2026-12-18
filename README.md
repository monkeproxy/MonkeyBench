# MonkeyBench

Ferramenta portátil, silenciosa e tudo-em-um de observação contínua (*burn-in*), telemetria de hardware em tempo real e cronômetro para bancada de assistência técnica de notebooks — compatível com **Windows 10 / 11 `x64`** e **WinPE Windows 10 `x64` (ex.: Sergei Strelec)**.

[![Release v1.0.1](https://img.shields.io/badge/Release-v1.0.1-2563eb?style=for-the-badge)](https://github.com/monkeproxy/MonkeyBench/releases/tag/v1.0.1)
[![Download Portátil](https://img.shields.io/badge/Download_Port%C3%A1til-.zip_win--x64-16a34a?style=for-the-badge)](https://github.com/monkeproxy/MonkeyBench/releases/download/v1.0.1/MonkeyBench-v1.0.1-win-x64-portable.zip)
[![Licença GPL-3.0](https://img.shields.io/badge/Licen%C3%A7a-GPL--3.0-0f172a?style=for-the-badge)](LICENSE)

---

## Download e Uso Portátil (Zero Instalação)

1. Baixe **[MonkeyBench-v1.0.1-win-x64-portable.zip](https://github.com/monkeproxy/MonkeyBench/releases/download/v1.0.1/MonkeyBench-v1.0.1-win-x64-portable.zip)** na aba [Releases](https://github.com/monkeproxy/MonkeyBench/releases/tag/v1.0.1).
2. Extraia a pasta em qualquer diretório ou pendrive de bancada.
3. Execute **`MonkeyBench.exe`** — sem instalador, sem alterar o Registro, sem exigir `.NET`, `VC++` ou `DirectX SDK` instalados e sem gravar arquivos `.ini`.

> **Dica de bancada:** no Windows 10/11 completo, executar como Administrador (ou com o driver assinado **PawnIO** presente) amplia os sensores de CPU/placa-mãe; em ambientes **WinPE**, o aplicativo já roda elevado e ativa automaticamente o fallback **DirectX 11 WARP** quando não há driver de vídeo carregado.

---

## Principais Características

- **100% Portátil, Offline e Silencioso:** pasta única `.NET 8 self-contained` (`win-x64`), zero áudio e zero dependência de `d3dcompiler_47.dll` (todos os **19 shaders HLSL** são pré-compilados em build time para `.cso`).
- **Interface Limpa em 4 Zonas (Sempre em Modo Janela):** construída nativamente em **Win32 + DirectX 11 + Dear ImGui** (zero WPF, WinUI ou WebView2), com abertura centralizada e tamanho mínimo travado em **`1092×614` (`16:9`)** para manter a telemetria sempre legível e ideal para gravação em vídeo de prova para o cliente.
- **Inicialização Segura em Repouso:** abre em **`PARADO`** (`00:00:00`), pré-configurado no modo **`ESTABILIDADE`** (`100%` de escala, trava `30 FPS`, qualidade **`Baixa`**), renderizando apenas 1 quadro de prévia sob demanda enquanto parado/pausado para manter CPU e GPU em repouso até o clique em **Play (`▶`)**.
- **Barra Superior Redesenhada e Popover `Ajustes gráficos`:** card flutuante com combos padronizadas de **Modo** (`ESTABILIDADE` / `DESEMPENHO` / `GAMING`, com troca bloqueada fora de `STOP`) e **GPU**, controles vetoriais **`Play/Pause`**, **`Stop`** (para e zera) e **Engrenagem (`⚙`)** com slider livre azul neon (`50%–200%`, leitura de resolução real + classificação aproximada) e cards clicáveis de **`Trava FPS`** e **`Qualidade`**.
- **Filosofia Realista (Anti-FurMark):** sem loops artificiais estilo *power virus* (`FurMark` / `FPU/AVX` extremo). Toda a carga de GPU, VRAM, CPU e RAM nasce de renderização 3D real, simulação multi-thread e alocação sob demanda com `Dispose()` explícito ao trocar de modo.
- **Seletor de GPU (DXGI) + Fallback WinPE WARP:** escolha explícita entre iGPU integrada, GPU dedicada (NVIDIA/AMD) ou **DX11 WARP** (software).

---

## Os 3 Modos de Teste

| Modo | Perfil de Equipamento | O que executa |
| :--- | :--- | :--- |
| **1. Estabilidade** | Notebooks básicos (Celeron / **2 GB RAM**), Office/Corporativos e **WinPE (WARP)** | Cena 3D pré-moldada **Midnight Neon Expressway** carregada diretamente do disco (`Assets/Scenes/Stability/`, `.glb` via `SharpGLTF.Core` + texturas PBR `.png` via `StbImageSharp`), com hatchback compacto preto em 3 LODs, céu estrelado com Lua Cheia, skyline noturno, tráfego na contramão e 3 níveis reais de qualidade (**`Baixa`** padrão, **`Padrão`** e **`Alta`** com reflexo planar, HDR/Bloom/FXAA e sombras). Trava padrão **`30 FPS`** (ciclo `30 FPS` / `60 FPS` / `Livre`) + card **`CARGAS EXTRAS`** exclusivo na barra lateral com **`Carga CPU`** (`Off` / `Média` / `Alta` em threads `BelowNormal` com SHA-256 + Deflate + ordenação) e **`Teste RAM`** (reserva controlada da RAM livre com verificação contínua de integridade). |
| **2. Desempenho** | Notebooks intermediários, corporativos, edição e CAD | Mundo aberto alpino 100% procedural com terreno PBR normal-mapped (texturas mipmapped 16× aniso), **Shadow Map dinâmico PCF 3×3 (`2048/4096`)**, **reflexo planar real no lago**, milhares de pinheiros/rochas e dezenas de milhares de gramas 3D instanciadas balançando ao vento, ciclo solar, HDR Bloom ACES e alternância orgânica de câmera (**Panorâmica ↔ Baixa altitude**). |
| **3. Gaming** | Notebooks Gamer com GPU dedicada (**RTX / RX**) | FPS destravado por padrão, Render Scale até **200%**, texturas PBR `2048×2048`, Shadow Map `4096` e HDR Multi-Pass Bloom ACES, alternando automaticamente (ou travável em `Ajustes gráficos` via card **`Subciclo Gaming`**) entre **Subciclo FPS** (alta velocidade, *sprint*, *flicks* de 180° e zoom *ADS*) e **Subciclo Horda** (**320–960 guerreiros blindados 3D** simulados em paralelo na CPU, 180 projéteis, onda AoE, 8 luzes dinâmicas e 1.100–3.200 partículas volumétricas). |

---

## Telemetria, Throttling e Prova para Cliente

- **Métricas em tempo real (thread isolada a ~1 Hz):**
  - **Desempenho gráfico:** FPS atual, mínimo, máximo, média, **`1% Low`** e *frametime* (ms);
  - **CPU:** uso (%) via `GetSystemTimes`, clock (MHz) via `CallNtPowerInformation` / `LibreHardwareMonitorLib`, temperatura atual / mínima / máxima (°C via `LibreHardwareMonitorLib` ou fallback ACPI protegido) e consumo (W quando disponível);
  - **GPU:** uso (%), clocks de núcleo/memória, temperatura / *HotSpot*, Watts e VRAM (via `LibreHardwareMonitorLib` NVML/ADL + DXGI);
  - **Memória RAM:** usada / total (GB e %) via `GlobalMemoryStatusEx` + status de integridade quando o `Teste RAM` está ativo;
  - **Thermal Throttling:** semáforo visual (`NORMAL` / `ATENÇÃO` / `THROTTLING ATIVO`) + contador de eventos combinando flags de hardware (`PROCHOT`/TjMax/GPU) e heurística de queda sustentada de clock sob carga e alta temperatura;
  - **Cargas Extras e Ventoinha:** card dedicado na barra lateral com rotação de ventoinha (`RPM`, quando exposta) e controles de **`Carga CPU`** e **`Teste RAM`** (disponíveis no modo Estabilidade).
- **Prova contínua em vídeo:** cronômetro grande (`HH:MM:SS`) controlado por **`Play/Pause`** e **`Stop`** (para e zera), **prevenção automática de suspensão/desligamento de tela** (`SetThreadExecutionState`), identificação automática do notebook via **SMBIOS** (`GetSystemFirmwareTable('RSMB')`), status de energia/bateria, ambiente (`Windows` / `WinPE`) e **data/hora reais** no rodapé.

---

## Arquitetura da Solução

```text
Assets/
└── Scenes/Stability/              # Modelos .glb (3 LODs do carro, rodovia e skyline) e texturas PBR .png pré-moldados
src/
├── MonkeyBench.Core/              # Modelos, regras por modo, cronômetro, FPS/1% Low, ThrottlingDetector e AuxiliaryWorkloadService
├── MonkeyBench.Engine/            # Motor DirectX 11 (Vortice), loaders glTF/PNG, Shadow Map, HDR/Bloom/FXAA e as 3 cenas
├── MonkeyBench.Telemetry/         # Coletor 1 Hz WinPE-safe (Win32, SMBIOS, DXGI, LibreHardwareMonitorLib e fallback ACPI)
└── MonkeyBench.App/               # Host Win32 windowed (min 1092×614), Keep-Awake, ImGui DX11 (.cso) e dashboard em 4 zonas
shaders/                           # 19 shaders HLSL (Shader Model 4.0) pré-compilados via fxc.exe
scripts/
├── compile-shaders.ps1            # Compilação automatizada .hlsl -> .cso usando fxc.exe do Windows SDK
└── StabilityAssetBuilder/         # Utilitário offline reproduzível para gerar/reexportar os assets .glb/.png da cena Estabilidade
tests/MonkeyBench.Core.Tests       # Testes unitários xUnit (19 testes)
```

---

## Compilação a partir do Código-Fonte (Windows x64)

### Pré-requisitos
- `.NET 8 SDK` (`x64`)
- Windows 10/11 SDK (`fxc.exe`)

### Passos
```powershell
# 1. Pré-compilar os 19 shaders HLSL -> .cso
./scripts/compile-shaders.ps1

# 2. Executar testes unitários
dotnet test tests/MonkeyBench.Core.Tests/MonkeyBench.Core.Tests.csproj -c Release

# 3. Publicar pasta portátil self-contained win-x64
dotnet publish src/MonkeyBench.App/MonkeyBench.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:RequireCompiledShaders=true -p:PublishSingleFile=false `
  -o dist/MonkeyBench-v1.0.1-win-x64
```

---

## Licença

Este projeto é software livre distribuído sob a licença **GNU General Public License v3.0 (GPL-3.0)**. Consulte o arquivo [LICENSE](LICENSE) para os termos completos.
