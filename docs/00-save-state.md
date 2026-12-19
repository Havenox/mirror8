# 00 — Save State (`Mirror 8`)

> **Memória viva do projeto.** Atualize este arquivo ao final de cada fase ou marco relevante para que qualquer agente com contexto vazio retome imediatamente do ponto exato.

- **Última atualização:** 2026-12-19
- **Fase atual:** **Fases 1 a 4 (implementação + auditoria + smoke test real) concluídas** — pronto para validação auditiva/visual interativa pelo usuário no `Havenox-PC`.
- **Repositório:** `G:\DEV\Mirror8` (branch `main` · remoto `git@github.com:Havenox/mirror8.git`)
- **Escopo concluído até aqui:** Fase 0 (docs/ADRs), Fase 1 (`Mirror8.Core` + `Mirror8.Core.Tests`), Fase 2 (`Mirror8.Audio` WASAPI/COM/Smart Idle/Drift), Fase 3 (`Mirror8.App` Tray Flyout WPF + DWM Acrylic + toggle global Pausar/Retomar + DSP inline 6 bandas) e **Fase 4 (auditoria hot path zero-alloc, zero hardcode, smoke test real COM/WASAPI nos 5 endpoints do `Havenox-PC`, smoke test de boot do `Mirror8.App.exe` sem erros em log, `publish win-x64` em `artifacts/publish/`).**

---

## Ajustes após a Fase 4

- O DWM recorta a janela inteira. A película WPF permanece fixa durante a abertura. O gráfico permite arrastar cada banda em frequência e ganho, respeitando as vizinhas.
- Build Release limpo, 48 testes aprovados e zero pacotes vulneráveis. Verificação em memória do controle WPF, dos limites de edição, do Reset e da cobertura dos quatro cantos. Falta conferir a composição DWM na tela.
- A versão com os ajustes foi publicada em `artifacts/publish-eq/Mirror8.App.exe` porque a instância em execução bloqueava a pasta original.

## Snapshot do Ambiente Alvo (`Havenox-PC`)

Inspeção somente leitura realizada em 2026-12-19:

| Item | Valor Real Detectado |
| :--- | :--- |
| **Sistema Operacional** | Microsoft Windows 11 Pro · Build `26300` (`10.0.26300`) |
| **SDKs .NET** | `.NET 6.0.428`, `7.0.410`, `8.0.428`, **`10.0.302`** |
| **Windows SDK** | **`10.0.26100.0`** |
| **Fonte principal (Padrão atual)** | `Fones de ouvido (2- H868 Wireless headset)` · `USB\VID_0BDA&PID_1203` · ID `{d2200c7f-4e4e-4f77-9226-c6fbd57200ce}` |
| **Espelho principal (Painel frontal P2)** | `Realtek HD Audio 2nd output (Realtek(R) Audio)` · Realtek ALC897 · driver `6.0.9733.1` · ID `{7e4b7628-9081-4eb8-a7ee-6e4af4be83bf}` |
| **Comportamento físico crítico** | Dongle USB H868 permanece `ACTIVE` mesmo com headset desligado. O cabo P2 permanece plugado no gabinete (desconectado apenas no lado do fone), portanto `Realtek HD Audio 2nd output` também permanece `ACTIVE` continuamente. Logo, economia de CPU em idle **não** pode depender de Jack Detection — deve usar **Smart Idle por silêncio**. |
| **Softwares de áudio coexistentes** | **Soundpad** (utiliza APO no pipeline do Windows), **OBS Studio** (`33.0.1`), **FL Studio ASIO**, **ASIO4ALL** (`2.20`), **Steam Streaming Speakers/Microphone**, **NVIDIA Broadcast**. |
| **Identidade visual de referência** | `G:\DEV\mixer8\apps\flutter_v2\lib\src\core\theme\mixer8_colors.dart`, `G:\DEV\mixer8\apps\web_v2\src\design\system.css` e `G:\DEV\AI\WebDesign\mockflow-apple-liquid-glass\SKILL.md`. |

> **Atenção:** os Device IDs acima são snapshot de referência para testes manuais no `Havenox-PC`. **Jamais** hardcode esses IDs no código-fonte — toda enumeração e persistência deve ser 100% dinâmica via `IMMDeviceEnumerator`.

---

## Progresso por Fase

- [x] **Fase 0 — Repositório, Governança, Arquitetura, ADRs, Design Spec e Plano**
  - Git inicializado em `main`, `.gitignore`, `.editorconfig`, `Directory.Build.props`.
  - `README.md`, `AGENTS.md`, `docs/00-save-state.md`.
  - `docs/adr/001`, `002`, `003`.
  - `docs/architecture/01-system-architecture.md` e `02-audio-engine-and-dsp-spec.md`.
  - `docs/design/01-ui-ux-liquid-glass-spec.md`.
  - `docs/plans/01-implementation-plan.md`.
- [x] **Fase 1 — Fundação & Core DSP (`Mirror8.sln`, `Mirror8.Core`, `Mirror8.Core.Tests`)**
  - `Mirror8.sln`, `Mirror8.Core` (`net10.0`), `Mirror8.Core.Tests` (`net10.0`, xUnit).
  - Contratos de domínio (`Models/` + `IAudioEngine`), `LockFreeRingBuffer`, `DriftCompensator`, DSP puro (`BiquadCoefficients`, `BiquadFilter`, `SixBandEqualizer`, `VolumeBooster`, `SoftLimiter`, `DeviceDspChain`, `EqPresets`, `FrequencyParser`) e `SettingsStore` JSON atômico em `camelCase`.
  - Suíte xUnit: **48/48 aprovados**, **0 warnings**, **0 CVEs**.
- [x] **Fase 2 — Motor de Áudio Nativo (`Mirror8.Audio`)**
  - Interop COM Win32/WASAPI direto com GUIDs exatos e vtables verificadas no Windows SDK `10.0.26100.0`.
  - `PolicyConfigClient` seguro, `DeviceCatalog`, `DeviceWatcher` (`IMMNotificationClient`), `MasterVolumeMonitor` (somente leitura, leitura `unsafe` zero-alloc), `CaptureWorker` (MMCSS `"Pro Audio"`, Smart Idle 50 ms / 150 ms, `wakeIfIdle`), `RenderSinkWorker` isolado por destino e `AudioEngine` (anti-auto-espelhamento, pausa global, `PowerModes.Resume`).
  - `dotnet build -c Release`: **0 warnings**, **0 CVEs**.
- [x] **Fase 3 — Interface Tray Flyout *Liquid Glass Dark* (`Mirror8.App`)**
  - WPF + DWM Acrylic real (`AllowsTransparency="False"`, `DWMSBT_TRANSIENTWINDOW = 3`, `DWMWCP_ROUND = 2`, fallback sólido).
  - `TrayIconService` com ícone vetorial dinâmico, `TrayPlacementHelper` DPI-aware, `SingleInstanceGuard`, `AutostartService` (`HKCU\...\Run` somente sob toggle do usuário).
  - `OutputsView` (header com badge vivo + **toggle global Pausar/Retomar** sem perder destinos + popover de configurações + card Fonte `0 ms` + cards de destino), `DeviceDspView` (Boost amber + Soft-Limiter + EQ 6 bandas com curva vetorial `EqCurveControl` e pills de frequência editáveis `20–20000` / sufixo `k` + presets + Reset), `FlyoutWindow` (`160 ms` fade/slide, light-dismiss `180 ms`, `Esc` contextual).
  - `dotnet build -c Release`: **0 warnings**, `dotnet test`: **48/48**, **0 CVEs**, `dotnet publish win-x64`: **OK** (`artifacts/publish/`).
- [x] **Fase 4 — Validação Real no `Havenox-PC`, Auditoria & Polish Final**
  - Auditoria hot path confirmada: zero alocações (`new`), zero LINQ e zero `lock` dentro dos loops de áudio (`CaptureWorker`, `RenderSinkWorker`, `LockFreeRingBuffer`, `DriftCompensator`, `DeviceDspChain`, `SixBandEqualizer`, `BiquadFilter`). Zero Device IDs hardcoded em `src/`.
  - Smoke test real COM/WASAPI no `Havenox-PC` (`Win11 Build 26300`): enumerou corretamente os 5 endpoints ativos (`H868 Wireless headset` como padrão, `HyperX Cloud Stinger Core (Wireless) – PS`, `Steam Streaming Microphone/Speakers` e `Realtek HD Audio 2nd output`); `MasterVolumeMonitor` anexou e leu `scalar`/`muted` sem exceção COM.
  - Smoke test real do `AudioEngine` (silencioso, volume `0.0`): `Start` → `IdleSilence` (`48000 Hz`, `active=1`, `cfg=1`, zero erro), `SetPaused(true)` → `Paused` (`active=0`, `cfg=1` preservado), `SetPaused(false)` → `IdleSilence` (`active=1`, `48000 Hz`), **`Stop()` concluído em `5 ms`** (`Stopped`, zero deadlock).
  - Polish da auditoria final: callbacks de captura e `IMMNotificationClient` despachados via `ThreadPool.QueueUserWorkItem` (elimina risco de deadlock com `_controlLock`), `PrimeRenderBuffer` pré-carregando até `10 ms` de silêncio antes de `IAudioClient.Start()` e reposicionamento DPI-aware pós-`Show()` na primeira abertura do `FlyoutWindow`.
  - Smoke test de boot do `artifacts/publish/Mirror8.App.exe`: iniciou residente sem exceções (`LOG_BYTES_ADDED=0`, `ORPHAN_PROCESSES=0` ao encerrar).
  - Exit Gates finais: `dotnet build -c Release` (**0 erros, 0 warnings**), `dotnet test -c Release` (**48/48**), `dotnet list package --vulnerable --include-transitive` (**0 CVEs**), `dotnet publish win-x64` (**OK**).
  - *Pendente apenas validação auditiva/visual interativa pelo usuário* (ouvir simultaneamente H868 + Realtek P2, testar volume do teclado, Boost/EQ ao vivo, Acrylic visual e coexistência com Soundpad/OBS).

---

## Como Executar / Validar no `Havenox-PC`

```powershell
# Executar o binário publicado (fica residente na Área de Notificação)
G:\DEV\Mirror8\artifacts\publish\Mirror8.App.exe
```

1. Clique no ícone do **Mirror 8** na Área de Notificação do Windows 11.
2. Confirme a fonte padrão (`H868 Wireless headset`) e ative o switch em `Realtek HD Audio 2nd output` (e/ou `HyperX`).
3. Teste o botão **Pausar/Retomar** no topo direito (pausa sem perder os destinos marcados), o **Sync Volume** (`⇄`) com as teclas do teclado e a sub-tela **`DSP`** (Boost amber + Soft-Limiter + EQ 6 bandas editável).
4. Para testar sem depender do `settings.json` real, defina `$env:MIRROR8_SETTINGS_PATH`.
5. Para encerrar completamente, clique em `⚙ → Sair` (ou botão direito na bandeja → `Sair`).

---

## Decisões Travadas (Resumo Rápido)

- **Zero-Driver:** WASAPI Loopback nativo em vez de driver virtual/APO/Stereo Mix ([ADR-001](adr/001-wasapi-loopback-zero-driver.md)).
- **Stack Desktop:** C# / .NET 10 + WPF + Win32 DWM Acrylic `DWMSBT_TRANSIENTWINDOW` ([ADR-002](adr/002-dotnet10-wpf-dwm-acrylic.md)).
- **DSP:** Pós-sinal individual por dispositivo, padrão `OFF` (bypass puro), Boost + Soft-Limiter e EQ 6 bandas independentes ([ADR-003](adr/003-per-device-post-signal-dsp.md)).
