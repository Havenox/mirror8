# ADR-002: Stack Desktop em .NET 10 + WPF + DWM Acrylic Nativo

- **Status:** Aceito
- **Data:** 2026-12-19
- **Contexto:** `Mirror 8` · Aplicação residente na Área de Notificação (System Tray) do Windows 11

---

## Contexto

O **Mirror 8** é um utilitário residente em segundo plano que precisa:
1. Permanecer rodando o dia inteiro com consumo mínimo de CPU e memória RAM.
2. Abrir instantaneamente ao clicar no ícone da Área de Notificação, apresentando uma janelinha flutuante (*Tray Flyout*) com estética **Windows 11 + Apple Liquid Glass Dark** inspirada no **Mixer 8 v2**.
3. Conversar diretamente com APIs Win32/COM de baixo nível (`WASAPI`, `IMMDeviceEnumerator`, `IAudioEndpointVolume`, `IPolicyConfig`, `DwmSetWindowAttribute`).
4. Ser rápido de desenvolver, testar e manter dentro do ecossistema da **Família 8**, aproveitando o SDK já instalado no `Havenox-PC`.

## Alternativas Avaliadas

1. **Electron / React:**
   - *Descartada.* Consumo excessivo de RAM (`180–300 MB+`) para um utilitário de bandeja, boot lento, e exige addon nativo C++/N-API para WASAPI/COM.
2. **Tauri / WebView2:**
   - *Descartada.* Ainda carrega processo Chromium WebView2 (`~60–120 MB RAM`) e toolchain Rust não está instalada no host atualmente.
3. **WinUI 3 (Windows App SDK):**
   - *Descartada por ora.* Overhead maior de empacotamento/MSIX, suporte historicamente verboso para janelas *Tray Flyout* transparentes/light-dismiss e fricção extra com ícones na Área de Notificação comparado ao WPF.
4. **C++20 / Win32 puro + Direct2D:**
   - *Descartada.* Máxima eficiência, porém tempo de desenvolvimento e manutenção da UI (curva EQ vetorial, cards translúcidos, sliders estilo pill, animações suaves) seria desproporcionalmente alto em relação ao ganho marginal frente ao .NET 10 zero-alloc.

## Decisão

Adotar **C# / .NET 10 (`net10.0` / `net10.0-windows`) + WPF + interop Win32/COM direto**:

- **Motor de áudio e DSP** em C# com `Span<float>`, buffers pré-alocados e zero alocações no hot path.
- **Interface Tray Flyout** em WPF puro com composição nativa **DWM Acrylic do Windows 11** (`DWMWA_SYSTEMBACKDROP_TYPE = 38` → `DWMSBT_TRANSIENTWINDOW = 3`) e cantos arredondados nativos (`DWMWCP_ROUND = 2`).
- **Testes automatizados** em `xUnit` sobre `Mirror8.Core` (independente do Windows/UI).

## Consequências

- **Positivas:**
  - `.NET 10 SDK (10.0.302)` e Windows SDK `10.0.26100.0` já instalados no `Havenox-PC`.
  - Consumo típico estimado de **`~25–35 MB` de RAM** e abertura instantânea da bandeja.
  - Alinhamento total com o padrão de engenharia .NET 10 da Família 8.
  - Interop COM/WASAPI direto com tipagem forte e sem dependências pesadas de terceiros.
- **Atenção técnica obrigatória:**
  - No WPF, `AllowsTransparency="True"` desabilita o DWM Acrylic do Windows 11. A janela principal do Flyout **deve** usar `AllowsTransparency="False"`, `WindowChrome` (`GlassFrameThickness="-1"`) e `HwndSource.CompositionTarget.BackgroundColor = Colors.Transparent`.
  - Como o Windows pode acionar Garbage Collection, é **obrigatório** manter zero alocações dentro das threads de áudio em tempo real (captura/ring buffer/DSP/render).
