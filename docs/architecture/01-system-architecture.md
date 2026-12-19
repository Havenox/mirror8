# 01 — Arquitetura de Sistema (`Mirror 8`)

Este documento descreve a estrutura da solução `Mirror8.sln`, o grafo de dependências, o modelo de concorrência, o ciclo de vida/resiliência e o contrato de persistência em disco.

---

## 1. Grafo de Dependências (4 Projetos)

```text
Mirror8.App  (net10.0-windows, WinExe, UseWPF=true)
   ├──► Mirror8.Audio  (net10.0-windows, Library)
   │       └──► Mirror8.Core  (net10.0, Library)
   └──► Mirror8.Core  (net10.0, Library)

Mirror8.Core.Tests  (net10.0, xUnit)
   └──► Mirror8.Core  (net10.0, Library)
```

- **`Mirror8.Core`:** 100% puro/portável (`net10.0`). Sem P/Invoke, sem COM, sem WPF. Contém modelos de domínio, contratos, Ring Buffer lock-free, compensador de Clock Drift, motor DSP (Biquad 6 bandas + Boost + Soft-Limiter) e persistência JSON atômica.
- **`Mirror8.Audio`:** todo interop Win32/COM (`MMDeviceEnumerator`, `WASAPI`, `IPolicyConfig`, `IAudioEndpointVolume`), threads de tempo real (MMCSS `"Pro Audio"`), Smart Idle, hot-plug e recuperação de falhas.
- **`Mirror8.App`:** camada visual **Tray Flyout** em WPF + DWM Acrylic, ícone na Área de Notificação, ViewModels enxutos, autostart (`HKCU\...\Run` opcional) e instância única (`Mutex`).
- **`Mirror8.Core.Tests`:** testes unitários determinísticos sobre o código real de produção em `Mirror8.Core`.

---

## 2. Árvore Planejada do Repositório

```text
G:\DEV\Mirror8\
├── .editorconfig
├── .gitignore
├── AGENTS.md
├── Directory.Build.props
├── Mirror8.sln                          # Criado na Fase 1
├── README.md
├── docs\
│   ├── 00-save-state.md
│   ├── adr\
│   │   ├── 001-wasapi-loopback-zero-driver.md
│   │   ├── 002-dotnet10-wpf-dwm-acrylic.md
│   │   └── 003-per-device-post-signal-dsp.md
│   ├── architecture\
│   │   ├── 01-system-architecture.md
│   │   └── 02-audio-engine-and-dsp-spec.md
│   ├── design\
│   │   └── 01-ui-ux-liquid-glass-spec.md
│   └── plans\
│       └── 01-implementation-plan.md
├── src\
│   ├── Mirror8.Core\
│   │   ├── Mirror8.Core.csproj
│   │   ├── Models\
│   │   │   ├── AudioDeviceInfo.cs
│   │   │   ├── DestinationProfile.cs
│   │   │   ├── EngineState.cs
│   │   │   ├── EqBandConfig.cs
│   │   │   └── Mirror8Settings.cs
│   │   ├── Buffering\
│   │   │   ├── DriftCompensator.cs
│   │   │   └── LockFreeRingBuffer.cs
│   │   ├── Dsp\
│   │   │   ├── BiquadCoefficients.cs
│   │   │   ├── BiquadFilter.cs
│   │   │   ├── DeviceDspChain.cs
│   │   │   ├── EqPresets.cs
│   │   │   ├── SixBandEqualizer.cs
│   │   │   ├── SoftLimiter.cs
│   │   │   └── VolumeBooster.cs
│   │   ├── Persistence\
│   │   │   └── SettingsStore.cs
│   │   └── Abstractions\
│   │       └── IAudioEngine.cs
│   ├── Mirror8.Audio\
│   │   ├── Mirror8.Audio.csproj
│   │   ├── Interop\
│   │   │   ├── ComGuids.cs
│   │   │   ├── CoreAudioInterfaces.cs
│   │   │   ├── NativeMethods.cs
│   │   │   ├── PolicyConfigClient.cs
│   │   │   └── WaveFormatHelper.cs
│   │   ├── DeviceCatalog.cs
│   │   ├── DeviceWatcher.cs
│   │   ├── MasterVolumeMonitor.cs
│   │   ├── CaptureWorker.cs
│   │   ├── RenderSinkWorker.cs
│   │   └── AudioEngine.cs
│   └── Mirror8.App\
│       ├── Mirror8.App.csproj
│       ├── App.xaml / App.xaml.cs
│       ├── Interop\
│       │   ├── DwmAcrylicHelper.cs
│       │   └── TrayPlacementHelper.cs
│       ├── Services\
│       │   ├── AutostartService.cs
│       │   ├── SingleInstanceGuard.cs
│       │   └── TrayIconService.cs
│       ├── Theme\
│       │   ├── Colors.xaml
│       │   ├── Controls.xaml
│       │   └── Typography.xaml
│       ├── ViewModels\
│       │   ├── MainViewModel.cs
│       │   ├── DestinationItemViewModel.cs
│       │   └── DeviceDspViewModel.cs
│       └── Views\
│           ├── FlyoutWindow.xaml / .cs
│           ├── OutputsView.xaml / .cs
│           ├── DeviceDspView.xaml / .cs
│           └── EqCurveControl.cs
└── tests\
    └── Mirror8.Core.Tests\
        ├── Mirror8.Core.Tests.csproj
        ├── LockFreeRingBufferTests.cs
        ├── DriftCompensatorTests.cs
        ├── BiquadAndEqualizerTests.cs
        ├── VolumeBoostAndLimiterTests.cs
        ├── DeviceDspChainTests.cs
        └── SettingsStoreTests.cs
```

---

## 3. Modelo de Threading e Concorrência

| Thread | Prioridade / Modelo | Responsabilidade | Regra de Comunicação |
| :--- | :--- | :--- | :--- |
| **UI Thread (`Mirror8.App`)** | Normal · `STA` | WPF, animações, `TrayIcon`, `SettingsStore` (save debounced `250 ms`). | Nunca bloqueia aguardando thread de áudio; recebe eventos via `Dispatcher.BeginInvoke`. |
| **Capture Thread (`CaptureWorker`)** | MMCSS `"Pro Audio"` · `MTA` | Lê pacotes do `IAudioCaptureClient` (WASAPI Loopback), detecta silêncio (Smart Idle) e escreve nos `LockFreeRingBuffer` de cada sink ativo. | **Zero-alloc.** Escreve via SPSC lock-free em cada sink; lê lista de sinks via snapshot imutável trocado com `Volatile.Read`. |
| **Render Sink Thread (1 por destino ativo)** | MMCSS `"Pro Audio"` · `MTA` | Consome do seu próprio `LockFreeRingBuffer`, aplica `DriftCompensator`, volume/sync, `DeviceDspChain` e grava no `IAudioRenderClient`. | **Zero-alloc.** Parâmetros de volume/DSP chegam via snapshot imutável (`Volatile.Read`) ou campos atômicos. |
| **COM Notification Threads (OS Pool)** | Normal · `MTA` | Callbacks `IMMNotificationClient` (hot-plug / troca de padrão) e `IAudioEndpointVolumeCallback` (volume/mute mestre). | Não fazem trabalho pesado nem adquirem locks da UI; disparam sinalização/eventos assíncronos. |

> **Por que 1 thread isolada por destino?** Se o endpoint A (ex.: dongle USB) sofrer desconexão, reset ou jitter de driver, o endpoint B (ex.: Realtek P2) continua reproduzindo sem um único frame interrompido.

---

## 4. Ciclo de Vida e Resiliência

1. **Boot da Aplicação:**
   - `SingleInstanceGuard` verifica `Mutex` nomeado (`Local\Mirror8.SingleInstance`); se já houver instância, traz sinal de ativação e encerra.
   - `SettingsStore.Load()` carrega `%AppData%\Mirror8\settings.json` (se inexistente ou corrompido, cria backup `.bak` e retorna defaults seguros).
   - `DeviceCatalog` enumera todos os endpoints `eRender` com `DEVICE_STATE_ACTIVE`.
   - `AudioEngine` resolve a fonte (`followWindowsDefaultSource ? DefaultConsole : selectedSourceDeviceId ?? DefaultConsole`), instancia apenas os sinks habilitados (`enabled == true`) que estejam presentes e ativos, e inicia em modo **Smart Idle** até detectar áudio.
2. **Hot-Plug & Troca de Padrão (`IMMNotificationClient`):**
   - Novo dispositivo plugado: aparece imediatamente na UI; se possuir perfil salvo com `enabled == true`, seu sink é iniciado automaticamente.
   - Dispositivo removido: o sink correspondente para com segurança (seu perfil permanece salvo no `settings.json` para quando voltar).
   - Mudança do dispositivo padrão do Windows (feita pelo usuário no Windows ou dentro do Mirror 8 via `IPolicyConfig`): se `followWindowsDefaultSource == true`, o `CaptureWorker` faz re-bind limpo para a nova fonte e atualiza o `MasterVolumeMonitor`. **Se a nova fonte coincidir com um destino habilitado**, aquele sink é suspenso automaticamente enquanto for a fonte (evita feedback/auto-espelhamento!).
3. **Recuperação de Falhas & Sleep/Hibernate:**
   - Ao receber `AUDCLNT_E_DEVICE_INVALIDATED` ou `AUDCLNT_E_RESOURCES_INVALIDATED`, o worker encerra seu `IAudioClient` atual e tenta reconectar com backoff curto (`250 ms` → `500 ms` → `1000 ms` → `2000 ms`, teto `5000 ms`).
   - Ao receber `SystemEvents.PowerModeChanged` (`PowerModes.Resume`), o `AudioEngine` agenda re-sync seguro após `500 ms` para drivers USB/HDA estabilizarem.
4. **Encerramento Limpo:**
   - Cancela `CancellationTokenSource`, sinaliza eventos nativos de saída (`stopEvent`), aguarda `Thread.Join(1500 ms)` de captura e sinks, libera interfaces COM (`Marshal.ReleaseComObject`), desfaz callbacks de notificação, força flush pendente do `SettingsStore` e remove o ícone da bandeja.

---

## 5. Contrato de Persistência (`%AppData%\Mirror8\settings.json`)

- **Localização:** `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mirror8", "settings.json")`.
- **Convenção:** JSON em **`camelCase`**, UTF-8 sem BOM, indentado para legibilidade humana, `JsonStringEnumConverter`.
- **Escrita Atômica:** gravar primeiro em `settings.json.tmp` → `Flush(true)` → `File.Move(tmp, target, overwrite: true)`.
- **Debounce:** mudanças rápidas de sliders na UI agendam gravação com debounce de `250 ms`; no shutdown, flush imediato.
- **Recuperação:** se o JSON estiver inválido/corrompido no boot, mover para `settings.json.corrupt.<timestamp>.bak` e iniciar com defaults limpos (nunca crashar no boot).

### Exemplo de Schema (`schemaVersion: 1`)

```json
{
  "schemaVersion": 1,
  "startWithWindows": false,
  "followWindowsDefaultSource": true,
  "selectedSourceDeviceId": null,
  "destinations": {
    "{0.0.0.00000000}.{7e4b7628-9081-4eb8-a7ee-6e4af4be83bf}": {
      "enabled": true,
      "friendlyNameSnapshot": "Realtek HD Audio 2nd output (Realtek(R) Audio)",
      "volume": 1.0,
      "syncMasterVolume": true,
      "boostEnabled": false,
      "boostDb": 0.0,
      "softLimiterEnabled": true,
      "eqEnabled": false,
      "eqBands": [
        { "frequencyHz": 60, "gainDb": 0.0, "qFactor": 1.0 },
        { "frequencyHz": 230, "gainDb": 0.0, "qFactor": 1.0 },
        { "frequencyHz": 910, "gainDb": 0.0, "qFactor": 1.0 },
        { "frequencyHz": 3600, "gainDb": 0.0, "qFactor": 1.0 },
        { "frequencyHz": 8000, "gainDb": 0.0, "qFactor": 1.0 },
        { "frequencyHz": 14000, "gainDb": 0.0, "qFactor": 1.0 }
      ]
    }
  }
}
```

> **Invariantes de validação no `SettingsStore`:**
> - `volume`: clamp `[0.0f, 1.0f]`
> - `boostDb`: clamp `[0.0f, 18.0f]`
> - `eqBands`: sempre exatamente **6 bandas** (se vier diferente, normaliza/preenche defaults faltantes)
> - `frequencyHz`: clamp `[20.0f, 20000.0f]`
> - `gainDb`: clamp `[-12.0f, 12.0f]`
> - `qFactor`: clamp `[0.3f, 10.0f]`
