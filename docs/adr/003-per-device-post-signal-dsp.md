# ADR-003: DSP Pós-Sinal Individual por Dispositivo (Padrão OFF)

- **Status:** Aceito
- **Data:** 2026-12-19
- **Contexto:** `Mirror 8` · Volume Boost, Soft-Limiter e Equalizador Paramétrico de 6 bandas

---

## Contexto

Fones diferentes (ex.: cabo P2 ligado na placa onboard Realtek ALC897 vs. headset USB secundário) têm impedância, sensibilidade e assinatura sonora completamente distintas. O usuário frequentemente precisa dar um reforço de volume em apenas **um** dispositivo (ex.: P2 mais baixo que o wireless) ou aplicar uma curva de equalização específica em um fone sem alterar o outro — e quer custo **zero** quando nenhum efeito está ativado.

## Alternativas Avaliadas

1. **DSP Global único aplicado antes do fan-out:**
   - *Descartada.* Embora economize alguns ciclos de CPU quando múltiplos dispositivos compartilham a mesma curva, não atende ao requisito de ganho/EQ independente por saída física e impediria desligar o processamento em apenas um fone.
2. **Processamento DSP sempre ativo com bandas em `0 dB`:**
   - *Descartada.* Desperdiçaria CPU rodando 6 filtros biquad em todos os destinos mesmo quando o usuário não quer nenhuma coloração de som.

## Decisão

Adotar **DSP Pós-Sinal Individual por Dispositivo**, executado na thread de cada `RenderSinkWorker` imediatamente antes da escrita no `IAudioRenderClient`:

- **Dois módulos independentes por destino:**
  1. **Equalizador Paramétrico de 6 Bandas** (`EqEnabled`, default `false`).
  2. **Volume Boost (`0 dB` a `+18 dB`) + Soft-Limiter anti-clipping** (`BoostEnabled`, default `false`; `SoftLimiterEnabled`, default `true`).
- **Ordem do pipeline:** `Input -> [EQ 6 Bandas se EqEnabled] -> [Boost + Soft-Limiter se BoostEnabled] -> Output`.
- **Bypass puro obrigatório:** quando `EqEnabled == false && BoostEnabled == false`, o método de processamento retorna imediatamente sem executar cálculos de filtro ou `MathF.Tanh`.
- **Persistência por `Device ID` do Windows:** cada perfil é indexado pelo endpoint ID (`{0.0.0.00000000}.{guid}`), sobrevivendo a reinicializações, desconexões temporárias de USB e reconexões em outra porta.

## Consequências

- **Positivas:**
  - Custo real de CPU **0%** para dispositivos com Boost e EQ desligados.
  - Custo insignificante quando ligado (`~0,05%` CPU por destino estéreo a 48 kHz com 6 biquads Direct Form II Transposed em float32).
  - Flexibilidade total: permite, por exemplo, `Boost +6 dB` no `Realtek P2`, curva `Vocal` no `HyperX` e bypass puro em qualquer terceiro dispositivo.
  - Soft-Limiter evita clipping digital abrupto quando o usuário aplica Boost elevado.
- **Limitações / Cuidados:**
  - A atualização de coeficientes de biquad (ao arrastar sliders de frequência/ganho na UI) deve ser feita fora do loop de amostras com suavização ou troca atômica de snapshot, prevenindo cliques audíveis (*zipper noise*).
