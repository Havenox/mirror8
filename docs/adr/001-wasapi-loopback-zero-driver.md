# ADR-001: Espelhamento via WASAPI Loopback Nativo (Zero-Driver)

- **Status:** Aceito
- **Data:** 2026-12-19
- **Contexto:** `Mirror 8` · Subsistema de áudio no Windows 11 Pro (Build 26300)

---

## Contexto

No Windows, o motor de áudio (`Audiosrv` / `AudioDg.exe`) permite apenas **um único dispositivo padrão (`eConsole`)** ativo por vez. Quando o usuário alterna entre um headset wireless (dongle USB `H868`, sempre `ACTIVE`) e o cabo P2 conectado ao painel frontal (`Realtek HD Audio 2nd output`, também sempre `ACTIVE` porque o cabo permanece plugado no gabinete), precisa mudar manualmente o dispositivo padrão do Windows — causando pausas, perda de áudio em jogos ou travamento de sessões em aplicativos sensíveis ao evento `OnDefaultDeviceChanged`.

Além disso, o host executa **Soundpad** (que usa APO no pipeline de áudio do Windows), **OBS Studio**, **FL Studio ASIO** e jogos com anti-cheat.

## Alternativas Avaliadas

1. **100% Nativo (`Mixagem Estéreo` + *"Escutar o dispositivo"*):**
   - *Descartada.* Latência elevada (`60–150 ms`), sujeita a falhas de sincronia e o *Stereo Mix* da Realtek frequentemente não captura corretamente o endpoint `2nd output` independente.
2. **Driver Virtual de Kernel obrigatório (VoiceMeeter / VB-Cable / Sonar / driver próprio):**
   - *Descartada como requisito obrigatório.* Drivers proprietários adicionam consumo de CPU (`~1–3%`), exigem privilégios elevados para instalação, podem conflitar com Soundpad/sleep/updates do Windows e criam dependência externa pesada (ou custo de assinatura EV de kernel driver).
3. **Injeção de APO no Registro do Windows (estilo Equalizer APO):**
   - *Descartada.* Altera chaves de registro de driver (`FxProperties`), exige reinício do `Audiosrv`, não faz fan-out para múltiplos endpoints físicos de forma simples e pode disputar slot com o **Soundpad**.
4. **Auto-Switch puro via `IPolicyConfig` (detectar Jack e trocar padrão):**
   - *Descartada.* Não atende o requisito: o cabo P2 nunca sai do gabinete (logo o sensor de jack nunca dispara) e trocar o dispositivo padrão dispara `OnDefaultDeviceChanged`, pausando/quebrando aplicativos sensíveis.

## Decisão

Adotar **WASAPI Loopback nativo em user-mode (Zero-Driver)** como arquitetura central do **Mirror 8**:

- O dispositivo padrão do Windows permanece estável (`0 ms` de latência adicional na fonte, zero pausas em mídia/jogos).
- O Mirror 8 abre um stream de captura `AUDCLNT_STREAMFLAGS_LOOPBACK` sobre a fonte selecionada (padrão do Windows por default) e faz fan-out em paralelo para `0, 1, 2... N` endpoints de renderização via `IAudioRenderClient` em *event-driven shared mode* (`10 ms`).
- A arquitetura permanece **naturalmente compatível com Fonte Virtual opcional**: se o usuário algum dia instalar um cabo virtual (ex.: VB-Cable) e defini-lo como dispositivo padrão do Windows, poderá selecioná-lo como fonte e espelhar para todos os fones físicos (incluindo o H868) **sem nenhuma mudança de código**.

## Consequências

- **Positivas:**
  - Zero instalação de driver de kernel e zero alterações em registro de áudio.
  - Zero conflito com Soundpad, OBS Studio, ASIO ou anti-cheats.
  - `0 ms` de latência extra no dispositivo padrão (wireless) e apenas `~10–20 ms` nos destinos espelhados.
  - CPU próxima de `0,00%` em silêncio (via Smart Idle).
  - Descoberta instantânea e hot-plug automático de qualquer endpoint.
- **Limitações conhecidas (trade-off consciente):**
  - No modo Zero-Driver direto sobre a fonte física (ex.: H868), o áudio entregue à fonte vem direto do mixer do Windows — portanto o **Boost** e o **EQ de 6 bandas** do Mirror 8 atuam **nos destinos espelhados** (P2, HyperX, etc.), não no áudio direto do dispositivo padrão. Caso se deseje DSP também na fonte principal, usa-se o modo opcional com cabo virtual como fonte.
  - Dois codecs físicos (ex.: Realtek ALC897 e dongle USB H868) têm cristais de clock independentes, exigindo compensação de **Clock Drift** (resolvida na especificação via ring buffer adaptativo `±0,2%`).
