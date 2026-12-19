# 01 — Plano de Implementação Detalhado (`Mirror 8`)

Roteiro executável em **4 Fases sequenciais** após a **Fase 0 (concluída)**. Cada fase tem escopo fechado, arquivos exatos, comandos de verificação e critérios objetivos de conclusão (*Definition of Done*).

> **Pré-requisito:** antes de iniciar qualquer fase, siga o protocolo de leitura em [AGENTS.md](../../AGENTS.md#1-protocolo-de-leitura-obrigatória-contexto-vazio).

---

## Fase 1 — Fundação, DSP Puro, Buffering & Persistência (`Mirror8.Core` + `Mirror8.Core.Tests`)

**Objetivo:** entregar 100% da lógica independente de Windows/UI testada matematicamente e com zero alocações no hot path.

### Arquivos a Criar
- `Mirror8.sln`
- `src/Mirror8.Core/Mirror8.Core.csproj` (`TargetFramework = net10.0`)
- `src/Mirror8.Core/Models/`:
  - `AudioDeviceInfo.cs` (`record` imutável: `Id`, `FriendlyName`, `IsDefault`, `IsActive`)
  - `EqBandConfig.cs` (`FrequencyHz`, `GainDb`, `QFactor` com clamps seguros)
  - `DestinationProfile.cs` (`Enabled`, `FriendlyNameSnapshot`, `Volume`, `SyncMasterVolume`, `BoostEnabled`, `BoostDb`, `SoftLimiterEnabled`, `EqEnabled`, `EqBands[6]`, factory `CreateDefault(...)`)
  - `Mirror8Settings.cs` (`SchemaVersion = 1`, `StartWithWindows`, `FollowWindowsDefaultSource`, `SelectedSourceDeviceId`, `Destinations`)
  - `EngineState.cs` (`enum`: `Stopped`, `IdleSilence`, `Mirroring`, `Error` + snapshot `EngineStatusSnapshot`)
- `src/Mirror8.Core/Abstractions/IAudioEngine.cs`
- `src/Mirror8.Core/Buffering/`:
  - `LockFreeRingBuffer.cs` (SPSC potência de 2 em `float[]`, índices `long` com `Volatile`, `Write`, `Read`, `Reset`, contadores de overrun/underrun)
  - `DriftCompensator.cs` (controle proporcional suave com deadband `±4 ms` e clamp `[0.998, 1.002]` + resampler linear fracionário estéreo zero-alloc)
- `src/Mirror8.Core/Dsp/`:
  - `BiquadCoefficients.cs` (struct `readonly` com cálculo RBJ Peaking EQ e `EvaluateMagnitudeSquared(omega)`)
  - `BiquadFilter.cs` (Direct Form II Transposed estéreo, reset seguro anti-NaN)
  - `SixBandEqualizer.cs` (6 bandas com bypass por banda `|gainDb| < 0.01`, troca atômica de snapshot de coeficientes e `EvaluateTotalDb(frequencyHz)` para o gráfico da UI)
  - `VolumeBooster.cs` (`10^(boostDb/20)` com suavização de ganho)
  - `SoftLimiter.cs` (linear até `-1.5 dBFS`, joelho `tanh` até `-0.1 dBFS`, guarda anti-NaN/Infinity)
  - `DeviceDspChain.cs` (orquestra `EQ -> Boost+Limiter -> effectiveGain` com **bypass puro** quando ambos `OFF`)
  - `EqPresets.cs` (`Flat`, `Bass`, `Vocal`, `Agudos`)
- `src/Mirror8.Core/Persistence/SettingsStore.cs` (`camelCase`, `JsonStringEnumConverter`, escrita atômica `.tmp -> Move`, recuperação de arquivo corrompido com `.bak`, debounce helper)
- `tests/Mirror8.Core.Tests/Mirror8.Core.Tests.csproj` (`net10.0`, xUnit) + suíte:
  - `LockFreeRingBufferTests.cs` (wrap-around, leitura parcial, overrun avançando `readIndex`, underrun preenchendo zeros)
  - `DriftCompensatorTests.cs` (deadband retorna exatamente `1.0`, clamping em `±0.2%`, continuidade de fase sem NaN)
  - `BiquadAndEqualizerTests.cs` (resposta em frequência na freq central ≈ `gainDb`, flat = `0 dB`, bypass quando `EqEnabled == false`)
  - `VolumeBoostAndLimiterTests.cs` (ganho exato em dB, preservação linear abaixo de `-1.5 dBFS`, teto ≤ `-0.1 dBFS`, proteção NaN/Infinity)
  - `DeviceDspChainTests.cs` (bypass puro bit-a-bit idêntico quando `OFF`, ordem `EQ -> Boost+Limiter`, aplicação de `effectiveGain`)
  - `SettingsStoreTests.cs` (round-trip `camelCase`, enums como string, clamps em valores inválidos, escrita atômica e fallback de JSON corrompido)

### Verificação
```powershell
dotnet build Mirror8.sln -c Release
dotnet test Mirror8.sln -c Release
dotnet list Mirror8.sln package --vulnerable --include-transitive
```

### Definition of Done (Fase 1)
- 0 erros e 0 warnings em `Release`.
- 100% dos testes unitários verdes.
- 0 pacotes vulneráveis.
- Commit atômico: `feat(core): implementa modelos, ring buffer, drift compensator, DSP 6 bandas e SettingsStore` + `test(core): ...`.
- Atualizar `docs/00-save-state.md`.

---

## Fase 2 — Motor de Áudio Nativo (`Mirror8.Audio`)

**Objetivo:** implementar todo o pipeline WASAPI Loopback → Fan-out N destinos com Smart Idle, Clock Drift, hot-plug, troca do dispositivo padrão e sincronização de volume mestre — totalmente desacoplado da UI.

### Arquivos a Criar
- `src/Mirror8.Audio/Mirror8.Audio.csproj` (`TargetFramework = net10.0-windows`, referência para `Mirror8.Core`)
- `src/Mirror8.Audio/Interop/`:
  - `ComGuids.cs` (todos os GUIDs exatos de `docs/architecture/02-audio-engine-and-dsp-spec.md`)
  - `CoreAudioInterfaces.cs` (interfaces COM com ordem exata de vtable e `[PreserveSig]` no hot path)
  - `NativeMethods.cs` (`CreateEventW`, `SetEvent`, `WaitForMultipleObjects`, `CloseHandle`, `AvSetMmThreadCharacteristicsW`, `AvRevertMmThreadCharacteristics`, `PropVariantClear`)
  - `WaveFormatHelper.cs` (construção/leitura de `WAVEFORMATEX` / `WAVEFORMATEXTENSIBLE` float32 estéreo)
  - `PolicyConfigClient.cs` (wrapper seguro de `IPolicyConfig::SetDefaultEndpoint` para os 3 `ERole` com fallback booleano)
- `src/Mirror8.Audio/DeviceCatalog.cs` (enumera `eRender` ativos + `FriendlyName` + dispositivo padrão atual)
- `src/Mirror8.Audio/DeviceWatcher.cs` (`IMMNotificationClient` thread-safe com eventos C#)
- `src/Mirror8.Audio/MasterVolumeMonitor.cs` (`IAudioEndpointVolumeCallback` somente leitura, publica `Scalar` e `IsMuted` via `Volatile`)
- `src/Mirror8.Audio/CaptureWorker.cs` (MMCSS `"Pro Audio"`, Loopback event-driven, `WaitForMultipleObjects` 50 ms para Smart Idle, fan-out zero-alloc para sinks ativos)
- `src/Mirror8.Audio/RenderSinkWorker.cs` (1 thread MMCSS `"Pro Audio"` por destino, consome `LockFreeRingBuffer`, aplica `DriftCompensator`, `DeviceDspChain`, `effectiveGain` suavizado, recuperação com backoff em `AUDCLNT_E_DEVICE_INVALIDATED`)
- `src/Mirror8.Audio/AudioEngine.cs` (implementa `IAudioEngine`, coordena catálogo, watcher, master volume, captura e ciclo de vida dos sinks, previne auto-espelhamento quando destino == fonte, lida com `PowerModes.Resume` e shutdown limpo)

### Verificação
- `dotnet build Mirror8.sln -c Release` (0 erros, 0 warnings).
- `dotnet test Mirror8.sln -c Release` (100% verde).
- `dotnet list Mirror8.sln package --vulnerable --include-transitive` (0 CVEs).
- Checar manualmente que não há `new`, LINQ ou `lock` dentro dos loops de `CaptureWorker` e `RenderSinkWorker`.
- Commit atômico: `feat(audio): implementa motor WASAPI loopback, Smart Idle, drift compensation e interop COM`.
- Atualizar `docs/00-save-state.md`.

---

## Fase 3 — Interface Tray Flyout *Liquid Glass Dark* (`Mirror8.App`)

**Objetivo:** entregar a aplicação desktop final residente na Área de Notificação com visual fiel ao *Mixer 8 v2 + Apple Liquid Glass Dark*, DWM Acrylic nativo do Windows 11 e todas as telas funcionando inline.

### Arquivos a Criar
- `src/Mirror8.App/Mirror8.App.csproj` (`TargetFramework = net10.0-windows`, `OutputType = WinExe`, `UseWPF = true`, `UseWindowsForms = true` somente se optar por `NotifyIcon` nativo — evita dependência externa)
- `src/Mirror8.App/Interop/`:
  - `DwmAcrylicHelper.cs` (receita exata: `DWMWA_USE_IMMERSIVE_DARK_MODE`, `DWMWCP_ROUND`, `DWMSBT_TRANSIENTWINDOW` + fallback sólido)
  - `TrayPlacementHelper.cs` (`MonitorFromPoint` + `GetMonitorInfoW` DPI-aware, margem `12 px` acima da barra de tarefas)
- `src/Mirror8.App/Services/`:
  - `SingleInstanceGuard.cs` (`Mutex` nomeado + sinal para focar instância existente)
  - `AutostartService.cs` (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Mirror8`, gravado apenas quando o usuário ativar)
  - `TrayIconService.cs` (ícone minimalista Mirror 8 na bandeja, clique esquerdo toggle com debounce `180 ms`, menu de contexto com Abrir / Desativar espelhos / Sair)
- `src/Mirror8.App/Theme/`:
  - `Colors.xaml`, `Typography.xaml`, `Controls.xaml` (todos os tokens de `docs/design/01-ui-ux-liquid-glass-spec.md`: glass cards, pill switches, slider verde/amber, botões táteis `scale 0.975`, scrollbar mínima)
- `src/Mirror8.App/ViewModels/`:
  - `MainViewModel.cs` (lista de fontes/destinos, troca do padrão via `IPolicyConfig`, status ao vivo, navegação inline, debounce de save)
  - `DestinationItemViewModel.cs` (toggle, volume, sync, flags de dot Boost/EQ)
  - `DeviceDspViewModel.cs` (Boost on/off + dB + Soft-Limiter, EQ on/off + 6 bandas editáveis + presets + `Reset`, recálculo em tempo real da curva)
- `src/Mirror8.App/Views/`:
  - `FlyoutWindow.xaml / .cs` (`AllowsTransparency="False"`, `WindowChrome`, fade + slide-up `160 ms`, `Deactivated` light-dismiss, `Esc`)
  - `OutputsView.xaml / .cs` (header, card Fonte `0 ms`, lista `Espelhar para`, rodapé e popover de configurações)
  - `DeviceDspView.xaml / .cs` (sub-tela inline com `← Voltar`, Volume Boost amber, Soft-Limiter, gráfico EQ, 6 sliders verticais + pills de frequência editáveis `20–20000 Hz` / suporte a sufixo `k`, presets)
  - `EqCurveControl.cs` (`FrameworkElement` leve desenhando grade dB/log-freq, curva `#1ED760` e preenchimento translúcido via `DrawingContext`)
- `src/Mirror8.App/App.xaml / .cs` (bootstrap seguro, wiring `AudioEngine` + `SettingsStore`, tratamento global de exceções não tratadas com log local em `%AppData%\Mirror8\logs\`, shutdown limpo)

### Verificação
- `dotnet build Mirror8.sln -c Release` (0 erros, 0 warnings).
- `dotnet test Mirror8.sln -c Release` (100% verde).
- `dotnet list Mirror8.sln package --vulnerable --include-transitive` (0 CVEs).
- `dotnet publish src/Mirror8.App/Mirror8.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/publish` limpo.
- Commit atômico: `feat(app): implementa Tray Flyout WPF com DWM Acrylic, Saidas e DSP inline 6 bandas`.
- Atualizar `docs/00-save-state.md`.

---

## Fase 4 — Validação Real no `Havenox-PC`, Auditoria & Polish

**Objetivo:** validar comportamento real no hardware do usuário e garantir estabilidade contínua.

### Checklist de Aceite em Hardware Real (`Havenox-PC`)
1. **Fluxo principal H868 → Realtek P2:**
   - Reproduzir vídeo/música com `H868 Wireless headset` como padrão e `Realtek HD Audio 2nd output` marcado.
   - Confirmar que áudio sai **simultaneamente** em ambos, sem pausar nada e sem alterar o dispositivo padrão do Windows.
2. **Smart Idle:**
   - Pausar todo áudio por 10 s → confirmar status `Em espera (silêncio)` e CPU do `Mirror8.App` em `~0,0%` no Gerenciador de Tarefas.
   - Retomar áudio → confirmar retomada instantânea sem estalo.
3. **Volume Sync & Independente:**
   - Com Sync ON, usar teclas de volume/mute do teclado → confirmar acompanhamento no Realtek P2.
   - Com Sync OFF, confirmar controle independente do slider do destino.
4. **DSP Pós-Sinal Individual:**
   - Confirmar que com Boost e EQ `OFF`, o som é idêntico ao bypass puro.
   - Ligar Boost `+6 dB` + Soft-Limiter no Realtek P2 → confirmar reforço sem distorção/estouro.
   - Ligar EQ 6 bandas, editar frequência (ex.: `230` → `180 Hz` e `3600` → `3.2k`) → confirmar curva em tempo real sem cliques audíveis.
   - Fechar e reabrir o Mirror 8 → confirmar persistência exata em `%AppData%\Mirror8\settings.json`.
5. **Troca de Padrão & Resiliência:**
   - Trocar o dispositivo padrão pela dropdown do Mirror 8 e também pelo menu de som do Windows → confirmar re-bind automático sem feedback/loop.
   - Confirmar coexistência limpa com **Soundpad** e **OBS Studio**.
   - Testar visual **Liquid Glass Dark** (Acrylic real sem bordas pretas, cantos arredondados, clique na bandeja abre/fecha corretamente, `Esc` e clique fora fecham).
   - Validar encerramento limpo (`Sair` remove ícone da bandeja e não deixa processo em segundo plano).

---

## Catálogo de Pitfalls Conhecidos (Leitura Obrigatória)

| # | Pitfall | Causa Raiz | Solução Obrigatória |
| :--- | :--- | :--- | :--- |
| 1 | **Fundo preto / sem blur no Windows 11** | `AllowsTransparency="True"` no WPF quebra o pipeline DWM Acrylic. | Usar `AllowsTransparency="False"`, `WindowChrome` (`GlassFrameThickness="-1"`), `CompositionTarget.BackgroundColor = Transparent` e `DWMWA_SYSTEMBACKDROP_TYPE = DWMSBT_TRANSIENTWINDOW`. |
| 2 | **Loopback para de entregar buffers no silêncio** | Comportamento intencional do WASAPI quando não há áudio tocando. | `WaitForMultipleObjects` com timeout `50 ms` → `IdleSilence` (`~0% CPU`). Nunca injetar stream silencioso 24/7. |
| 3 | **Crash COM / `RPC_E_CHANGED_MODE`** | Thread WPF é `STA`; workers WASAPI precisam ser `MTA`. | Nunca inicializar/manter loops WASAPI na UI thread; criar threads dedicadas configuradas como `ApartmentState.MTA`. |
| 4 | **Estalos ou atraso crescente após minutos** | Cristais de clock diferentes entre Realtek ALC897 e dongle USB H868. | `LockFreeRingBuffer` isolado por sink + `DriftCompensator` proporcional (`±0.2%` max, deadband `±4 ms`). |
| 5 | **Loop infinito no Volume Sync** | Escrever no volume mestre da fonte dispara callback de volta. | `MasterVolumeMonitor` é **100% somente leitura** na fonte e apenas multiplica `masterScalar * destinationVolume` no software do sink. |
| 6 | **Quebra em update futuro do `IPolicyConfig`** | Interface COM não documentada da Microsoft. | Encapsular em `try/catch (COMException)` com retorno `bool`; manter o espelhamento 100% funcional mesmo se a troca de padrão falhar. |
| 7 | **Engasgos de áudio por Garbage Collector** | Alocações no hot path (`new`, LINQ, boxing, strings, locks). | Pré-alocar buffers na inicialização do worker; usar `Span<float>`, `Volatile`, `Interlocked` e snapshots imutáveis. |
