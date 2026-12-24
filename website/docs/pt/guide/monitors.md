# Monitores e informação

Um botão pode mostrar informação ao vivo. No editor, abra **Mostrar no botão** e escolha uma
**Informação**. O toque continua executando a ação do botão, se houver uma (um botão de CPU pode abrir
o Gerenciador de Tarefas, por exemplo).

## Monitores do PC

| Informação | Mostra |
|---|---|
| **Uso da CPU** | Uso total do processador, em anel ou barra. |
| **Uso da memória** | Uso de RAM, com "usado/total GB", em anel ou barra. |
| **Uso da GPU** | Uso do motor 3D da GPU, em anel ou barra. |
| **CPU e memória** | CPU e RAM no mesmo botão, uma barra para cada (e a GPU, se ligar **Mostrar a GPU também**). Com **Mostrar a rede também**, ganha duas linhas com a velocidade de download ↓ e upload ↑. |
| **Espaço em disco** | Quanto de uma unidade está ocupado e quanto ainda está livre, ou todas as unidades, uma barra para cada. |
| **Rede** | Velocidade de download ↓ e upload ↑ somando todos os adaptadores de rede ativos (K = KB/s, M = MB/s). |

Os medidores mudam de cor conforme a carga: **verde** até 60 %, **laranja** acima de 60 %,
**vermelho** acima de 85 %.

- **Anel ou barra:** CPU, memória, GPU e uma unidade de disco escolhida mostram um anel por padrão; em
  **Barra**, mostram o número grande com uma barra embaixo.
- **Botão alto:** em **CPU e memória** e em **Espaço em disco** com todas as unidades, um botão com
  2 linhas de altura mostra também "usado/total GB" da memória e o espaço livre de cada unidade.
  Num botão pequeno com muitas unidades, as que não cabem ficam de fora (em ordem de letra).
- **Espaço em disco** lista só os discos fixos do PC (HD e SSD); pendrive e unidade de rede ficam de
  fora. O espaço é lido **a cada 30 segundos**. Se a unidade escolhida sumir (HD desligado), o botão
  mostra "Sem dados".

- Os valores são atualizados **a cada segundo** enquanto houver um celular conectado. O PC para de
  coletá-los quando nenhum celular está conectado.
- O uso da GPU vem dos contadores de desempenho do Windows e exige um driver de vídeo razoavelmente
  recente. Quando não está disponível, aparece 0 %.
- O estilo **Gráfico** (CPU, memória e GPU) desenha a linha do último minuto. A rede mostra também
  o ping até o gateway quando ele responde.

## Informação

| Informação | Mostra | Opções |
|---|---|---|
| **Relógio** | Hora e data do celular, digital ou analógico (ponteiros). | Estilo (digital ou analógico); 24 horas (só no digital), segundos, data (curta, com ano ou por extenso). |
| **Progresso do tempo** | Quanto do dia, da semana, do mês ou do ano já passou, com barra e o que falta. Calculado no celular. | Período (dia, semana, mês, ano). |
| **Clima** | Temperatura e ícone do tempo, pelo [Open-Meteo](https://open-meteo.com) (sem conta). Atualiza a cada 15 min. | Cidade; Fahrenheit. |
| **Previsão do tempo** | Sete dias: dia da semana, ícone do tempo e mínima/máxima, pelo Open-Meteo. Atualiza a cada 15 min. | Cidade; Fahrenheit. |
| **Relógio mundial** | A hora em outras cidades, com "amanhã"/"ontem" quando lá já virou o dia. | Cidades (várias). |
| **Sol e lua** | Nascer/pôr do sol de hoje com contagem regressiva e a fase da lua, pelo Open-Meteo. | Cidade. |
| **Feed de notícias** | Manchetes de um feed RSS ou Atom, com a idade de cada uma. O PC busca. | Endereço do feed; atualizar a cada (segundos). |
| **Processos do PC** | Os apps que mais usam memória neste PC agora. Atualiza a cada 15 segundos. | — (sem opções) |
| **Porta-retrato** | Uma foto de uma pasta do PC por vez, trocando sozinha no intervalo escolhido. | Pasta das fotos; trocar a cada (segundos). |
| **Webcam** | Um quadro por vez de uma câmera: foto HTTP (instantâneo), RTSP pelo ffmpeg instalado no PC, ou uma fonte/cena do OBS (com ele aberto e conectado). | Fonte do OBS (opcional), endereço da câmera; atualizar a cada (segundos). |
| **Trackpad** | Arrastar o dedo move o mouse do PC; os botões embaixo são clique esquerdo e direito. | — (sem opções) |
| **Ditado por voz** | Falar no microfone do celular e o texto sair digitado no app em foco no PC. | — (sem opções) |
| **Câmera do celular** | Transmite a câmera deste celular (ou do navegador, em HTTPS/`localhost`) para o PC via WebSocket binário de baixa latência (24–30 FPS). No Windows, pode aparecer como câmera virtual nativa **DroidDeck Camera** (ativada pelo menu da bandeja) — pronta para Zoom, Teams, Meet e OBS — ou como fonte de navegador em `http://localhost:4787/api/webcam/page`. Traz troca de câmera (frontal/traseira) e **filtro de privacidade** (pausa o vídeo exibindo o cartão com a logo do DroidDeck). | — (sem opções) |
| **Tocando agora** | Capa, faixa e artista do que toca no Windows (Spotify, navegador, players). | Toque alterna play/pause (dá pra desligar no editor) |
| **Sessões de IA** | Sessões recentes do Claude Code, Codex, OpenCode e Antigravity (`agy`) neste PC: pasta, modelo, tokens e há quanto tempo; a em andamento ganha pontinho verde. | Filtrar por ferramenta |
| **Status do site** | Se o site respondeu, o código HTTP e a latência (ponto verde/vermelho). | Endereço do site |
| **Calendário** | Os próximos eventos de um calendário .ics público, um por linha com divisórias entre eles. Num botão alto, cada evento mostra também a data (dia e mês no bloco da esquerda, dia da semana e hora na segunda linha) e cabem mais eventos. Vários endereços podem ser juntos, um por linha. No Google Agenda, use o endereço **secreto** em formato iCalendar — o público retorna 404 para agendas privadas. | Endereço do calendário (ICS) |
| **Calendário do mês** | O mês atual em grade, com hoje destacado; num botão menor (menos de 2×2), mostra o dia de hoje grande. Com um endereço ICS opcional, os dias com eventos ganham um pontinho na grade. | Primeiro dia da semana (segunda ou domingo); mostrar dias de outros meses; endereço do calendário (ICS) opcional. |
| **Calendário do celular** | Os próximos eventos das agendas sincronizadas neste celular, com o mesmo desenho do Calendário. Útil para agenda corporativa sem link público/privado: basta a conta sincronizar no aparelho. No Android, o app pede permissão de leitura de calendário na primeira vez; no navegador, não está disponível. | — (sem opções) |
| **Notas** | Um texto curto editado no configurador (as primeiras linhas no botão). | Texto |
| **Checklist** | Lista de itens (`[x]` feitos) editada no configurador. | Itens (um por linha) |
| **Saída de um comando (PC)** | O que um comando do `cmd` escreve. | Comando, modelo, intervalo. |
| **Valor de uma URL (PC)** | A resposta de um endereço, ou um campo do JSON dela. | URL, campo do JSON, modelo, intervalo. |
| **Notificações do Windows** | Um sino com o número de notificações na central de notificações do Windows. Atualiza a cada 3 s. | Só do app (opcional). |

- **Modelo**: `{value}` é trocado pelo valor. Ex.: `Dia {value}`, `{value} ★`.
- **Intervalo**: de quantos em quantos segundos o PC busca de novo (mínimo 5, padrão 60).
- **Campo do JSON**: um caminho com pontos e índices, como `current.temp` ou `items[0].name`.
  Vazio = a resposta inteira.
- O comando tem até 10 segundos para terminar. Exemplos: `powershell -c "(Get-Date).DayOfYear"`,
  `echo %TIME:~0,5%`.
- Quando algo falha, o botão mostra um aviso amarelo com o motivo (cidade não encontrada, campo que não
  existe, HTTP 404...).

!!! info "Comando e URL são criados no PC"
    Como os atalhos de teclado, botões que rodam um comando ou leem uma URL no PC só podem ser criados
    ou alterados no [configurador](../getting-started/configurator.md).

### Notificações do Windows { #notifications }

Conta as notificações esperando na central de notificações do Windows. **Só do app (opcional)** limita a
um app: digite parte do nome dele como o Windows mostra nas notificações (`Discord`, `WhatsApp`,
`Outlook`). Vazio = todos os apps.

Na primeira vez, o Windows pede permissão para ler as notificações. Se o botão mostrar **Sem
permissão**, libere em **Configurações → Privacidade e segurança → Notificações** do Windows e espere
alguns segundos. Limpar as notificações no PC diminui o número.

## Uso de IA { #ai-usage }

**Uso de IA (Claude, Codex, OpenCode, Antigravity, LiteLLM, FreeLLMAPI)** mostra quanto você usou do Claude
Code, do Codex, do OpenCode ou do Antigravity (`agy`), e quanto já gastou nos seus gateways LiteLLM/FreeLLMAPI. Escolha a
**Ferramenta** e o que mostrar:

| Mostrar | O que aparece | De onde vem |
|---|---|---|
| **Limites do plano** | Uma barra para a janela de **5 horas** e outra para a **semana**, com a porcentagem já usada (no **Antigravity**, escolha entre **Gemini**, **Claude/GPT** ou **Ambos**, exibindo até 4 barras). Em botão mais alto aparece também quando cada uma zera ("zera 17:40", "zera seg 10:00"). | **Claude**: a mesma consulta que o `/usage` do Claude Code faz, com o login que ele salvou no PC. **Codex**: o último registro de limites que o Codex gravou no PC. **Antigravity**: a saída de `agy usage --json` (cache de 5 min). **LiteLLM**: o gasto (USD) da chave cadastrada neste PC — no modo **Uso**, só o gasto; no modo **Orçamento**, o gasto contra o teto, com barra. **FreeLLMAPI**: tokens e requisições do mês contra o teto mensal das chaves. |
| **Tokens** | O total de **hoje** e dos **últimos 7 dias** ("187 mi", "7 dias: 1,1 bi"). | Os registros que a ferramenta grava no PC: `~/.claude/projects`, `~/.codex/sessions` e `~/.gemini/antigravity-cli/brain/*/transcript.jsonl` (**Antigravity**); **OpenCode**: o banco `~/.local/share/opencode/opencode.db`; **FreeLLMAPI**: o acumulado do **mês**, não de hoje/semana. |

- Os tokens atualizam a cada minuto; os limites do Claude, a cada 5 minutos (a Anthropic recusa consultas
  frequentes e, quando recusa, o botão mantém o último valor e espera mais). As barras mudam de cor como os medidores: verde, laranja acima de 60 %,
  vermelho acima de 85 %.
- Os tokens somam entrada, saída e cache (como o `ccusage`). O cache relido costuma ser a maior parte,
  então o número fica bem maior que o texto trocado de fato.
- **Ritmo da semana**: um traço na barra da semana marca onde o uso estaria agora num ritmo constante
  que termina a semana em 100 %. Se você está gastando rápido demais (a semana fecharia acima de 110 %),
  a porcentagem fica **laranja**; se está sobrando (abaixo de 85 %), fica **azul**. Em botão mais alto
  aparece a projeção, como "fecha em ~141%". Nas primeiras horas da semana o ritmo ainda não aparece.
  Em botão alto, cada barra mostra ainda quanto sobra livre (100% menos o usado).
- "Hoje" começa à meia-noite do PC; "7 dias" conta hoje e os seis dias anteriores.
- O Claude Code precisa estar instalado e com login no PC onde o DroidDeck roda. O DroidDeck **só lê**
  o login; nunca o renova, para não derrubar a sua sessão. Se ele expirar, o botão pede para abrir o
  Claude Code. Nada além das porcentagens sai do PC para o celular.
- O Codex só atualiza os limites quando roda: o botão mostra o último valor que ele gravou.
- **OpenCode** só mostra **Tokens**: ele não tem janela de plano própria — quem limita é o
  provedor/modelo usado por trás dele (Anthropic, OpenAI, um gateway próprio...), não o OpenCode.
  Os tokens vêm do banco SQLite dele (`~/.local/share/opencode/opencode.db`, tabelas
  `session_message`/`session_v2` nas versões novas e `message`/`session` nas antigas),
  lido sem escrever nada nesse banco.
- **LiteLLM e FreeLLMAPI** são consultados no endereço do botão (padrão: LiteLLM em
  `http://localhost:4000`, FreeLLMAPI em `http://localhost:3001`). A **chave** é cadastrada no
  campo **Chave do gateway** do próprio configurador: fica cifrada só neste PC e nunca vai para
  o celular (salvar vazio apaga). Quem prefere ambiente também pode usar `LITELLM_API_KEY`/
  `LITELLM_BASE_URL` e `FREELLMAPI_API_KEY`/`FREELLMAPI_BASE_URL`. O LiteLLM tem a própria
  escolha (**Mostrar do LiteLLM**): **Uso** (padrão) mostra só o gasto em dólar e **Orçamento**
  mostra o gasto contra o teto (sem teto na chave, aparece o gasto sem barra); o FreeLLMAPI
  mostra o mês.
- **Várias ferramentas no mesmo botão**: dá pra marcar mais de uma em **Ferramenta** — cada uma
  ganha sua seção, empilhadas (o OpenCode sempre em tokens e o LiteLLM no modo escolhido em
  **Mostrar do LiteLLM**; os demais seguem o modo escolhido). Se uma falhar (ex.: o login do Claude expirou), o erro aparece
  só na seção dela, sem esconder as outras. Botão alto ou largo comporta mais seções.
- **Antigravity (`agy`)**: no modo **Limites do plano**, o DroidDeck consulta `agy usage --json` a cada 5 minutos e permite escolher a cota (**Gemini**, **Claude/GPT** ou **Ambos**); no modo **Tokens**, soma os turnos `PLANNER_RESPONSE` de `transcript.jsonl` em `~/.gemini/antigravity-cli/brain` (ignorando `transcript_full.jsonl` para não duplicar).
- Pastas diferentes: o DroidDeck respeita `CLAUDE_CONFIG_DIR`, `CODEX_HOME`, `AGY_HOME` e `AGY_CLI_PATH`; para o OpenCode,
  `OPENCODE_DB` (o arquivo do banco), `XDG_DATA_HOME` e `OPENCODE_STATE_HOME`.

!!! warning "Consulta não oficial"
    Os limites do Claude vêm de uma consulta interna, a mesma que o Claude Code usa, sem documentação
    pública. Se a Anthropic mudar, o botão passa a mostrar um aviso; os tokens continuam funcionando.

### Aprovar ações de ferramentas de IA { #ai-approvals }

Quando o Claude Code, o OpenCode ou o Antigravity (`agy`) pedem permissão para uma ferramenta (rodar um
comando, editar um arquivo...) — ou quando o OpenCode v2.5+ abre uma pergunta interativa de múltipla
escolha — o pedido aparece no celular (**Permitir / Negar**, **Permitir sempre** no OpenCode ou os
botões das opções da pergunta), e o botão de sessões ganha um selo vermelho com quantos pedidos estão
esperando. Se você responder no terminal do PC, o diálogo no celular fecha sozinho.

Para ligar:

- **OpenCode v2.5+ (automático)**: não precisa instalar plugin — o DroidDeck lê
  `~/.local/state/opencode/service.json`, acompanha `/api/event` (SSE) e só intercepta quando há um
  celular conectado. Para o OpenCode v1.x antigo, ainda há o plugin legado em
  `scripts/ai-permissions/opencode-permission.js`.
- **Claude Code**: copie `scripts/ai-permissions/claude-hook.py` do repositório para um lugar
  estável e registre um hook `PermissionRequest` em `~/.claude/settings.json` apontando para ele
  (o cabeçalho do script traz o trecho completo, com `timeout` 180). Sem celular conectado ou sem
  resposta em 120 s, nega.
- **Antigravity (`agy` CLI)**: registre `scripts/ai-permissions/agy-hook.py` como hook `PreToolUse`
  em `~/.gemini/config/hooks.json` (o cabeçalho do script traz o JSON pronto). Por padrão, só pede
  aprovação no celular para comandos destrutivos/remotos (`git push`, `rm`/`del`, `deploy`, `adb install`,
  MCPs de escrita), respeita `--dangerously-skip-permissions` automaticamente e, sem celular conectado,
  devolve `ask` para o terminal perguntar normalmente.

O pedido só entra pelo próprio PC (loopback); responder exige a chave de pareamento, como qualquer
botão. No modo headless do OpenCode (`opencode run`) o núcleo auto-rejeita sem esperar o celular —
a aprovação vale na TUI interativa e no servidor. O Codex ainda não tem aprovações pelo celular
(as sessões dele aparecem no botão, mas aprovar continua no terminal dele).

## Controle deslizante { #volume-slider }

O **Controle deslizante (volume, brilho, música)** transforma o botão num fader: arraste o dedo nele
para mudar o valor.

| Controla | O que muda |
|---|---|
| **Som do PC (saída padrão)** | O volume do dispositivo de saída padrão do Windows. |
| **Microfone (entrada padrão)** | O nível do dispositivo de entrada padrão. |
| **Um aplicativo** | O volume de um app (**Processo do aplicativo**: o nome do processo sem `.exe`, ex.: `Spotify`, `chrome`, `Discord`). Todos os fluxos de áudio do app mudam juntos. |
| **Volume de uma fonte do OBS** | O volume de uma fonte de áudio do [OBS](../integrations/obs.md), na mesma curva do fader do OBS. |
| **Volume de uma pessoa no Discord** | O volume de quem está na call com você, de 0 a 200 % (100 % é o normal). O botão mostra o nome da pessoa. Precisa do [Discord](../integrations/discord.md) conectado. |
| **Brilho do monitor** | O brilho de todos os monitores juntos. |
| **Posição da música** | Em que ponto está a faixa que toca no Windows; o botão mostra o tempo e arrastar pula para outro ponto. |
| **Brilho de luz** (Smart Life/Tuya, Home Assistant, Philips Hue, Govee, Elgato Key Light) | O brilho de uma lâmpada (no Hue, também de um cômodo inteiro). Arrastar até zero apaga a luz. |

- O controle fica **em pé** quando o botão é mais alto que largo e **deitado** no contrário. Dê mais
  casas a ele em [Tamanho](actions.md#size) (1 × 3 ou 3 × 1, por exemplo) para ter mais precisão.
- Fontes do OBS, pessoas na call e lâmpadas aparecem numa lista que vem do PC. Se a lista vier vazia
  (integração desconectada, ninguém na call), dá para digitar o valor ou recarregar.
- Som e microfone seguem sempre o dispositivo padrão *atual*, então continuam funcionando depois de
  trocar de fone.
- O nível também muda por fora (teclas do PC, outro botão, o próprio app); o controle acompanha em
  poucos segundos. O preenchimento fica mais apagado enquanto o alvo está mudo.
- O controle de um app só encontra o app enquanto ele aparece no mixer de volume do Windows, na saída padrão.
- **Monitor**: monitores externos precisam do **DDC/CI** ligado no menu do próprio monitor; o de notebook
  usa o brilho do Windows.
- **Discord**: o Discord não informa o volume de cada pessoa a qualquer momento. Se você mudar o volume
  de alguém direto no Discord, o botão pode demorar a acompanhar.
- **Lâmpadas Smart Life**: só aparecem as que têm controle de brilho; interruptores e tomadas não.
- Quando o alvo não responde (OBS fechado, luz desligada da rede), o botão mostra o motivo no lugar do nome.
- O toque continua executando a ação do botão, se houver; segurar abre o editor. No configurador do PC
  o controle só mostra o nível, para você poder arrastar o botão de lugar.
