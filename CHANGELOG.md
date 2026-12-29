## [1.23.1](https://github.com/ggfto/DroidDeck/compare/v1.23.0...v1.23.1) (2026-12-29)


### Bug Fixes

* **security:** promover automaticamente conexões HTTP pareadas para HTTPS pinado (4788) ([d4d3916](https://github.com/ggfto/DroidDeck/commit/d4d3916cda6ff3b2d7368257901ef79a9815bc14))

# [1.23.0](https://github.com/ggfto/DroidDeck/compare/v1.22.0...v1.23.0) (2026-12-29)


### Bug Fixes

* **webcam:** alinhar standby da fonte de navegador com a câmera virtual ([12b1c6b](https://github.com/ggfto/DroidDeck/commit/12b1c6bcad558a2921841d28f9a90ff1da3d6236))


### Features

* adicionar automação (variáveis, passos, feedbacks, HTTP/OSC), ações do Windows/texto/Spotify e Slack ([7f5798a](https://github.com/ggfto/DroidDeck/commit/7f5798af5b591258d6d9777e4155df3d6fad68cd))
* adicionar Monitor DDC/CI, gravador de atalho, gatilhos de reunião/variável e dial rotativo nativo ([14dcf81](https://github.com/ggfto/DroidDeck/commit/14dcf81eae3d2818371673ee0d3ffb3e3b355d51))
* **integrations:** adicionar Microsoft Teams/Zoom/Meet e Streamlabs Desktop com estado ao vivo ([62b6918](https://github.com/ggfto/DroidDeck/commit/62b6918ebf361f8dab5982078a2f7ced03ff00eb))
* **security:** chaves por dispositivo com revogação, flutter_secure_storage e HTTPS local com pinning no QR ([6bcbd61](https://github.com/ggfto/DroidDeck/commit/6bcbd61f66fb2da0b3e4a48fbac89e93efd59be0))
* **updater:** verificação SHA-256, diálogo com notas da release, ciclo unificado 24h e sync PC ↔ celular ([3af30f7](https://github.com/ggfto/DroidDeck/commit/3af30f7f863abf85c987cf069b65d872ffa365a1))

# [1.22.0](https://github.com/ggfto/DroidDeck/compare/v1.21.0...v1.22.0) (2026-12-27)


### Bug Fixes

* **ci,ios,unix:** corrigir build iOS 15.5, publish de assets Unix, i18n do Voicemeeter e unificar backend-unix ([f0c0897](https://github.com/ggfto/DroidDeck/commit/f0c0897bc50222b065d29f314cc2ee2317cdd3af))


### Features

* Hungarian translation, Linux/macOS startup fix, iOS permissions ([9d0aa0c](https://github.com/ggfto/DroidDeck/commit/9d0aa0cc5c4b9eefa8b852fea6a25c4a0d23a5ff))

# [1.21.0](https://github.com/ggfto/DroidDeck/compare/v1.20.0...v1.21.0) (2026-12-24)


### Features

* **i18n:** completar tradução em hindi (100% das chaves) ([fbecf59](https://github.com/ggfto/DroidDeck/commit/fbecf59691cd152d0478f1ffa6e1e791a79793bf))

# [1.20.0](https://github.com/ggfto/DroidDeck/compare/v1.19.0...v1.20.0) (2026-12-23)


### Features

* **ai:** exibir Antigravity e barras de cota (Gemini, Claude/GPT ou ambos) ([5d054be](https://github.com/ggfto/DroidDeck/commit/5d054be39a61d8b6525dcfe20ef10b76480a1bce))
* **deck:** pastas popup estilo Android com prévia 2×2 e modos áudio, mídia, câmera e OBS ([1d2adac](https://github.com/ggfto/DroidDeck/commit/1d2adace90cd12c438cda92b5c92ba71de02932a))

# [1.19.0](https://github.com/ggfto/DroidDeck/compare/v1.18.1...v1.19.0) (2026-12-22)


### Features

* **ui:** exibir versão do app e do PC nas Configurações e na bandeja ([7c3ef34](https://github.com/ggfto/DroidDeck/commit/7c3ef3412f93472fc85726c03edabfb64f9ee1ae))

## [1.18.1](https://github.com/ggfto/DroidDeck/compare/v1.18.0...v1.18.1) (2026-12-22)


### Bug Fixes

* **ai:** respeitar --dangerously-skip-permissions no hook PreToolUse do agy ([11180d4](https://github.com/ggfto/DroidDeck/commit/11180d40d1143f6dbbcb47e98c1d39b43435621b))

# [1.18.0](https://github.com/ggfto/DroidDeck/compare/v1.17.0...v1.18.0) (2026-12-22)


### Bug Fixes

* **ai:** suportar permissões e formulários do OpenCode v2.5+ via watcher nativo ([1847a53](https://github.com/ggfto/DroidDeck/commit/1847a53cd5dd074bb16feb70b35993117d916c1a))


### Features

* **ai:** integrar agy CLI em sessões, uso de tokens e aprovações PreToolUse ([fdd389a](https://github.com/ggfto/DroidDeck/commit/fdd389a81b184e700b889891ebdaee89e741a5d0))
* **webcam:** transmitir câmera pelo navegador via WebSocket binário ([ac22968](https://github.com/ggfto/DroidDeck/commit/ac2296898c76ba0d75412b3b524e0127b53d861e))

# [1.17.0](https://github.com/ggfto/DroidDeck/compare/v1.16.1...v1.17.0) (2026-12-22)


### Bug Fixes

* **ci:** auto-detectar versão do Visual Studio ao compilar DLLs nativas da câmera ([7e8f3c1](https://github.com/ggfto/DroidDeck/commit/7e8f3c198015992283f7edab4b6baffa7456344f))
* **ci:** roda targets .NET 10 em sequência e folga lease do PluginHoldTests ([bcc13a8](https://github.com/ggfto/DroidDeck/commit/bcc13a8ed127111e87c5571692dca18fe4a56342))
* **tests:** evita race do reconciler em PluginManagerTests e remove warnings xUnit2029 ([29cbbb3](https://github.com/ggfto/DroidDeck/commit/29cbbb3d9a4a768bb53a1a7750ea82ece85f17f8))


### Features

* **deck:** deformar botões grandes em memória ao arrastar outro botão sobre um quadrante ([df00f56](https://github.com/ggfto/DroidDeck/commit/df00f564174633362b8ad5d7bb742f2550c79cf6))
* migra backend para .NET 10 multi-SO e adiciona relógio/calendário, trackpad, ditado e webcam ([895a2c9](https://github.com/ggfto/DroidDeck/commit/895a2c9a95040831340de81283940828d06bfe39))
* **webcam:** câmera virtual nativa no Windows, streaming rápido e filtro de privacidade ([4cc91ad](https://github.com/ggfto/DroidDeck/commit/4cc91ad58de6ea6fff7e04ffde1196e501e59938))

## [1.16.1](https://github.com/ggfto/DroidDeck/compare/v1.16.0...v1.16.1) (2026-12-17)


### Bug Fixes

* **opencode:** lê session_message/session_v2 das versões 2.5+ ([f84ec03](https://github.com/ggfto/DroidDeck/commit/f84ec03b882472cb4ee8cb6d3ed96e97a0f5f2f0))

# [1.16.0](https://github.com/ggfto/DroidDeck/compare/v1.15.0...v1.16.0) (2026-12-14)


### Bug Fixes

* **aprovacoes:** nega sem celular conectado e acerta a URL do servidor no plugin ([f1ed59d](https://github.com/ggfto/DroidDeck/commit/f1ed59d684170ece5d93bb58ce2781b000504e08))
* **spotify:** alterna play/pause pelo estado fresco e transfere para aparelho ativo ([f1e0189](https://github.com/ggfto/DroidDeck/commit/f1e01893c3728c68e724cf4db45372be01ce926e))


### Features

* **atualizacao:** app avisa de versão nova e atualiza pelo instalador do Android ([195f8c4](https://github.com/ggfto/DroidDeck/commit/195f8c49b2f2711942f343513ff23876e68720f8))
* **deck:** sessões de IA com aprovações, monitor fundo, site, calendário, notas e templates ([e2893c8](https://github.com/ggfto/DroidDeck/commit/e2893c86d45a699b9d8d2238c63d3e8ead5d67f8))
* **uso-de-ia:** vários provedores por botão com opencode, litellm, freellmapi e % livre ([1025b9c](https://github.com/ggfto/DroidDeck/commit/1025b9c3df8f70430d81c160d691c10803d57f84))

# [1.15.0](https://github.com/ggfto/DroidDeck/compare/v1.14.3...v1.15.0) (2026-12-01)


### Bug Fixes

* **botao:** imagem do botao cresce junto com o tamanho dele, como os icones ([cdd6a24](https://github.com/ggfto/DroidDeck/commit/cdd6a2499e9924c7e2e27c604dbbbb99d0f4eec6))


### Features

* **icones:** importa pacotes de icones no formato do Stream Deck ([86c53be](https://github.com/ggfto/DroidDeck/commit/86c53be2d2b379d7750f576ffb89cd4ea2a269df))
* **plugins:** suporte experimental a plugins de terceiros ([7dbdd15](https://github.com/ggfto/DroidDeck/commit/7dbdd1559305fff8dc9b3e0056b7c129af49550e))
* **temas:** temas de cores em arquivos JSON ([d299df1](https://github.com/ggfto/DroidDeck/commit/d299df1bd45c21228100ac8e5a97ac8d517e1a94))

## [1.14.3](https://github.com/ggfto/DroidDeck/compare/v1.14.2...v1.14.3) (2026-11-30)


### Bug Fixes

* **seguranca:** configurador no localhost nao pode ser enquadrado por outro site ([485712f](https://github.com/ggfto/DroidDeck/commit/485712f8f73ddccf32918d46dd6b88d5a3327805))
* **seguranca:** importacao de perfil do Stream Deck com tetos de paginas, teclas e imagens ([ea92481](https://github.com/ggfto/DroidDeck/commit/ea92481f11258437bd73b1b3c545047d2c3627e2))
* **seguranca:** importar perfil por link avisa o que roda no PC e so mantem se marcado ([07ce29d](https://github.com/ggfto/DroidDeck/commit/07ce29d6ecb75124a625122c78a81361727c083f))

## [1.14.2](https://github.com/ggfto/DroidDeck/compare/v1.14.1...v1.14.2) (2026-11-27)


### Bug Fixes

* **seguranca:** chave local so sai quando o Host e o proprio PC ([457f5a2](https://github.com/ggfto/DroidDeck/commit/457f5a2c398d0c1e42743c0e75e895c6553ddc13))

## [1.14.1](https://github.com/ggfto/DroidDeck/compare/v1.14.0...v1.14.1) (2026-11-27)


### Bug Fixes

* versao do APK segue a release e link do site respeita o idioma ([95a9e7b](https://github.com/ggfto/DroidDeck/commit/95a9e7bb986e243e34a687f30cc859a4717438c3))

# [1.14.0](https://github.com/ggfto/DroidDeck/compare/v1.13.0...v1.14.0) (2026-11-04)


### Bug Fixes

* **perfis:** edicao do perfil nao se perde se outro programa estiver lendo o arquivo ([8d37d2f](https://github.com/ggfto/DroidDeck/commit/8d37d2fe77a4ec82bd9eb650202eab02e395cfae))


### Features

* **estudio:** radio e TV com tally, vMix, mAirList, RadioDJ, Companion e OSC ([1430d45](https://github.com/ggfto/DroidDeck/commit/1430d4583bb0c17dfbcbdecb4f011d9f6080b0b4))
* **tally:** tally no deck, em multi-acoes e em automacoes ([3cf9290](https://github.com/ggfto/DroidDeck/commit/3cf92906ebd01bd8dd8d74aa75ee6f195c88599b))

# [1.13.0](https://github.com/ggfto/DroidDeck/compare/v1.12.1...v1.13.0) (2026-11-03)


### Bug Fixes

* **teclado:** segurar de verdade, tecla so pelo botao salvo e trava ate a proxima tecla ([67e1432](https://github.com/ggfto/DroidDeck/commit/67e143285e9ab0dbf0e3286fff2981dab95de90e))
* **web:** icone em branco no configurador depois de atualizar ([087065b](https://github.com/ggfto/DroidDeck/commit/087065bfb47026129c1bd6501c3908d431f002a8))


### Features

* **deck:** arrastar no celular, mais icones e copiar ou mover botao ([efe6600](https://github.com/ggfto/DroidDeck/commit/efe660072742b3efc59a9ff8cbb538e6099d8d9c))
* **teclado:** implementar emulador fiel de teclado com hold continuo e latch ([0e01975](https://github.com/ggfto/DroidDeck/commit/0e019757307747374d2a2336214404463fef143b))

## [1.12.1](https://github.com/ggfto/DroidDeck/compare/v1.12.0...v1.12.1) (2026-10-29)


### Bug Fixes

* **botoes:** acao que falha no PC reenvia o estado real e o botao desfaz o toque ([195970e](https://github.com/ggfto/DroidDeck/commit/195970e3e5bf75cdc739686afcc1f4645ca05a45))
* **discord:** dois toques seguidos no mudo/surdo nao voltam sozinhos e o estado chega mais rapido ([4bca39b](https://github.com/ggfto/DroidDeck/commit/4bca39b022d745b926382ca373dd643f3fe7832a))
* **pc:** uma instancia so ([76e041f](https://github.com/ggfto/DroidDeck/commit/76e041fe1772e9a6890438c9becaa46a05ec0557))
* **tuya:** toque duplo deixa o botao igual a lampada e o estado volta depois de queda do push ([3a6d096](https://github.com/ggfto/DroidDeck/commit/3a6d09656f49b292aae40a824cb9179af4758857))

# [1.12.0](https://github.com/ggfto/DroidDeck/compare/v1.11.0...v1.12.0) (2026-10-23)


### Bug Fixes

* **app:** aviso de botao removido some sozinho e nao ocupa a largura toda no navegador ([e1a20d2](https://github.com/ggfto/DroidDeck/commit/e1a20d255cac27bddd6f897703d7c9561ea9834a))
* **ia:** consulta os limites do Claude a cada 5 min e espera mais quando a Anthropic devolve 429 ([9c3567b](https://github.com/ggfto/DroidDeck/commit/9c3567bf68c830adf253dbce7751ac46db295dee))
* **tuya:** toggle grava o valor enviado e o push reconecta logo apos uma queda ([8fad7e8](https://github.com/ggfto/DroidDeck/commit/8fad7e8d0de2996e98327bd449175d395b1fde92))


### Features

* **i18n:** add Hindi language option ([#12](https://github.com/ggfto/DroidDeck/issues/12)) ([41ad6c7](https://github.com/ggfto/DroidDeck/commit/41ad6c7551891a46e1c2af49e41fe6bbec0f58ec))
* **i18n:** mensagens do SignalR no idioma de cada conexao, erros com valores traduziveis e teste que acha texto sem traducao ([3304295](https://github.com/ggfto/DroidDeck/commit/33042955f41eee4c13785a840a219a0fa0226ff4))
* **i18n:** um arquivo JSON por idioma, achado sozinho pelo app e pelo PC, e ingles como idioma padrao ([9a0bea9](https://github.com/ggfto/DroidDeck/commit/9a0bea90a099fa05b5f44aced1063e70a17e32af)), closes [#12](https://github.com/ggfto/DroidDeck/issues/12)
* **ia:** ritmo da semana no botao de uso de IA (marca na barra e projecao de fechamento) ([a9330e6](https://github.com/ggfto/DroidDeck/commit/a9330e6502823d2bdbb71571be0190aa36406de3))
* **monitores:** CPU e memoria no mesmo botao, espaco em disco e opcao de barra nos medidores ([478d353](https://github.com/ggfto/DroidDeck/commit/478d3530a399205409806dff22baca058d1cb4ac))
* **monitores:** rede (download e upload) no monitor de CPU e memoria ([9d1dbcd](https://github.com/ggfto/DroidDeck/commit/9d1dbcd1098d37104e4cd6a030be72387786fee6))

# [1.11.0](https://github.com/ggfto/DroidDeck/compare/v1.10.0...v1.11.0) (2026-10-20)


### Bug Fixes

* **configurador:** trocar de botao atualiza o painel de propriedades ([47d15ff](https://github.com/ggfto/DroidDeck/commit/47d15ff2df3f5c4a175ab3c8dc0f91a55eb408ef))


### Features

* **info:** botao de uso de IA (limites do plano e tokens do Claude e do Codex) ([80ddefd](https://github.com/ggfto/DroidDeck/commit/80ddefd3db26eeae0bdd6918ae84a0be230dc62b))
* **slider:** controle deslizante para luzes, OBS, Discord, monitor e musica ([12736f6](https://github.com/ggfto/DroidDeck/commit/12736f68f2179a8d92614ca0a302f6287ea9d40b))

# [1.10.0](https://github.com/ggfto/DroidDeck/compare/v1.9.1...v1.10.0) (2026-10-19)


### Bug Fixes

* **app:** timer e contador cabem em botao pequeno; atalhos de backup alinhados ([270a5a1](https://github.com/ggfto/DroidDeck/commit/270a5a1e71bf68e55ceeb0396d0587670fb8d402))
* **deck:** medidores de CPU e GPU sempre circulares; dica de primeiro uso no deck vazio ([0e1e1f2](https://github.com/ggfto/DroidDeck/commit/0e1e1f2d0f460e5dda235ba62f1b564a996a2b7a))
* **info:** nome da cidade do clima no idioma do Windows em vez de sempre portugues ([9608517](https://github.com/ggfto/DroidDeck/commit/96085178443c7d29acea2dba3f57433fde05292c))
* **site:** menu e selo do topo cabem em celulares estreitos com os tres idiomas ([152084b](https://github.com/ggfto/DroidDeck/commit/152084b08060b82e57e9a6a18b7a65cb784693ba))
* **textos:** estados de conexao honestos e mensagens de erro com o que fazer (clarify) ([b4647a6](https://github.com/ggfto/DroidDeck/commit/b4647a6260b427f679c4d782b10241daef56b0c2))


### Features

* **acoes:** script do PowerShell, Python ou .bat com argumentos ([470fe1e](https://github.com/ggfto/DroidDeck/commit/470fe1e670e3441dbea4c7ba42db3109bfb152d1))
* **app:** logo oficial (grade 3x3) no icone do Android, na tela de abertura e nos icones web ([0388f42](https://github.com/ggfto/DroidDeck/commit/0388f42172c9a40c63dd4e48ec409f2d5c729b0a)), closes [#0D0D0F](https://github.com/ggfto/DroidDeck/issues/0D0D0F)
* **app:** primeiro uso, edicoes seguras, conexao legivel e o amarelo do DroidDeck ([d4d5375](https://github.com/ggfto/DroidDeck/commit/d4d53759572ea6062fa84516befaebfe8210dc1a)), closes [#FDD400](https://github.com/ggfto/DroidDeck/issues/FDD400)
* **app:** telas do Philips Hue, MQTT, Streamer.bot e VTube Studio e icones das integracoes locais ([8689282](https://github.com/ggfto/DroidDeck/commit/8689282cacc78ad4f91fd0c3d87cfc8296e4bbe5))
* **automacoes:** gatilhos que apertam um botao sozinhos ([4079f67](https://github.com/ggfto/DroidDeck/commit/4079f67fd4e90ba2fd0bbbcf394dd811cb382e0e))
* **bandeja:** menu da bandeja e janela de pareamento no idioma do Windows (pt, en, es) ([949e731](https://github.com/ggfto/DroidDeck/commit/949e731b44091de83b5f894a1f4391288b31a7f9))
* **compartilhar:** perfil por link e QR, e galeria de perfis prontos no site ([b443b20](https://github.com/ggfto/DroidDeck/commit/b443b2046e3f5720da8ffb2887528473c56f560d))
* **deck:** botoes grandes, controle deslizante de volume e icone em GIF animado ([4c6ec61](https://github.com/ggfto/DroidDeck/commit/4c6ec61c7738a2bc63a00d28e429596d6a74e751))
* **deck:** cada aparelho com a grade do seu tamanho (adapt) ([88f528c](https://github.com/ggfto/DroidDeck/commit/88f528c622097b8f58195c0793b61d31c1612d40))
* **i18n:** app e PC em espanhol ([70f09f0](https://github.com/ggfto/DroidDeck/commit/70f09f02faa728caec216463adc976602e14c335))
* **importar:** perfis do Stream Deck da Elgato (.streamDeckProfile) ([6db2252](https://github.com/ggfto/DroidDeck/commit/6db2252f13566205f4d2fa5cc5c8774f146cc091))
* **info:** botao com o numero de notificacoes do Windows (todas ou de um app) ([2ee77b1](https://github.com/ggfto/DroidDeck/commit/2ee77b10550c54e075142f0ba0e359ecbc691d84))
* **integracoes:** Voicemeeter, Elgato Key Light, Philips Hue, Govee, MQTT, Streamer.bot e VTube Studio ([31c099a](https://github.com/ggfto/DroidDeck/commit/31c099ac516f46b7971da9e0c54bd6102d648edd))
* **multi-acao:** condicoes por passo (so se a live estiver no ar, um app aberto, num horario...) ([f94f5f7](https://github.com/ggfto/DroidDeck/commit/f94f5f7bf8d433499e7b2e12e81d7d09068545e2))
* **pc:** icone da grade 3x3 na bandeja, nas janelas, no .exe e no instalador ([dd4d758](https://github.com/ggfto/DroidDeck/commit/dd4d758844a3038536bb13b78764162bbb16aa76))
* **site:** download por aparelho, produto real, galeria na landing e importacao guiada ([7091487](https://github.com/ggfto/DroidDeck/commit/70914878b3f3f9abd3314e09afbb36fcbbb9469c))
* **site:** onboarding dos downloads (Windows em destaque, iPhone manda o link para o PC, estados do /share/) ([494835c](https://github.com/ggfto/DroidDeck/commit/494835c58afcc4c64af0e59d4ae84bc4c20464ab))
* **usb:** conexao pelo cabo USB, sem precisar de Wi-Fi ([4cd92f6](https://github.com/ggfto/DroidDeck/commit/4cd92f6a8c2566576adcb0280bed8f8a43de7baf))
* **web:** deck no navegador para iPhone, iPad e outros aparelhos da rede ([e75169e](https://github.com/ggfto/DroidDeck/commit/e75169e31c73791a552ef32727014c421e221ec8))
* **website:** add Spanish landing page ([#11](https://github.com/ggfto/DroidDeck/issues/11)) ([cc124e7](https://github.com/ggfto/DroidDeck/commit/cc124e7b1918001199476f3a3a83431904d334b0))

## [1.9.1](https://github.com/ggfto/DroidDeck/compare/v1.9.0...v1.9.1) (2026-10-16)


### Bug Fixes

* **log:** divide o log em 5 MB, so avisos das requisicoes do ASP.NET e apaga o log antigo gigante ([3dfd543](https://github.com/ggfto/DroidDeck/commit/3dfd543b347cf188ade4740f438fb908bcdcf260))
* **midia:** erro de thread errada recria o gerenciador de midia em vez de repetir a cada consulta ([742104e](https://github.com/ggfto/DroidDeck/commit/742104ec8850db8279e140b4dcc93257862cc499))

# [1.9.0](https://github.com/ggfto/DroidDeck/compare/v1.8.0...v1.9.0) (2026-10-16)


### Bug Fixes

* **obs:** pausar a gravacao nao mostra mais o botao como parado ([04586ee](https://github.com/ggfto/DroidDeck/commit/04586ee453df9501577c26e6101a0321ef10eeee))


### Features

* app e PC em ingles (segue o idioma do celular, com escolha em Aparencia) ([8001310](https://github.com/ggfto/DroidDeck/commit/8001310820fc97d9f9924cd1361411137598708d))
* **app:** base de idiomas (tr, escolha do idioma, Accept-Language) ([05144e5](https://github.com/ggfto/DroidDeck/commit/05144e5c4ef789dd00109226c977371e0601643f))
* **app:** varios PCs pareados, com troca pela barra do deck e deck guardado por PC ([7c0f5a5](https://github.com/ggfto/DroidDeck/commit/7c0f5a590b4aa3e1d26bfbea6354a1a45e07537c))
* botoes de dois estados (liga/desliga no PC, rotulo e icone do ativo) e botoes de informacao (relogio, clima, tocando agora, comando, URL) ([8a4a763](https://github.com/ggfto/DroidDeck/commit/8a4a7631ddf64fd2a49d181f65b1b650de2bf117))
* gravar macro pelo teclado do PC na multi-acao (so no configurador local) ([1b8f5ab](https://github.com/ggfto/DroidDeck/commit/1b8f5abd34c98ed25fa225b07d60c2c439ee1eb8))
* integracoes com Home Assistant, Spotify, Twitch e YouTube, com tela de conta comum e lista de integracoes ([e72b225](https://github.com/ggfto/DroidDeck/commit/e72b225b0537be3026c880db18c0e9d87758b9c1))

# [1.8.0](https://github.com/ggfto/DroidDeck/compare/v1.7.0...v1.8.0) (2026-10-16)


### Bug Fixes

* **app:** versiona a pasta backup/ do app, que o .gitignore do Visual Studio ignorava ([d3b9d96](https://github.com/ggfto/DroidDeck/commit/d3b9d9643aee6e3e5e68f8f3a63f31cd3955c588))
* **deck:** salvar um perfil nao muda mais a ordem dos perfis ([87c7346](https://github.com/ggfto/DroidDeck/commit/87c7346b4b0149c4bf2a2d8d86aafc6bc5211be2))
* **timer:** zerar um contador volta a contagem para 0 ([37650e5](https://github.com/ggfto/DroidDeck/commit/37650e560c8cbd106a3990bd37f219c25e8b0fb2))


### Features

* **app:** vibracao ao tocar nos botoes do deck ([1d39da4](https://github.com/ggfto/DroidDeck/commit/1d39da47d2e060ec76c645e4fff09843c0c6a41b))
* perfil pelo app em foco, backup, toque longo/duplo, deck offline e jogos da Steam ([18e736d](https://github.com/ggfto/DroidDeck/commit/18e736d772725b1ab015c3b24e7ee6fe9d84a605))
* timer/pomodoro/contador, requisicao HTTP, acoes do Windows e mais acoes do OBS ([143d5d8](https://github.com/ggfto/DroidDeck/commit/143d5d810c9759fa413bc1bd1bd2f5761cbd07ba))
* **windows:** instalador com atualizacao automatica e liberacao do firewall ([29cab1c](https://github.com/ggfto/DroidDeck/commit/29cab1cff73a493482d53ac9766d163e3c434be8))

# [1.7.0](https://github.com/ggfto/DroidDeck/compare/v1.6.0...v1.7.0) (2026-10-15)


### Bug Fixes

* **app:** tela do Discord mostra que as credenciais estao salvas no PC ([60690a5](https://github.com/ggfto/DroidDeck/commit/60690a516f424bd73b9fd6d1d9d86808df733178))
* **discord:** autorizacao revogada para de ser repetida em silencio ([b1e3777](https://github.com/ggfto/DroidDeck/commit/b1e3777f1fc193d75df09396e97d0b8d727911a1))
* **discord:** falha persistente de conexao aparece no log ([0e2189f](https://github.com/ggfto/DroidDeck/commit/0e2189f73ed8c3240b478880e31d90abf5b16507))


### Features

* **app:** temas, cor de destaque, estilos de botao e modo so deck ([85d2785](https://github.com/ggfto/DroidDeck/commit/85d278570b867ad8d955e486a06d312ae9829696))

# [1.6.0](https://github.com/ggfto/DroidDeck/compare/v1.5.0...v1.6.0) (2026-10-01)


### Bug Fixes

* **app:** remove o OneSignal ([e8a650f](https://github.com/ggfto/DroidDeck/commit/e8a650f7b91b8fd6a21c9ffbf24e5db3a5750e7b))
* **discovery:** responde com o IP da interface que alcanca o celular ([f523ed4](https://github.com/ggfto/DroidDeck/commit/f523ed40ebbc8eb802e9ec4114ab0546c4f09e98))
* **security:** acoes que executam codigo so sao criadas no PC ([c3214e0](https://github.com/ggfto/DroidDeck/commit/c3214e097acc68e5997d891a9dada6b13d8062ec))
* **security:** cifra os segredos em disco com DPAPI ([9b7c44f](https://github.com/ggfto/DroidDeck/commit/9b7c44fc99f73ff73f4cd8158e9b66d6ea113eed))
* **soundboard:** cache com nome estavel, download limitado e teto de tamanho ([74dab64](https://github.com/ggfto/DroidDeck/commit/74dab64c983ff80ec0978dd19257478ed83bbc88))
* **tuya:** reconecta apos falha no boot e grava o tuya.json de forma atomica ([924cd8f](https://github.com/ggfto/DroidDeck/commit/924cd8fd989fb120acae32b86da077260bbefea5))


### Features

* **app:** tela de boas-vindas que leva ao DroidDeck para Windows ([99c7688](https://github.com/ggfto/DroidDeck/commit/99c76889686fb7fa11e934d54a1240eeb4f43beb))
* **hotkey:** envia teclas com SendInput e aceita a tecla Windows (#) ([15ba488](https://github.com/ggfto/DroidDeck/commit/15ba488c360b214b51583d9f2129399b1bdbe188))

# [1.5.0](https://github.com/ggfto/DroidDeck/compare/v1.4.0...v1.5.0) (2026-08-19)


### Bug Fixes

* **app:** reconecta o SignalR quando a conexao inicial falha ([1b1e812](https://github.com/ggfto/DroidDeck/commit/1b1e812673db4cb76fc61276f4bb755674ce454b))
* **media:** comando do usuario para de ser descartado em silencio ([36ea4d1](https://github.com/ggfto/DroidDeck/commit/36ea4d1d58fc51919561cc46f77bcf8f81c27c99))


### Features

* **mixer:** botoes de volume de dispositivo do Windows ([c0a3f7e](https://github.com/ggfto/DroidDeck/commit/c0a3f7eb34a8cb650973053d1f6f7e18e66052dd))

# [1.4.0](https://github.com/ggfto/DroidDeck/compare/v1.3.1...v1.4.0) (2026-08-18)


### Bug Fixes

* **mixer:** usa o enumerador injetado e preenche nome/icone nos dois caminhos ([ca977dc](https://github.com/ggfto/DroidDeck/commit/ca977dc3fc8073ab5e03b152ada6bbd3014dd707))
* **tests:** destrava a suite, que nao compilava ([12d5b73](https://github.com/ggfto/DroidDeck/commit/12d5b73ce2903cdf66816790047cc7d045517018))


### Features

* **tuya:** botao reflete nivel e cor reais do aparelho ([3841b63](https://github.com/ggfto/DroidDeck/commit/3841b63ae2147d962cbf94484e8594ae946d8ef9))
* **tuya:** controla dispositivos Tuya/Smart Life pelo deck ([3574e5a](https://github.com/ggfto/DroidDeck/commit/3574e5a1944fb496b4b182aa1be510ed83cfc18a))

## [1.3.1](https://github.com/ggfto/DroidDeck/compare/v1.3.0...v1.3.1) (2026-08-04)


### Bug Fixes

* **media:** serializa o acesso WinRT e adiciona timeout e disjuntor ([1f43be4](https://github.com/ggfto/DroidDeck/commit/1f43be43d3dea31073a2cfbc3d7023decc398d74))
* **mixer:** libera os objetos COM do NAudio a cada enumeracao ([72bd159](https://github.com/ggfto/DroidDeck/commit/72bd159e074cc72256ff6f67d315d6ab0feb0fad))
* **rpc:** descarta o CancellationTokenSource de leitura a cada reconexao ([506423e](https://github.com/ggfto/DroidDeck/commit/506423eb0811d479c64ac3cad4833d8729185085))
* **soundboard:** descarta o MMDevice do playback e da listagem de saidas ([8247ca5](https://github.com/ggfto/DroidDeck/commit/8247ca5d130a9caf6923a2d05f8185d31e4258d3))
* **ui:** descarta o bitmap do QR de pareamento ([030020c](https://github.com/ggfto/DroidDeck/commit/030020c904f82532f0fe14b5a7a454203ebf4493))

# [1.3.0](https://github.com/ggfto/DroidDeck/compare/v1.2.1...v1.3.0) (2026-07-21)


### Features

* **soundboard:** adiciona soundboard (MyInstants + soundboard nativa do Discord) ([dee42e5](https://github.com/ggfto/DroidDeck/commit/dee42e531ca219930df8e57ccceee59ef3b8e43c))

## [1.2.1](https://github.com/ggfto/DroidDeck/compare/v1.2.0...v1.2.1) (2026-07-07)


### Bug Fixes

* **app:** nao limpa o campo Secret ao salvar credenciais do Discord ([25a14d3](https://github.com/ggfto/DroidDeck/commit/25a14d33b5cd4bdfbac25a2fd824d69fcde9519c))
* **app:** tela de erro 401/403 oferece 'Refazer pareamento' (nao prende o usuario) ([d950ca6](https://github.com/ggfto/DroidDeck/commit/d950ca68d9df1de9450fa121913a94853b75531e))
* **discord:** reconexao automatica continua (watchdog) + serializa ConnectAsync ([f59ed2e](https://github.com/ggfto/DroidDeck/commit/f59ed2e5a776d19a36ac907d515315d260e33ad0))
* **discord:** renova o token OAuth2 via refresh_token (sem reautorizar toda semana) ([73c26fa](https://github.com/ggfto/DroidDeck/commit/73c26fada2d3bd77472b40c2608df4f80fec2757))
* **discord:** timeout do handshake 5s->10s (READY chegava tarde e falhava) ([492745a](https://github.com/ggfto/DroidDeck/commit/492745ac786ed34637cb4aa2e67d5a3f50f60f3a))
* **discord:** trata opcode do frame IPC (responde PONG, trata CLOSE) ([26a7c51](https://github.com/ggfto/DroidDeck/commit/26a7c5113fe99a559741e0017eeab061de10cee3))
* **ram:** libera ico/bitmap GDI, handles de Process e MMDeviceEnumerator no audio ([5512a2c](https://github.com/ggfto/DroidDeck/commit/5512a2cdb1ac082cb33db14da9523fcbdef40912))
* **robustez:** app - reconexao SignalR indefinida, leak de assinatura, mounted, discovery ([62900ab](https://github.com/ggfto/DroidDeck/commit/62900abdbff6294f9f1a5959bd0a6dbfc3cb4ed4))
* **robustez:** backend - discovery resiliente, mixer sem 500, OBS hello, limpeza ([38501ae](https://github.com/ggfto/DroidDeck/commit/38501ae4aad228392510e879581b41b7cb57f6d0))
* **security:** nao vaza a API key em log nem no dialogo de debug do app ([f5ca4ee](https://github.com/ggfto/DroidDeck/commit/f5ca4ee5b7340863aa65354f5fd45484af900802))
* **security:** restringe CORS a loopback/LAN e blinda /api/pairing/local-key contra fetch cross-site ([fce4172](https://github.com/ggfto/DroidDeck/commit/fce41725d6dc3d5051a63bded68850cc8384947a))
* **security:** valida profile.Id contra path traversal ([f98ce35](https://github.com/ggfto/DroidDeck/commit/f98ce354f1b86d95f1a1de04276eae95ad852e91))


### Performance Improvements

* **ram:** cacheia nomes de instancia da GPU e libera counters no shutdown ([d7b612e](https://github.com/ggfto/DroidDeck/commit/d7b612eb09b923539049b1aaa7273314a16093f9))
* **ram:** so faz poll/broadcast com clientes conectados e mede midia a cada 3s ([24f4c67](https://github.com/ggfto/DroidDeck/commit/24f4c67b2cf6c1062d62027165ed91f829bdaeea))

# [1.2.0](https://github.com/ggfto/DroidDeck/compare/v1.1.0...v1.2.0) (2026-06-05)


### Bug Fixes

* **media:** nao cachear o session manager WinRT (RPC_E_WRONG_THREAD) ([4ea7945](https://github.com/ggfto/DroidDeck/commit/4ea79456164e2fe0049576342e64cd7a7c3682be))


### Features

* **media:** controle de midia no deck (play/pause, proxima, anterior, parar) ([2289b33](https://github.com/ggfto/DroidDeck/commit/2289b33fdab57b30050ba0c57324e74ca659d567))
* **media:** play/pause do deck reflete o estado (poller de midia ao vivo) ([3430093](https://github.com/ggfto/DroidDeck/commit/3430093e19550d3c935077220fb15012b216cbef))
* **obs:** controle do OBS via obs-websocket (cenas, gravação, stream) ([88ef320](https://github.com/ggfto/DroidDeck/commit/88ef3202eb963622c096464ff6adb30f5fdb0130))

# [1.1.0](https://github.com/ggfto/DroidDeck/compare/v1.0.0...v1.1.0) (2026-06-03)


### Bug Fixes

* **backend:** em dev servir wwwroot do diretorio atual, nao a copia velha de bin/ ([fa5533f](https://github.com/ggfto/DroidDeck/commit/fa5533f15dcfcdbd6cd239dacef2391c6997b4fd))
* **web:** desliga service worker (sem cache velho no navegador) + titulo DroidDeck ([8a7dc6c](https://github.com/ggfto/DroidDeck/commit/8a7dc6cef5345710e4e8290000b9c16cff9ae0e0))


### Features

* **audio:** junta saidas e entradas numa tela so (split deitado, empilhado em pe) ([76fca67](https://github.com/ggfto/DroidDeck/commit/76fca677e8f2da428a7be60822247713d31f0f35))
* **audio:** modo em pe vira scroll continuo (em vez de split 50/50) ([ddf4f15](https://github.com/ggfto/DroidDeck/commit/ddf4f15cbe0f71b42ff7fca293bed36ce728b63b))
* **discord:** config no web mais visivel (icone no topo) + largura desktop ([de20e73](https://github.com/ggfto/DroidDeck/commit/de20e731ab52c9327d96bb6101dd882f6dbab642))
* **discord:** tela de configuracao no app/web + aviso quando nao configurado ([06b03a5](https://github.com/ggfto/DroidDeck/commit/06b03a565c04e64dd3c2c7735b46965af4ce30a8))
