# Perfis

Um **perfil** é uma página de botões. No celular, arraste para os lados para trocar de perfil; o app
abre no último perfil que você usou. Um botão **Abrir perfil** pode abrir outro perfil em tela cheia
ou como uma **pasta popup estilo Android** por cima da grade (veja [Pastas popup](#popup-folders) e
[Botões e ações](actions.md#open-profile-and-back)), e o **Voltar** do Android fecha a pasta.

O botão **Perfil** (ícone de ajustes) na barra do deck abre o nome e a troca automática do perfil.
No configurador do PC, o mesmo diálogo abre pelo lápis no topo da grade.

## Pastas popup (estilo Android) { #popup-folders }

Dentro da ação **Abrir perfil**, você pode escolher o **Conteúdo da pasta** para transformar qualquer
botão numa pasta flutuante por cima da grade (fecha tocando fora ou pelo botão `×`):

- **Pasta de botões (perfil):** aponta para qualquer perfil existente. Com **Abrir como popup (estilo
  pasta)** ligado, o botão fechado na grade mostra a **prévia 2×2** dos quatro primeiros botões daquela
  pasta (cores e ícones) e, ao tocar, abre os botões num painel flutuante — sem precisar de botão
  **Voltar**. Dá para escolher se o popup fecha sozinho após tocar num botão ou permanece aberto para
  vários toques, além de ter um botão no topo para expandir a pasta em tela cheia.
- **Áudio e volumes de apps:** abre os dispositivos de saída e entrada do Windows já expandidos com
  volume geral, mudo e o slider individual de cada app tocando som (com filtro opcional para mostrar
  todos, só saídas ou só entradas).
- **Mídia (tocando agora):** mostra capa, faixa/artista ao vivo, controles de reprodução (anterior,
  play/pause, próxima, parar) e o volume do dispositivo principal e dos apps.
- **Controles da câmera:** preview ao vivo da câmera do celular, FPS, status da câmera virtual
  `DroidDeck Camera`, ligar/desligar transmissão, trocar câmera (frontal/traseira) e ativar/desativar
  o filtro de privacidade.
- **Controles do OBS:** cenas (com destaque de Programa/Preview), gravar, pausar gravação, ao vivo,
  câmera virtual, replay buffer e salvar replay — além do botão para conectar ao OBS.

Botões **Abrir perfil** antigos (sem a opção de popup marcada) continuam abrindo o perfil em tela
cheia como antes.

## Botões grandes deformáveis { #deformable-buttons }

Botões que ocupam mais de uma casa (como `2×2` ou `3×2`) cedem automaticamente o quadrante quando você
arrasta outro botão por cima de uma das casas deles — assumindo formato em L (ou o recorte contíguo que
sobrar) **apenas em memória**, sem alterar o tamanho salvo do botão grande. Assim que o botão de cima
for movido ou removido, o botão grande volta sozinho ao retângulo original.

## Trocar de perfil pelo app em foco { #auto-switch }

Em **Perfil → Abrir com o app em foco**, liste os programas que trazem este perfil para a frente.
Quando um deles ganha o foco no PC, o deck vai para o perfil sozinho; quando o foco vai para outro
programa, o deck volta para onde estava.

- Use o nome do processo, sem `.exe`: `obs64`, `Code`, `chrome`, `Photoshop`. O diálogo sugere os
  programas que estão abertos no PC agora.
- Se você trocar de página com o dedo enquanto um perfil automático está na tela, o deck não volta
  sozinho depois.
- Para desligar a troca automática num celular, use **Configuração → Aparência → Seguir o app em foco**.

## Backup { #backup }

O backup é um arquivo `.droiddeck` com todos os perfis, incluindo as imagens dos botões, e os
[temas](appearance.md#theme-files) instalados. Os [pacotes de ícones](actions.md#icon-packs) instalados
não entram; os ícones que já estão nos botões, sim.

- **No configurador do PC**: **Exportar backup** e **Importar backup**, na barra lateral.
- **No celular**: **Configuração → Exportar backup do deck** abre o compartilhamento do Android
  (Drive, e-mail, "Salvar em arquivos"…). Para importar, use o configurador no PC.

Importar adiciona os perfis do arquivo. Um perfil que já existe (o mesmo perfil, de um backup
anterior) é substituído pela versão do arquivo; os outros ficam como estão. Os botões **Abrir perfil**
continuam apontando para as pastas certas.

Para compartilhar um perfil só, ou trazer um do Stream Deck da Elgato, veja
[Importar e compartilhar](import-share.md).

!!! info "Backups com ações privilegiadas"
    Um backup com botões de atalho de teclado, abrir programa ou requisição HTTP só pode ser
    importado pelo configurador no PC, pela mesma regra de segurança dos botões.

## Sem conexão com o PC { #offline }

O celular guarda o último deck que recebeu. Se o PC estiver desligado ou fora da rede, o app abre
esse deck na hora, com o aviso **PC desconectado**, e os botões avisam que o PC não respondeu. Quando
a conexão volta, o deck é recarregado sozinho.

## Vários PCs { #pcs }

Um celular pode controlar mais de um PC. Para acrescentar outro, pareie com o QR dele (ou digite o
IP) em **Configuração**: ele entra na lista **PCs pareados**, com o nome do Windows.

- Para trocar, toque no PC na lista, ou use o ícone de computador na barra do deck (aparece com dois
  ou mais PCs).
- Cada PC tem o seu deck, as suas integrações e o seu deck guardado para o [modo offline](#offline).
- No menu de cada PC: **Renomear** e **Esquecer este PC**.

## Modo de edição

No celular, segurar um botão abre o editor. Num botão que tem uma ação de **toque longo**, segurar
executa a ação; para editá-lo, toque no **lápis** da barra do deck (modo de edição): enquanto ele
estiver ligado, um toque em qualquer botão abre o editor.
