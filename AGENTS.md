# AGENTS.md — Diretrizes Operacionais (`Mirror 8`)

Este arquivo define o contrato obrigatório para qualquer agente de IA ou engenheiro atuando no repositório **`G:\DEV\Mirror8`**.

---

## 1. Protocolo de Leitura Obrigatória (Contexto Vazio)

Antes de criar, editar ou sugerir qualquer alteração de código, leia os documentos abaixo **exatamente nesta ordem**:

1. [docs/00-save-state.md](docs/00-save-state.md) — fase atual, snapshot do hardware de teste (`Havenox-PC`) e próximo passo exato.
2. [docs/plans/01-implementation-plan.md](docs/plans/01-implementation-plan.md) — roteiro das Fases 1 a 4, critérios de aceite e pitfalls conhecidos.
3. [docs/architecture/01-system-architecture.md](docs/architecture/01-system-architecture.md) — grafo de projetos, threading, resiliência e schema `settings.json`.
4. [docs/architecture/02-audio-engine-and-dsp-spec.md](docs/architecture/02-audio-engine-and-dsp-spec.md) — GUIDs COM, WASAPI Loopback, Smart Idle, Ring Buffer/Drift e fórmulas DSP.
5. [docs/design/01-ui-ux-liquid-glass-spec.md](docs/design/01-ui-ux-liquid-glass-spec.md) — tokens Mixer 8 v2 + Liquid Glass Dark, DWM Acrylic Win32 e wireframes do Tray Flyout.
6. ADRs em `docs/adr/` (`001`, `002`, `003`) — justificativa do *"por quê"* por trás das decisões travadas.

> **Regra:** não re-abra decisões já consolidadas nos ADRs sem justificativa técnica comprovada e aprovação explícita do usuário.

---

## 2. Regras Inegociáveis de Arquitetura (.NET 10 / Família 8)

- **Grafo estrito de 4 projetos** sob `Mirror8.sln`:
  - `src/Mirror8.Core` (`net10.0`) — modelos, DSP puro, Ring Buffer, contratos e persistência JSON. Zero dependências de Windows/COM/WPF.
  - `src/Mirror8.Audio` (`net10.0-windows`) — interop COM Win32/WASAPI, `AudioEngine`, `CaptureWorker`, `RenderSinkWorker`, `DeviceWatcher`, `PolicyConfig`, `VolumeSync`. Referencia apenas `Mirror8.Core`.
  - `src/Mirror8.App` (`net10.0-windows`, `UseWPF=true`) — Tray Icon, janela Flyout DWM Acrylic, ViewModels, Views e Startup. Referencia `Mirror8.Core` e `Mirror8.Audio`.
  - `tests/Mirror8.Core.Tests` (`net10.0`) — testes xUnit sobre código real de produção. Referencia `Mirror8.Core`.
- **Zero God Files:** cada arquivo C# deve ter responsabilidade única e coesa (meta `≤ 300–400` linhas). Não misture P/Invoke COM, loop de captura e renderização no mesmo arquivo.
- **Padrões de código obrigatórios (herdados de `Directory.Build.props` e `.editorconfig`):**
  - `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`.
  - Namespaces *file-scoped* (`namespace Mirror8.Core.Dsp;`).
  - Nomenclatura C# em `PascalCase`; arquivos e projetos em `PascalCase`.
- **Contrato JSON estrito (`%AppData%\Mirror8\settings.json`):**
  - Propriedades em **`camelCase`** (`JsonSerializerDefaults.Web` / `JsonNamingPolicy.CamelCase`).
  - Enums serializados como string (`JsonStringEnumConverter`).
  - Escrita **atômica** (`settings.json.tmp` → `File.Move(..., overwrite: true)`).
  - Zero segredos, tokens ou caminhos de máquina hardcoded.
- **Idioma:** código e identificadores técnicos em inglês (`AudioEngine`, `BiquadFilter`, `DeviceProfile`); documentação, comentários arquiteturais, textos de UI (pt-BR) e mensagens de commit em **português do Brasil**.

---

## 3. Regras Inegociáveis do Motor de Áudio em Tempo Real

- **Zero alocações no hot path:** dentro das loops de captura (`CaptureWorker`), leitura/escrita no Ring Buffer e processamento/renderização (`RenderSinkWorker`), é **proibido** usar `new`, LINQ, boxing, concatenação de strings, `List<T>.Add` redimensionável, logging síncrono ou `lock` bloqueante. Use `Span<float>`, arrays pré-alocados, `Volatile`, `Interlocked` e snapshots imutáveis trocados atomicamente.
- **Bypass puro por padrão:** `BoostEnabled` e `EqEnabled` nascem sempre `false`. Quando ambos forem `false`, o pipeline DSP retorna imediatamente sem calcular nenhum filtro ou `tanh`.
- **Zero drivers de kernel & zero APO:** é **proibido** instalar drivers de áudio virtuais proprietários, modificar chaves de registro `MMDevices\...\FxProperties` ou reiniciar o serviço `Audiosrv`. A coexistência com **Soundpad**, **OBS Studio**, **FL Studio ASIO** e anti-cheats é requisito P0.
- **Smart Idle real:** nunca mantenha um stream silencioso rodando 24/7 para forçar o loopback a emitir pacotes. Use `WaitForMultipleObjects` com timeout (`50 ms`) para detectar silêncio e colocar os sinks em repouso (`~0,00% CPU`).
- **Isolamento de falhas:** uma falha ou desconexão (`AUDCLNT_E_DEVICE_INVALIDATED`) em um destino **nunca** pode derrubar os demais destinos nem a captura principal.
- **Encerramento limpo:** `Stop()` / `Dispose()` deve cancelar tokens, acordar eventos de espera, fazer `Join` com timeout nas threads de áudio, liberar objetos COM e remover o ícone da bandeja sem deixar processo zumbi.

---

## 4. Regras Inegociáveis de UI/UX

- **Proibido Electron, Tauri ou WebView2.** A interface é **WPF nativo** com **Win32 DWM Acrylic** (`DWMSBT_TRANSIENTWINDOW`).
- **Pitfall proibido:** nunca defina `AllowsTransparency="True"` na janela principal do Flyout — isso desativa a composição DWM Acrylic do Windows 11. Siga a receita exata em [docs/design/01-ui-ux-liquid-glass-spec.md](docs/design/01-ui-ux-liquid-glass-spec.md).
- **Respeito à identidade Família 8:** paleta Ultra-Dark (`#0D0D0D` / `#181818`), acento verde Mixer 8 (`#1ED760` / `#1DB954`), Boost em Amber (`#FBBF24`), Mute/Clip em Red (`#EF4444`), cantos arredondados (`20 px` / `14 px` / `12 px`), borda especular `1px` (`#24FFFFFF`).
- **Sem janelas secundárias desnecessárias:** tudo (lista de saídas, troca do padrão, DSP individual de 6 bandas e configurações) navega inline dentro do próprio Flyout (~`390 × 540 px`).
- **Não alterar o ambiente do host fora de escopo:** não modificar `G:\DEV\Havenox-PC`, `G:\DEV\mixer8`, arquivos de registro do Windows (exceto o autostart `HKCU\...\Run` **somente quando o usuário ligar o toggle** "Iniciar com o Windows") ou sessões/apps pessoais.

---

## 5. Portões Obrigatórios (Exit Gates)

Nenhuma fase ou entrega de código pode ser declarada concluída sem passar **todos** os portões aplicáveis:

1. **Build limpo em Release:** `dotnet build Mirror8.sln -c Release` — **0 erros e 0 warnings**.
2. **Testes automatizados:** `dotnet test Mirror8.sln -c Release` — **100% aprovados**.
3. **Segurança de dependências:** `dotnet list Mirror8.sln package --vulnerable --include-transitive` — **0 pacotes vulneráveis**.
4. **Higiene e modularidade:** confirmar ausência de God Files e de alocações no hot path de áudio.
5. **Documentação viva:** atualizar [docs/00-save-state.md](docs/00-save-state.md) ao concluir cada fase (e criar/atualizar ADR se alguma decisão técnica mudar).
6. **Versionamento atômico em pt-BR:** commits granulares usando Conventional Commits (`feat(core): ...`, `feat(audio): ...`, `feat(app): ...`, `test(core): ...`, `docs(repo): ...`).

---

## 6. Segurança e Dependências

- Prefira **BCL do .NET 10** e **interop COM Win32 direto** com GUIDs explícitos — evite pacotes NuGet desnecessários no hot path de áudio.
- Caso adicione um pacote de apoio mínimo (ex.: `Microsoft.Extensions.Logging.Abstractions` ou biblioteca para NotifyIcon nativo caso não use `System.Windows.Forms.NotifyIcon`), documente a justificativa no commit e garanta zero CVEs.
