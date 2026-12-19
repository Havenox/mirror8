# 01 — Especificação de UI/UX (*Mixer 8 v2* + *Apple Liquid Glass Dark*)

O **Mirror 8** é membro visual da **Família 8**, combinando a paleta **Ultra-Dark Studio** do **Mixer 8 v2** (`mixer8_colors.dart` / `system.css`), a translucidez tátil do **Apple Liquid Glass** (`mockflow-apple-liquid-glass`) e o comportamento nativo de **Tray Flyout do Windows 11**.

---

## 1. Tokens de Design

### Paleta de Cores (WPF `ARGB` / Hex)

| Token | Valor | Origem / Uso |
| :--- | :--- | :--- |
| `GlassBase` | `#BF0D0D0D` | Fundo principal da casca (75% opaco sobre o DWM Acrylic blur). |
| `GlassSurface` | `#99181818` | Cards de Fonte, Destino, Boost e EQ. |
| `GlassSurfaceHover` | `#B8242424` | Hover de cards, botões e linhas interativas. |
| `GlassSurfacePressed` | `#CC282828` | Estado pressionado. |
| `GlassEdgeSpecular` | `#24FFFFFF` | Borda fina interna de `1px` (efeito placa de vidro). |
| `GlassEdgeTopHighlight` | `#33FFFFFF` | Linha especular sutil no topo da janela/cards. |
| `GlassEdgeActive` | `#401ED760` | Borda de card com espelhamento ativo. |
| `AccentPrimary` | `#FF1ED760` | Verde Mixer 8 — switches ON, curva EQ, dot "Espelhando". |
| `AccentSecondary` | `#FF1DB954` | Gradiente/glow suave de seleção ativa. |
| `AccentBoost` | `#FFFBBF24` | Amber — indicador e trilha do Volume Boost ativo. |
| `DangerRed` | `#FFEF4444` | Mute, erro de endpoint, botão "Sair", reset destrutivo. |
| `TextPrimary` | `#FFFFFFFF` | Títulos, nomes de dispositivos, valores principais. |
| `TextSecondary` | `#FFB3B3B3` | Subtítulos, labels técnicas, rodapé. |
| `TextMuted` | `#FF7A7A7A` | Estado idle / desabilitado. |

### Tipografia
- **UI Principal:** `Segoe UI Variable Display, Segoe UI Variable Text, Inter, Segoe UI`
- **Valores Técnicos (`Hz`, `dB`, `%`, `ms`):** `JetBrains Mono, Cascadia Mono, Consolas` (com `FontVariants="Tabular"` para evitar pulo visual ao arrastar sliders).

### Geometria e Movimento
- **Dimensão do Flyout:** `392 px` de largura × altura dinâmica entre `360 px` e `560 px` (scroll interno limpo se houver muitos dispositivos).
- **Raios de canto:**
  - Casca externa: recorte único nativo do DWM (`DWMWCP_ROUND`). A película WPF ocupa toda a janela.
  - Cards principais: `14 px` (borda `1px`).
  - Botões / pills / inputs: `10 px`–`12 px`.
  - Switches: cápsula completa (`999 px`).
- **Micro-animações:** `160 ms` `CubicEase` (`EaseOut`) em hover/toggle/navegação inline; feedback de clique `scale 0.975`; abertura do Flyout com fade + slide-up (`+12 px → 0 px`).

---

## 2. Receita Técnica Win32/WPF para **DWM Acrylic Real** no Windows 11

> **⚠️ PITFALL CRÍTICO:** definir `AllowsTransparency="True"` no WPF **destrói** o efeito DWM Acrylic no Windows 11 e cria artefatos ou fundo preto sólido. Siga **exatamente** a receita abaixo.

1. **No XAML da `FlyoutWindow`:**
   - `WindowStyle="None"`
   - `ResizeMode="NoResize"`
   - `AllowsTransparency="False"`
   - `Background="Transparent"`
   - `ShowInTaskbar="False"`
   - `Topmost="True"`
   - `WindowChrome.WindowChrome` com `GlassFrameThickness="-1"`, `CaptionHeight="0"`, `CornerRadius="0"` (os cantos são arredondados pelo DWM).
2. **No `OnSourceInitialized` (`DwmAcrylicHelper.cs`):**
   - `HwndSource.FromHwnd(hwnd)!.CompositionTarget!.BackgroundColor = Colors.Transparent;`
   - `DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE /* 20 */, ref one, sizeof(int));`
   - `DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE /* 33 */, ref dwmwcpRound /* 2 */, sizeof(int));`
   - `DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE /* 38 */, ref dwmsbtTransientWindow /* 3 */, sizeof(int));`
   *(Nota: `DWMSBT_TRANSIENTWINDOW = 3` é o Acrylic real translúcido do Windows 11; fallback automático para `GlassBase` opaco `#F00D0D0D` em builds antigos.)*
3. **Película de vidro sobre o Acrylic:**
   - A película fixa usa gradiente vertical (`#C8121212` topo → `#B80D0D0D` base) até as extremidades. O DWM desenha o contorno externo. Apenas o conteúdo recebe a animação de abertura.

---

## 3. Comportamento de Tray Flyout (Área de Notificação)

- **Ícone na Bandeja:** ícone vetorial monocromático/verde minimalista (duplo aro/onda representando "Mirror" + "8").
  - **Clique esquerdo:** alterna abrir/fechar o Flyout.
  - **Clique direito:** menu rápido nativo (`Abrir Mirror 8`, `Desativar todos os espelhos`, `Sair`).
- **Posicionamento DPI-Aware:**
  - Obter `SystemParameters.WorkArea` do monitor onde o cursor/barra de tarefas está (ou `MonitorFromPoint` + `GetMonitorInfoW` via Win32 para multi-monitor correto).
  - Ancorar no canto inferior direito com **`12 px` de margem** (respeitando a escala DPI via `VisualTreeHelper.GetDpi`).
- **Auto-Hide Inteligente (Light Dismiss):**
  - Ao perder foco (`Deactivated`), ocultar o Flyout.
  - Guardar timestamp `_lastDeactivatedUtc` para um **debounce de `180 ms`**: se o clique no ícone da bandeja disparar `Deactivated` seguido de `Click`, o clique **não reabre** imediatamente o Flyout (toggle natural igual ao menu de som do Windows).
- **Tecla `Esc`:** fecha o Flyout (ou volta da sub-tela de DSP para a tela principal se estiver no DSP).

---

## 4. Wireframes e Fluxo de Navegação Inline

Toda a experiência ocorre dentro da mesma janelinha — sem abrir janelas secundárias.

### 4.1 Tela Principal — `Saídas` (`OutputsView`)

```text
┌──────────────────────────────────────────────┐
│  ◈ MIRROR 8         ● Espelhando · 1    [⚙]  │  ← Header fixo (48 px)
├──────────────────────────────────────────────┤
│  FONTE (PADRÃO DO WINDOWS)            0 ms   │
│  ┌────────────────────────────────────────┐  │
│  │ 🎧 Fones de ouvido (H868 Wireless)  ▾  │  │  ← Troca padrão do Windows
│  └────────────────────────────────────────┘  │     em 1 clique (IPolicyConfig)
│                                              │
│  ESPELHAR PARA (1 ativo)                     │
│  ┌────────────────────────────────────────┐  │
│  │ 🎧 Realtek HD Audio 2nd output   [══●] │  │  ← Card ativo (borda verde sutil)
│  │ ────────●────────────  100%  [🔗] [DSP]│  │     Dots no [DSP]: ● amber (Boost)
│  └────────────────────────────────────────┘  │                    ● verde (EQ)
│  ┌────────────────────────────────────────┐  │
│  │ 🎧 Headset USB #2                [●══] │  │  ← Card desligado (opacidade 0.72)
│  │ ─────────●───────────   80%  [🔗] [DSP]│  │
│  └────────────────────────────────────────┘  │
├──────────────────────────────────────────────┤
│  ● Loopback ativo · 48 kHz · Zero-Driver     │  ← Rodapé discreto (status real)
└──────────────────────────────────────────────┘
```

- Quando em silêncio: dot cinza/verde fosco com texto `Em espera (silêncio) · ~0% CPU`.
- Se o dispositivo padrão mudar para um item que estava na lista de espelhos, o Mirror 8 promove-o ao card de Fonte e remove-o da lista de espelhos automaticamente.

### 4.2 Sub-tela Inline — `DSP do Dispositivo` (`DeviceDspView`)

Abre com transição slide horizontal suave ao clicar no botão **`[DSP]`** de qualquer destino:

```text
┌──────────────────────────────────────────────┐
│  ← Realtek HD Audio 2nd output               │  ← Voltar p/ Saídas
├──────────────────────────────────────────────┤
│  VOLUME BOOST                         [●══]  │  ← OFF por padrão (bypass puro)
│  ──────●──────────────  +6.0 dB   (amber)    │  ← 0.0 dB a +18.0 dB
│  Soft-Limiter anti-clipping           [══●]  │  ← ON por padrão c/ Boost
├──────────────────────────────────────────────┤
│  EQUALIZADOR 6 BANDAS                 [══●]  │  ← OFF por padrão (bypass puro)
│  ┌────────────────────────────────────────┐  │
│  │  +12 ╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌  │  │  ← Curva vetorial em tempo real
│  │    0 ────────╭───╮──────────────────── │  │     escala log 20 Hz – 20 kHz
│  │  -12 ╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌╌  │  │     cor #1ED760 + preench. transl.
│  └────────────────────────────────────────┘  │
│   │     │     │     │     │     │            │
│   ●     ●     │     ●     │     ●            │  ← 6 sliders verticais
│   │     │     ●     │     ●     │            │     (-12 dB a +12 dB)
│  +4.0  +2.0   0.0  +1.5   0.0  +2.0          │
│  [60] [230] [910] [3.6k][8.0k][14k] Hz       │  ← Clique para editar freq (20–20000)
│                                              │
│  [Flat] [Bass] [Vocal] [Agudos]    [Reset]   │  ← Presets rápidos
└──────────────────────────────────────────────┘
```

- **Edição de frequência:** clicar na pill de frequência (ex.: `[230]`) abre campo inline compacto onde o usuário digita `20` a `20000` (aceita sufixo `k`, ex.: `3.5k` → `3500 Hz`), confirma com `Enter` e recalcula instantaneamente o biquad e a curva.

- **Arraste no gráfico:** cada ponto representa o ganho individual da banda no eixo vertical e a frequência em escala logarítmica no horizontal. A curva representa a resposta combinada. O arraste mantém espaço para selecionar os pontos vizinhos. A edição por texto permite aproximá-los até 1 Hz, respeitando a ordem.

### 4.3 Popover de Configurações (`[⚙]`)

- Toggle **`Iniciar com o Windows`** (grava/remove exclusivamente `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Mirror8`).
- Ação **`Recarregar dispositivos`** (re-enumera endpoints e tenta reconectar sinks).
- Toggle **`Seguir dispositivo padrão do Windows`** (ON por padrão).
- Rodapé: `Mirror 8 · v0.1.0` + botão **`Sair`** (`DangerRed`).
