# MonkeyBench

Ferramenta portátil, silenciosa e tudo-em-um de observação contínua (*burn-in*), telemetria de hardware em tempo real e cronômetro para bancada de assistência técnica de notebooks — compatível com **Windows 10 / 11 `x64`** e **WinPE Windows 10 `x64` (ex.: Sergei Strelec)**.

## Principais Características

- **100% Portátil e Offline:** pasta única `.zip` (`.NET 8 self-contained`), zero instalação e zero áudio.
- **Sempre em Modo Janela (*Windowed*):** projetado para bancada e gravação limpa em 16:9 (`1366×768` a `1080p+`).
- **3 Modos de Teste Realistas (Anti-FurMark):**
  - **Estabilidade:** cena 3D retrô/minimalista ultraleve (30 FPS padrão, ideal para notebooks com 2 GB de RAM e WinPE/WARP), com chaves auxiliares opcionais seguras de **Carga CPU** (`BelowNormal`) e **Teste RAM** (verificação de integridade da RAM livre).
  - **Desempenho:** exploração procedural em mundo aberto com câmera alternando entre visão panorâmica e baixa altitude.
  - **Gaming:** ciclo dinâmico alternando entre subciclo **FPS** (alta velocidade, viradas bruscas, alternância de FOV) e subciclo **Horda** (dezenas/centenas de entidades na CPU, projéteis, luzes dinâmicas e partículas/*bloom*).
- **Telemetria Resiliente e Prova para Cliente:** FPS / `1% Low` / *frametime*, CPU, GPU (seletor DXGI + fallback WARP), VRAM, RAM, indicador de **Thermal Throttling**, identificação automática via SMBIOS, cronômetro, *keep-awake* e relógio real.

## Requisitos de Build

- `.NET 8 SDK` (`win-x64`)
- Windows SDK (`fxc.exe`) para pré-compilação dos shaders HLSL (`.cso`) no CI (`windows-latest`) ou em ambiente Windows local.

## Licença

Este projeto é distribuído sob a licença **GNU General Public License v3.0 (GPL-3.0)**. Consulte o arquivo [LICENSE](LICENSE) para detalhes.
