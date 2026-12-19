<h1>
  <img src="docs/assets/mirror8-icon.png" alt="Mirror 8" width="48" height="48" align="absmiddle" />
  Mirror 8
</h1>

> Espelhador de áudio em tempo real **Zero-Driver** para Windows 11 com **DSP pós-sinal individual por dispositivo** (Volume Boost + Soft-Limiter + EQ Paramétrico de 6 bandas) e interface **Tray Flyout** em estilo *Mixer 8 v2 Ultra-Dark Studio + Apple Liquid Glass*.

Parte da **Família 8**, o **Mirror 8** resolve um problema crônico do Windows: alternar manualmente a saída de áudio padrão toda vez que você conecta/desconecta o cabo P2 ou alterna entre headsets wireless. Em vez de trocar o dispositivo padrão e pausar vídeos, chamadas ou jogos, o Mirror 8 mantém a saída padrão estável (`0 ms` de latência extra) e replica o áudio em paralelo via **WASAPI Loopback** para quantos dispositivos você selecionar (`0, 1, 2... N`).

---

## Como Funciona (Arquitetura Zero-Driver)

```text
Apps (YouTube, Spotify, Jogos, Discord)
        │
        ▼
  Mixer do Windows ───────────────────────────────► Fonte / Padrão (ex.: H868 Wireless)
        │                                             • 0 ms de latência extra
        │ (cópia em paralelo via WASAPI Loopback)     • Som puro (não muda o padrão)
        ▼
 ┌── Mirror 8 (.NET 10 + WASAPI Nativo) ──────────────────────────────────────────────┐
 │  Smart Idle por silêncio (~0,00% CPU) · Ring Buffer Lock-Free · Drift Compensation │
 │                                                                                    │
 │  ├─ Realtek HD Audio 2nd output (P2) ─► [Vol/Sync] ─► [EQ 6B?] ─► [Boost+Lim?] ─►  │
 │  ├─ HyperX / Headset USB #2          ─► [Vol/Sync] ─► [EQ 6B?] ─► [Boost+Lim?] ─►  │
 │  └─ Destino N                        ─► [Vol/Sync] ─► [EQ 6B?] ─► [Boost+Lim?] ─►  │
 └────────────────────────────────────────────────────────────────────────────────────┘
```

> **Compatibilidade com Fonte Virtual (opcional):** caso no futuro você queira aplicar Boost e EQ **também** no fone principal, basta usar um cabo virtual leve (ex.: *VB-Cable*) como dispositivo padrão do Windows e marcar todos os fones físicos como destinos no Mirror 8 — **sem nenhuma alteração de código**.

---

## Funcionalidades Principais

- **Zero-Driver & Sem Pausas:** usa exclusivamente APIs nativas Win32/COM Core Audio (`WASAPI`). Não instala drivers de kernel, não injeta APO no registro e coexiste pacificamente com **Soundpad**, **OBS Studio**, **ASIO** e anti-cheats.
- **Fan-out Dinâmico (`0..N` Destinos) + Pausa Global:** replique o áudio simultaneamente para nenhum, um ou vários dispositivos ativos com hot-plug automático (`IMMNotificationClient`), ou pause/retome todo o espelhamento em 1 clique sem perder os destinos marcados.
- **Troca do Padrão do Windows na Própria UI:** altere o dispositivo padrão de áudio do Windows em 1 clique via `IPolicyConfig`; o loopback acompanha automaticamente.
- **Smart Idle por Silêncio:** quando não há áudio sendo reproduzido, o motor entra em repouso (`~0,00% CPU`) e acorda instantaneamente ao chegar o primeiro frame sonoro.
- **Volume Individual + Sync Mestre:** cada destino tem seu próprio slider de volume e opção de acompanhar (ou desvincular) o volume/mute mestre do Windows (`IAudioEndpointVolumeCallback`).
- **Compensação de Clock Drift:** ring buffer lock-free SPSC com micro-resampling adaptativo (`±0,2%`) por destino para manter codecs diferentes (ex.: Realtek HDA vs. dongle USB) sincronizados por dias sem estalos nem atraso crescente.
- **DSP Pós-Sinal Individual (Padrão `OFF`, Bypass Puro):**
  - **Volume Boost (`0 dB` a `+18 dB`)** independente por dispositivo + **Soft-Limiter** anti-clipping (`ON` por padrão quando o Boost está ativo).
  - **Equalizador Paramétrico de 6 Bandas** independente por dispositivo (frequência configurável de `20 Hz` a `20.000 Hz`, ganho de `-12 dB` a `+12 dB`, fator `Q` default `1.0`, presets rápidos e gráfico vetorial interativo em tempo real com **arraste direto dos nós** — vertical = dB, horizontal = frequência, bloqueado para não cruzar bandas vizinhas).
  - Persistência automática por `Device ID` do Windows em `%AppData%\Mirror8\settings.json`.
- **Tray Flyout (*Liquid Glass Dark*):** ícone Eco do Mirror 8 na Área de Notificação do Windows 11, no executável e no instalador. Clique abre uma janelinha translúcida com **DWM Acrylic nativo** (recorte de cantos exclusivamente pelo Windows, sem borda dupla), paleta ultra-dark e acento verde-menta Eco (`#64DCB8`), fechando automaticamente ao clicar fora.

---

## Stack Técnica

| Camada | Tecnologia | Motivo |
| :--- | :--- | :--- |
| **Runtime & Linguagem** | **C# / .NET 10** (`net10.0` / `net10.0-windows`) | SDK já instalado no host (`10.0.302`); alto desempenho com `Span<float>` e interop COM direto. |
| **Motor de Áudio** | **WASAPI Nativo (COM)** em *Event-Driven Shared Mode* | Zero driver de kernel, baixa latência (~10–20 ms nos espelhos), hot path *zero-allocation*. |
| **DSP** | **32-bit float** próprio (Biquad RBJ Direct Form II Transposed + Soft-Limiter `tanh`) | Bypass puro com custo zero quando desligado; ~0,05% CPU por destino ativo. |
| **Interface** | **WPF + Win32 DWM Acrylic** (`DWMSBT_TRANSIENTWINDOW`) | Zero Electron / zero WebView2 (~25–35 MB RAM), abertura instantânea na bandeja. |
| **Testes** | **xUnit** (`tests/Mirror8.Core.Tests`) | Validação matemática do EQ, Boost/Limiter, Ring Buffer/Drift e persistência JSON. |

---

## Pré-requisitos e Comandos Previstos

- **Sistema:** Windows 11 (Build `22621+`; testado/planejado em **Windows 11 Pro Build 26300**).
- **SDKs:** `.NET 10 SDK` (`10.0.302+`) e Windows SDK `10.0.26100.0`.

> **Estado atual do repositório:** Fases 0 a 4 concluídas, com ícone oficial unificado (`.exe`, janela, instalador, wizard de instalação e GitHub), ajustes de cantos DWM e EQ interativo por arraste finalizados, e distribuição oficial **v0.1.0** publicada na pasta [`dist/`](dist/) (versão portátil + instalador Windows Inno Setup 6). **0 erros, 0 warnings, 48/48 testes verdes e 0 CVEs.**

## Download & Distribuição (`dist/`)

| Arquivo | Tipo | Uso |
| :--- | :--- | :--- |
| `dist/Mirror8_Windows_PC_Instalador_v0.1.0.exe` | Instalador padrão Windows (Inno Setup 6) | Instala no perfil do usuário (sem exigir Admin por padrão), cria atalho no Menu Iniciar e oferece atalho na Área de Trabalho e autostart opcional. |
| `dist/Mirror8_Windows_PC_Portable_v0.1.0.zip` | Portátil (compactado) | Basta extrair e executar `Mirror8.App.exe` — zero instalação e zero alterações no registro. |
| `dist/Mirror8_Windows_PC_Portable_v0.1.0/` | Portátil (pasta pronta) | Pasta pronta para execução direta. |
| `dist/SHA256SUMS_v0.1.0.txt` | Integridade | Hashes SHA-256 dos pacotes publicados. |

> **Requisito:** Windows 11 (Build `22621+`) e **.NET 10 Desktop Runtime (x64)**.

O [SVG Eco](docs/assets/mirror8-icon.svg) é a fonte do ícone. Ao editar o SVG, execute `python scripts/generate-assets.py` antes do build. A geração usa Pillow, Playwright e Microsoft Edge.

```powershell
# Compilar em Release (0 erros, 0 warnings)
dotnet build Mirror8.sln -c Release

# Executar testes unitários (48/48)
dotnet test Mirror8.sln -c Release

# Auditar vulnerabilidades de pacotes (incl. transitivos)
dotnet list Mirror8.sln package --vulnerable --include-transitive

# Gerar distribuição completa em /dist (portátil + .zip + instalador Inno Setup 6 + SHA256SUMS)
pwsh -NoProfile -ExecutionPolicy Bypass -File scripts/build-dist.ps1
```

---

## Mapa da Documentação

| Documento | Descrição |
| :--- | :--- |
| [AGENTS.md](AGENTS.md) | Regras inegociáveis, ordem de leitura para agentes e portões obrigatórios (Exit Gates). |
| [docs/00-save-state.md](docs/00-save-state.md) | Estado atual do projeto, snapshot do `Havenox-PC` e próximo passo imediato. |
| [docs/adr/001-wasapi-loopback-zero-driver.md](docs/adr/001-wasapi-loopback-zero-driver.md) | ADR-001: Por que WASAPI Loopback Zero-Driver em vez de driver virtual/APO/Stereo Mix. |
| [docs/adr/002-dotnet10-wpf-dwm-acrylic.md](docs/adr/002-dotnet10-wpf-dwm-acrylic.md) | ADR-002: Por que .NET 10 + WPF + DWM Acrylic em vez de Electron/WinUI 3/C++. |
| [docs/adr/003-per-device-post-signal-dsp.md](docs/adr/003-per-device-post-signal-dsp.md) | ADR-003: Por que DSP pós-sinal individual por dispositivo com default OFF. |
| [docs/architecture/01-system-architecture.md](docs/architecture/01-system-architecture.md) | Estrutura da solução, threads, ciclo de vida, resiliência e schema JSON de settings. |
| [docs/architecture/02-audio-engine-and-dsp-spec.md](docs/architecture/02-audio-engine-and-dsp-spec.md) | Interfaces COM/GUIDs, WASAPI, Smart Idle, Ring Buffer/Drift, Sync Volume e matemática DSP. |
| [docs/design/01-ui-ux-liquid-glass-spec.md](docs/design/01-ui-ux-liquid-glass-spec.md) | Tokens visuais (Mixer 8 v2 + Liquid Glass Dark), DWM Acrylic Win32, Tray Flyout e wireframes. |
| [docs/plans/01-implementation-plan.md](docs/plans/01-implementation-plan.md) | Plano faseado (Fases 1 a 4), Definition of Done e catálogo de pitfalls conhecidos. |
