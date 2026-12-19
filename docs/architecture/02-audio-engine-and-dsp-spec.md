# 02 — Especificação do Motor de Áudio (WASAPI) e DSP

Este documento reúne todos os contratos de baixo nível (GUIDs COM, inicialização WASAPI, Smart Idle, Ring Buffer com compensação de Clock Drift, Sync de Volume Mestre e matemática DSP exata) para implementação fiel e sem ambiguidade.

---

## 1. Interfaces COM Win32 e GUIDs Exatos

> **Atenção:** em interop COM manual via `[ComImport]` / `[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]`, a **ordem dos métodos na interface C# deve espelhar exatamente a vtable nativa** dos headers do Windows SDK (`mmdeviceapi.h`, `audioclient.h`, `endpointvolume.h`). Use `[PreserveSig]` nos métodos de hot path para checar `HRESULT` sem lançar exceções custosas.

| Tipo / Interface | GUID | Header / Origem | Uso no Mirror 8 |
| :--- | :--- | :--- | :--- |
| `MMDeviceEnumerator` (CLSID) | `BCDE0395-E52F-467C-8E3D-C4579291692E` | `mmdeviceapi.h` | Instanciação do enumerador de dispositivos. |
| `IMMDeviceEnumerator` | `A95664D2-9614-4F35-A746-DE8DB63617E6` | `mmdeviceapi.h` | Enumerar endpoints, obter padrão, registrar `IMMNotificationClient`. |
| `IMMDevice` | `D666063F-1587-4E43-81F1-B948E807363F` | `mmdeviceapi.h` | `Activate`, `OpenPropertyStore`, `GetId`, `GetState`. |
| `IMMDeviceCollection` | `0BD7A1BE-7A1A-44DB-8397-CC5392387B5E` | `mmdeviceapi.h` | `GetCount`, `Item`. |
| `IPropertyStore` | `886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99` | `propsys.h` | Ler `PKEY_Device_FriendlyName`. |
| `IMMNotificationClient` | `7991EEC9-7E89-4D85-8390-6C703CEC60C0` | `mmdeviceapi.h` | Hot-plug, mudança de estado e troca de padrão. |
| `IAudioClient` | `1CB9AD4C-DBFA-4C32-B178-C2F568A703B2` | `audioclient.h` | Inicialização de streams de captura/renderização. |
| `IAudioCaptureClient` | `C8ADBD64-E71E-48A0-A4DE-185C395CD317` | `audioclient.h` | `GetBuffer`, `ReleaseBuffer`, `GetNextPacketSize`. |
| `IAudioRenderClient` | `F294ACFC-3146-4483-A7BF-ADDCA7C260E2` | `audioclient.h` | `GetBuffer`, `ReleaseBuffer`. |
| `IAudioEndpointVolume` | `5CDF2C82-841E-4546-9722-0CF74078229A` | `endpointvolume.h` | Volume/mute mestre e registro de callback. |
| `IAudioEndpointVolumeCallback` | `657804FA-D6AD-4496-8A60-352752AF4F89` | `endpointvolume.h` | Notificação em tempo real de teclas de volume/mute. |
| `PolicyConfigClient` (CLSID) | `870AF99C-171D-4F9E-AF0D-E63DF40C2BC9` | Indocumentado (estável Win7–11) | Trocar o dispositivo padrão do Windows (`SetDefaultEndpoint`). |
| `IPolicyConfig` (IID Win10/11) | `F8679F50-850A-41CF-9C72-430F290290C8` | Indocumentado (estável Win7–11) | Método `SetDefaultEndpoint(pwstrDeviceId, eRole)` para `eConsole`, `eMultimedia`, `eCommunications`. |

> **Nota sobre `PKEY_Device_FriendlyName`:** `{A45C254E-DF1C-4EFD-8020-67D146A850E0}`, `pid = 14`.
> **Nota de fallback em `IPolicyConfig`:** encapsular `PolicyConfigClient` com `try/catch (COMException)` e retorno booleano explícito; se algum update futuro do Windows alterar o IID, a UI exibe aviso discreto sem crashar o app nem afetar o espelhamento.
> **Nota de `HRESULT` críticos:**
> - `AUDCLNT_E_DEVICE_INVALIDATED = 0x88890004`
> - `AUDCLNT_E_RESOURCES_INVALIDATED = 0x88890026`
> - `AUDCLNT_E_BUFFER_EMPTY = 0x88890001`
> - `AUDCLNT_BUFFERFLAGS_SILENT = 0x2`
> - `AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY = 0x1`

---

## 2. Inicialização WASAPI (Shared Mode, Event-Driven)

### Formato Interno Canônico
- **Sample Format:** `IEEE_FLOAT` (32-bit float interleaved)
- **Canais:** `2` (Estéreo; se a fonte tiver mais canais, realizar downmix seguro ou usar `mixFormat` estéreo via autoconvert)
- **Sample Rate:** obtido dinamicamente do `GetMixFormat()` da fonte (tipicamente `48000 Hz`, suportando `44100 Hz` / `96000 Hz` sem hardcode).
- **Período / Buffer:** `10 ms` (`100_000` unidades de 100 ns) em *shared mode*. Buffer duration solicitado: `200_000` (20 ms) ou `300_000` (30 ms) para margem segura contra jitter.

### Stream de Captura (Loopback)
- Flags: `AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK`
- Se o `mixFormat` da fonte não for float32 estéreo, adicionar `AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY` passando um `WAVEFORMATEXTENSIBLE` float32 estéreo.
- Associar um auto-reset event (`CreateEventW`) via `SetEventHandle`.

### Stream de Renderização (por Destino)
- Flags: `AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY`
- Passar `WAVEFORMATEXTENSIBLE` float32 estéreo na **mesma taxa da fonte** — assim o próprio motor SRC de alta qualidade do Windows faz conversão de taxa/bit-depth se o destino estiver em `44.1 kHz` ou `16-bit`, simplificando o hot path do Mirror 8.
- Associar um auto-reset event (`CreateEventW`) via `SetEventHandle`.

---

## 3. Loopback Silence Stall & Smart Idle

**Fato técnico do Windows:** no modo `WASAPI Loopback`, quando nenhum aplicativo está produzindo áudio no endpoint de captura, o Windows **para de sinalizar o event handle** (`IAudioCaptureClient`) — não há callbacks constantes de zeros.

- **O que NÃO fazer:** jamais criar um `IAudioRenderClient` auxiliar injetando silêncio 24/7 na fonte só para forçar callbacks. Isso impede o driver de entrar em economia de energia e desperdiça CPU continuamente.
- **Solução adotada (Smart Idle Real):**
  1. A `CaptureThread` aguarda `[stopEvent, captureReadyEvent]` via `WaitForMultipleObjects` com timeout de **`50 ms`**.
  2. Se retornar `WAIT_OBJECT_0` (`stopEvent`): encerra imediatamente.
  3. Se retornar `WAIT_TIMEOUT` ou todos os pacotes vierem com `AUDCLNT_BUFFERFLAGS_SILENT`:
     - Incrementa contador de silêncio. Após **`150 ms`** contínuos sem áudio audível, marca `EngineState = IdleSilence` e sinaliza aos sinks para entrarem em repouso (liberando zeros silenciosamente ou pausando `IAudioClient::Stop()` com limpeza de buffer).
     - Enquanto em repouso, a thread volta a esperar o evento do kernel com consumo de **`~0,00%` CPU**.
  4. Assim que qualquer app voltar a tocar som, o kernel dispara `captureReadyEvent`, `CaptureThread` marca `EngineState = Mirroring` e acorda os sinks instantaneamente (< 1 período de 10 ms).

---

## 4. Ring Buffer Lock-Free SPSC e Compensação de Clock Drift

Cada destino (`RenderSinkWorker`) possui sua própria instância de **`LockFreeRingBuffer`** (Single-Producer = `CaptureWorker`, Single-Consumer = `RenderSinkWorker`):

- **Capacidade:** potência de 2 em **samples** (ex.: `16384` floats ≈ `8192` frames estéreo ≈ `170 ms` a 48 kHz). Máscara bit-a-bit `index & (capacity - 1)` sem divisão inteira.
- **Sincronização:** índices `writeIndex` e `readIndex` de 64-bit (`long`) lidos/escritos com `Volatile.Read` / `Volatile.Write` — **zero locks**, **zero alocações**.
- **Comportamento de borda:**
  - *Overrun* (buffer cheio porque o sink ficou atrasado): descarta os frames mais antigos avançando `readIndex` até o nível alvo (sem travar a captura nem afetar os outros sinks).
  - *Underrun* (buffer vazio): preenche os frames faltantes com `0.0f` e aplica rampa curta (fade-in de `32` samples) no retorno para eliminar cliques.

### Compensação de Clock Drift (`DriftCompensator`)
Dois codecs físicos (ex.: Realtek ALC897 vs. dongle USB H868) nunca compartilham o mesmo cristal de clock. Mesmo ambos configurados a `48000 Hz`, um pode operar em `48002.1 Hz` e o outro em `47998.8 Hz`.

- **Nível alvo (`targetFrames`):** `30 ms` (`sampleRate * 0.030`, ex.: `1440` frames a 48 kHz).
- **Banda morta (`deadbandFrames`):** `±4 ms` (`±192` frames) onde a razão fica exatamente em `1.0` (sem reamostragem alguma!).
- **Controle proporcional suave:**
  $$\text{error} = \text{bufferedFrames} - \text{targetFrames}$$
  $$\text{ratio} = \text{clamp}\left(1.0 + k_p \cdot \text{error},\ 0.998,\ 1.002\right)$$
  - Se o buffer está enchendo (`error > 0`, fonte mais rápida): `ratio > 1.0` (até `+0.2%`, avança levemente mais rápido no consumidor).
  - Se o buffer está esvaziando (`error < 0`, destino mais rápido): `ratio < 1.0` (até `-0.2%`, avança levemente mais devagar).
  - Variação máxima de `±0.2%` equivale a ~`3.5 cents` musicais — **completamente imperceptível** ao ouvido humano.
- **Resampler:** interpolação linear fracionária com acumulador de fase (`double frac`), mantendo os últimos frames para continuidade entre blocos (`zero-alloc`).

---

## 5. Sincronização de Volume Mestre (`MasterVolumeMonitor`)

No Windows, o `WASAPI Loopback` captura o sinal **antes** do atenuador mestre de hardware do endpoint. Para que as teclas de volume do teclado continuem controlando os fones espelhados:

- Registrar `IAudioEndpointVolumeCallback` no endpoint **Fonte** atual.
- Manter em memória `Volatile` os valores `masterScalar` (`[0.0, 1.0]`) e `masterMuted` (`bool`).
- Na thread de cada destino:
  - Se `syncMasterVolume == true`:
    - `effectiveGain = masterMuted ? 0.0f : masterScalar * destinationVolume`
  - Se `syncMasterVolume == false`:
    - `effectiveGain = destinationVolume`
- **Anti-feedback / Anti-loop:** o Mirror 8 **nunca** escreve de volta no `IAudioEndpointVolume` da fonte; ele apenas lê e notifica a UI/sinks, eliminando qualquer risco de loop de feedback.
- O ganho é aplicado **com suavização exponencial por amostra** (ou rampa linear no bloco de 10 ms) para evitar estalos ao girar a rodinha de volume rapidamente.

---

## 6. Matemática do Motor DSP Pós-Sinal (`Mirror8.Core.Dsp`)

### Ordem Obrigatória por Destino
```text
Frames Estéreo (float32)
   │
   ├──► [Bypass total?] se (!EqEnabled && !BoostEnabled) → apenas aplica effectiveGain e retorna!
   │
   ├──► 1. SixBandEqualizer  (se EqEnabled == true)
   │
   ├──► 2. VolumeBooster + SoftLimiter  (se BoostEnabled == true)
   │
   └──► Saída Estéreo (float32) com effectiveGain aplicado
```

> **Nota sobre posição do `effectiveGain`:** aplicar o `effectiveGain` **após** o Boost/Limiter (ou mantendo o Boost antes do atenuador de volume do usuário) garante que diminuir o volume do fone não altere a atuação do Soft-Limiter nem cause estouro quando o volume está em 100%.

### 6.1 Equalizador Paramétrico de 6 Bandas (RBJ Peaking EQ Biquad)

- **Defaults das 6 bandas:**
  1. `60 Hz` · `0.0 dB` · `Q = 1.0` (Sub-graves)
  2. `230 Hz` · `0.0 dB` · `Q = 1.0` (Graves / corpo)
  3. `910 Hz` · `0.0 dB` · `Q = 1.0` (Médios)
  4. `3600 Hz` · `0.0 dB` · `Q = 1.0` (Médios-agudos / clareza)
  5. `8000 Hz` · `0.0 dB` · `Q = 1.0` (Presença / brilho)
  6. `14000 Hz` · `0.0 dB` · `Q = 1.0` (Ar / agudos)
- **Clamps:** `frequencyHz` ∈ `[20, min(20000, 0.45 * sampleRate)]`, `gainDb` ∈ `[-12, +12]`, `qFactor` ∈ `[0.3, 10.0]`.
- **Otimização de bypass por banda:** se `|gainDb| < 0.01`, a banda é pulada (não executa o biquad).

**Cálculo dos coeficientes (Peaking EQ — Robert Bristow-Johnson):**
$$A = 10^{\text{gainDb} / 40}, \qquad \omega_0 = \frac{2\pi f_0}{f_s}, \qquad \alpha = \frac{\sin(\omega_0)}{2Q}$$
$$b_0 = 1 + \alpha A, \qquad b_1 = -2\cos(\omega_0), \qquad b_2 = 1 - \alpha A$$
$$a_0 = 1 + \frac{\alpha}{A}, \qquad a_1 = -2\cos(\omega_0), \qquad a_2 = 1 - \frac{\alpha}{A}$$
Normalizar dividindo todos por $a_0$:
$$\hat{b}_0 = \frac{b_0}{a_0},\ \hat{b}_1 = \frac{b_1}{a_0},\ \hat{b}_2 = \frac{b_2}{a_0},\ \hat{a}_1 = \frac{a_1}{a_0},\ \hat{a}_2 = \frac{a_2}{a_0}$$

**Equação de diferença — Direct Form II Transposed (estável em float32):**
$$y[n] = \hat{b}_0 x[n] + z_1$$
$$z_1 = \hat{b}_1 x[n] - \hat{a}_1 y[n] + z_2$$
$$z_2 = \hat{b}_2 x[n] - \hat{a}_2 y[n]$$

*(Cada banda mantém estados `z1L, z2L` e `z1R, z2R` separados para os canais esquerdo e direito.)*

**Resposta em magnitude para plotagem da curva na UI (em dB):**
Para qualquer frequência $f \in [20, 20000]$ e $\omega = 2\pi f / f_s$:
$$|H_i(e^{j\omega})|^2 = \frac{(\hat{b}_0 + \hat{b}_1\cos\omega + \hat{b}_2\cos 2\omega)^2 + (\hat{b}_1\sin\omega + \hat{b}_2\sin 2\omega)^2}{(1 + \hat{a}_1\cos\omega + \hat{a}_2\cos 2\omega)^2 + (\hat{a}_1\sin\omega + \hat{a}_2\sin 2\omega)^2}$$
$$\text{TotalDb}(f) = \sum_{i=1}^{6} 10 \log_{10}\!\left(\max(|H_i(e^{j\omega})|^2,\ 10^{-12})\right)$$

**Presets embutidos (`EqPresets`):**
- `Flat`: todas as bandas em `0.0 dB`
- `Bass`: `[+5.0, +3.5, 0.0, 0.0, +1.0, +1.0]`
- `Vocal`: `[-1.5, -1.0, +2.5, +4.0, +2.0, 0.0]`
- `Agudos`: `[0.0, 0.0, 0.0, +2.0, +3.5, +4.5]`

### 6.2 Volume Boost + Soft-Limiter Anti-Clipping

- **Ganho linear do Boost:**
  $$g_{\text{boost}} = 10^{\text{boostDb} / 20} \qquad (\text{boostDb} \in [0, 18]\text{ dB})$$
- **Soft-Limiter (`SoftLimiter`, ativo por padrão quando `BoostEnabled == true`):**
  - Limiar linear (*threshold*): `T = 0.841395f` (`-1.5 dBFS`).
  - Teto (*ceiling*): `C = 0.988553f` (`-0.1 dBFS`).
  - Margem de joelho suave: `W = C - T`.
  - Função contínua e simétrica:
    - Se `|x| <= T`: retorna `x` intacto (zero distorção em níveis normais!).
    - Se `|x| > T`:
      $$y = \text{sign}(x) \cdot \left(T + W \cdot \tanh\!\left(\frac{|x| - T}{W}\right)\right)$$
  - Se `SoftLimiterEnabled == false`, faz apenas clamp rígido `[-1.0f, +1.0f]` para proteger o buffer WASAPI.
- **Guarda de segurança obrigatória (anti-NaN / anti-Infinity):**
  - Antes de escrever no `IAudioRenderClient`, se `!float.IsFinite(x)`, substituir por `0.0f` e resetar os estados do biquad afetado.
