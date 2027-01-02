# MeuDeck

Transforma um celular Android em um painel de botões que controla um PC com Windows 11 pelo Wi-Fi de casa.
No PC, um único `.exe` na bandeja do sistema. No celular, só o navegador. É uma alternativa gratuita e de código
aberto a um Stream Deck.

**[Baixar o MeuDeck](https://github.com/HenriqueLA2/MeuDeck/releases/latest/download/MeuDeck.exe)** para Windows 11,
ou ver [o que mudou em cada versão](https://github.com/HenriqueLA2/MeuDeck/releases).

![O painel no celular: à esquerda, no meio de uma live; à direita, sendo organizado](docs/painel.webp)

- **Spotify e YouTube:** tocar, pausar, avançar, voltar e volume, com a capa e o nome do que está tocando.
- **OBS:** cenas, live, gravação e microfone, com sinal do que está no ar e há quanto tempo.
- **Aplicativos:** abre ou, se já estiver aberto, traz a janela para a frente.
- **Do seu jeito:** teclas e páginas são criadas, editadas e arrastadas no próprio celular. O painel tem
  [seis temas](#temas) e mais um, que você monta com uma cor ou uma foto sua.

**Você precisa de:**

- um PC com Windows 11 de 64 bits;
- um celular com Android 10 ou mais novo e o Chrome atualizado. Em iPhone, não foi testado;
- os dois no mesmo roteador. O PC pode estar no Wi-Fi ou no cabo;
- uma confirmação de administrador no PC, só na primeira vez, para o firewall.

*In English: MeuDeck turns an Android phone into a Stream Deck-style button panel for Windows 11, over your home
Wi-Fi, with OBS scenes, streaming, recording and mic mute, Spotify, YouTube and app launching. The interface is in
Brazilian Portuguese.*

## Instalar

1. [Baixe o `MeuDeck.exe`](https://github.com/HenriqueLA2/MeuDeck/releases/latest/download/MeuDeck.exe), guarde em
   uma pasta fixa, como **Documentos**, e abra. Se o navegador segurar o arquivo, escolha **Manter**.
2. Se aparecer "O Windows protegeu o computador", clique em **Mais informações** e em **Executar assim
   mesmo**. O aviso vem porque o programa não tem uma assinatura digital paga. Para ter certeza de que o arquivo é
   o verdadeiro, veja [como conferir](#conferir-o-arquivo).
3. Clique em **Permitir nesta rede**. O Windows pede uma confirmação, só desta vez.
4. No celular, no mesmo Wi-Fi, aponte a câmera para o QR code e abra o link.
5. O Chrome avisa que a conexão não é particular. Toque em **Avançadas** e no link para continuar.

O painel abre já conectado, porque o QR code leva o PIN. Quem digita o endereço à mão precisa digitar o PIN
também.

![A janela do MeuDeck no PC, com o QR code, os celulares autorizados e a situação do OBS](docs/janela.webp)

O aviso do Chrome aparece porque o certificado é criado pelo seu próprio PC, e volta mais ou menos uma vez por
semana. Para tirá-lo de vez e instalar o painel como app, abra **Ajustes** no painel e siga **Remover o aviso do
Chrome**.

Para não precisar abrir o MeuDeck todo dia, marque **Iniciar com o Windows** na janela dele. Ele passa a abrir
sozinho, direto na bandeja.

## Organizar as teclas

Segure uma tecla no celular, ou abra **Ajustes** e **Editar o painel**. Se você usa o painel no meio de uma live,
pode desligar **Segurar para editar**, nos Ajustes: assim, a edição só abre por lá. Durante a edição:

- **Mover:** segure a tecla e arraste. Para outra página, leve-a até a aba ou até a borda da tela.
- **Mudar:** toque na tecla para escolher o nome, o ícone, a cor, a ação e a posição.
- **Criar:** toque no **+** e escolha o que a tecla faz.
- **Excluir:** arraste a tecla até a faixa vermelha, embaixo. O aviso que aparece permite desfazer.
- **Páginas:** o **+** ao lado das abas cria uma. Toque na aba da página aberta para mudar o nome ou a ordem,
  ou para excluí-la.

As teclas e as páginas ficam guardadas no PC, e todos os celulares veem as mesmas.

## Temas

Nos **Ajustes** do painel, toque em **Tema** e escolha. Ele muda na hora, em todos os seus celulares, e vai junto nas
cópias de segurança.

![Os seis temas: Preto, Branco, Pôr do sol, Fogueira, Blocos e Futuro](docs/temas.webp)

A cor que você escolheu para cada tecla continua valendo: o tema só a ilumina do próprio jeito. Cada um também tem a sua
forma de mostrar o que está no ar, ligado ou desligado.

Depois de cinco minutos sem toque, o cenário escurece, e as teclas continuam acesas. É que uma imagem clara, parada por
horas, pode marcar telas OLED. O **Preto** é o que gasta menos bateria, porque nessas telas o preto fica apagado.

### O seu próprio tema

Em **Personalizado**, monte o seu: uma cor ou uma foto do celular no fundo, e teclas quadradas, arredondadas ou
redondas. Os textos se ajustam ao fundo escolhido, para continuar dando para ler. Uma foto em pé aproveita melhor a
tela.

![A tela de montar o tema, um painel com uma foto e teclas redondas e outro com uma cor e teclas quadradas](docs/personalizado.webp)

A foto fica só no seu PC e nos seus celulares. Antes de sair do celular, ela é reduzida e perde os dados da câmera,
como o lugar em que foi tirada. Para tirá-la do painel, escolha uma cor.

## Cópias de segurança

Antes de uma mudança nas teclas, nas páginas ou nos aplicativos, o MeuDeck guarda sozinho como o painel estava, no
máximo uma vez a cada dez minutos. Trocar só o tema não gera cópia. Para voltar atrás, clique em **Cópias de
segurança**, na janela ou no menu do ícone, escolha a data e clique em **Restaurar**. O painel de agora também fica
guardado, então dá para desistir.

Para levar o painel a outro PC, use **Salvar em um arquivo** e, no outro, **Abrir um arquivo**. Vão as páginas, as
teclas e os aplicativos. PIN, celulares e redes ficam de fora: cada PC tem os seus. Antes de passar o arquivo a
alguém, saiba que ele mostra em que pasta fica cada aplicativo, e algumas têm o nome da sua conta do Windows. Se você
montou um tema com uma foto, ela também vai. E uma foto que você tirou do painel continua nas cópias feitas antes disso,
na pasta de dados.

## Spotify e YouTube

As teclas **Anterior**, **Tocar**, **Próxima** e as de volume cuidam de um lugar por vez. A tecla **Modo** escolhe qual:

- **Modo Spotify:** só o aplicativo do Spotify, mesmo que um vídeo esteja tocando no navegador. Se ele estiver fechado,
  **Tocar** o abre já com música.
- **Modo YouTube:** o que estiver tocando fora do Spotify, como um vídeo em qualquer navegador. As teclas ficam
  vermelhas.

O modo continua valendo depois de reiniciar o PC. A tecla de tocar mostra a capa e o nome do que está tocando. Se
preferir o seu próprio nome e a sua cor, troque a ação dela por **Tocar ou pausar, sem a capa**.

As de volume mudam só o do Spotify ou, no modo YouTube, o do navegador inteiro. O do PC fica como está.

O YouTube não oferece ao Windows um jeito de trocar de vídeo. Por isso, **Próxima** pula para o fim, e o site segue para
o seguinte: funciona em uma lista ou com a reprodução automática ligada. **Anterior** volta ao começo do vídeo. No
YouTube Music, as duas trocam de música na hora.

## OBS

Cada cena do OBS ganha uma tecla no painel, na mesma ordem. A que está no ar fica em luz plena, com um
sinal vermelho. Cena nova ganha uma tecla na hora, e cena apagada sai do painel. É preciso ter o OBS 28 ou
mais novo e ligar o servidor dele uma vez:

1. No OBS, abra **Ferramentas** e **Configurações do servidor WebSocket**.
2. Marque **Ativar servidor WebSocket** e clique em **OK**.

A senha não precisa ser digitada: o MeuDeck lê a configuração do próprio OBS, sem alterar nada nela. Se
o OBS estiver em modo portátil, que guarda a configuração em outra pasta, o MeuDeck não o encontra sozinho: no menu
do ícone, ao lado do relógio, abra **Configurar OBS** e informe a porta e a senha.

### Live, gravação e microfone

No **+** do painel, em **Controles do OBS**, há teclas para começar e encerrar a live, gravar e silenciar o microfone ou
qualquer outra fonte com som.

- **Segundo toque:** a live pede para começar e para encerrar; a gravação, só para encerrar. Assim, ninguém entra ou sai
  do ar sem querer.
- **Tempo:** a tecla mostra há quanto tempo está no ar. A barra de baixo também, mesmo que você não tenha a tecla.
- **Microfone:** com som, a tecla fica acesa. Mudo, ela apaga e avisa.

A live vai para onde o OBS já estiver configurado. O MeuDeck não pede nem lê a sua chave de transmissão.

### Silenciar só um jogo, uma janela ou um navegador

De fábrica, o OBS junta o som do PC inteiro em **Áudio do desktop**. A captura de um jogo traz só a imagem, e silenciá-la
não muda nada. Por isso, ela só aparece na lista do **+** depois que você separa o som dela, no OBS:

1. Em **Fontes**, dê dois cliques na captura e marque **Captura de áudio (BETA)**, que existe a partir do OBS 30.1. Em um
   **Navegador**, a opção é **Controlar áudio via OBS**.
2. Para um jogo ou uma janela, silencie o **Áudio do desktop** no **Mixer de áudio**. Senão, o mesmo som entra por dois
   caminhos, e fechar um não basta. Se você esquecer, o celular avisa.
3. Com o **Áudio do desktop** mudo, os outros programas também saem da live. Para manter um deles, como o de uma conversa
   por voz, adicione a fonte **Captura de áudio de aplicativo (BETA)** e escolha-o.

## Aplicativos

Na janela do MeuDeck, clique em **Escolher aplicativos** e marque os que o celular pode abrir. Cada um vira
uma tecla no painel, com o próprio ícone.

Tocar abre o aplicativo ou, se ele já estiver aberto, traz a janela dele para a frente. Enquanto está
aberto, a tecla fica acesa e com um traço embaixo, como na barra de tarefas. Para um programa que não está
no Menu Iniciar, use **Adicionar outro programa**.

Desmarcar um aplicativo tira as teclas dele do painel. Se foi sem querer, marque de novo antes de fechar o
MeuDeck: elas voltam com o nome, a cor e o lugar que tinham.

## Atualizar

Quando sai uma versão nova, o MeuDeck avisa e mostra de onde baixar. Para saber disso, ele pergunta ao GitHub uma vez
por dia; se preferir, desmarque **Avisar quando sair versão nova** na janela. Para trocar o arquivo:

1. No ícone ao lado do relógio, às vezes atrás da setinha **^**, clique com o botão direito e em **Sair**.
2. Salve o `MeuDeck.exe` novo no lugar do antigo, com o mesmo nome, e abra. O aviso "O Windows protegeu o computador"
   pode voltar, porque o arquivo é outro.

PIN, celulares, teclas e páginas continuam. O painel aberto no celular se atualiza sozinho.

### Conferir o arquivo

A página de cada [versão](https://github.com/HenriqueLA2/MeuDeck/releases) mostra, ao lado do `MeuDeck.exe`, um código
que começa com `sha256:`. Ele só é igual ao do seu arquivo se nem um byte tiver mudado; maiúsculas e minúsculas não
fazem diferença. Para ver o seu, clique com o botão direito em um espaço vazio da pasta do arquivo, escolha **Abrir no
Terminal** e digite:

```
Get-FileHash MeuDeck.exe
```

O `.exe` publicado é gerado pelo próprio GitHub, a partir do código desta página, e só depois de passar em todos os
testes.

## Remover

1. Na janela do MeuDeck, desmarque **Iniciar com o Windows**.
2. No menu do ícone, ao lado do relógio, clique em **Abrir pasta de dados** e depois em **Sair**. Volte uma pasta e
   apague a `MeuDeck`. Apague também o `MeuDeck.exe`.
3. Em **Segurança do Windows**, **Firewall e proteção de rede**, **Permitir um aplicativo pelo firewall**, clique em
   **Alterar configurações** e remova **MeuDeck (painel no celular)**.
4. No celular, desinstale o MeuDeck como qualquer app, se você o pôs na tela inicial. Se instalou o certificado,
   remova-o nas configurações de segurança do Android, em **Credenciais confiáveis**, aba **Usuário**.

## Se algo não funcionar

| O que acontece | O que fazer |
| --- | --- |
| O antivírus reclama do `MeuDeck.exe` | É comum com programas novos e sem assinatura paga. [Confira o arquivo](#conferir-o-arquivo) e, se o código for igual, marque-o como confiável no antivírus. |
| O MeuDeck não abre com o Windows | Veja se ele não está desligado em **Configurações**, **Aplicativos**, **Inicialização**. Se você mudou o `.exe` de pasta, abra-o uma vez no lugar novo. |
| As teclas do Spotify ficam apagadas | Veja se a tecla **Modo** está no Spotify. Depois, toque em **Tocar**: sem uma primeira música, o Windows não o enxerga. Se continuar, ative nas configurações dele a sobreposição das teclas de mídia. |
| As teclas ficam apagadas no modo YouTube | Comece um vídeo no navegador. Antes disso, o Windows não sabe que ele existe. |
| **Próxima** não troca o vídeo do YouTube | Ligue a reprodução automática do YouTube ou use uma lista: a tecla só leva o vídeo até o fim. |
| As teclas de volume ficam apagadas | O programa precisa ter feito algum som. Toque algo e espere alguns segundos. |
| A live ou a gravação não começa | O celular diz o que houve, e o aviso do OBS fica na tela do PC. Confira o site e a chave de transmissão ou, na gravação, o espaço livre no disco. |
| A tecla de silenciar um jogo ou uma janela fica apagada, ou não está na lista | O som ainda não está separado no OBS. [Veja como fazer](#silenciar-só-um-jogo-uma-janela-ou-um-navegador). |
| As cenas do OBS não aparecem | Veja a parte **OBS Studio** na janela do MeuDeck: ela diz o que falta. |
| Uma cena do OBS fica apagada | O OBS está fechado, ou a cena é de outra coleção de cenas. Se ela não existe mais em nenhuma, exclua a tecla pelo celular. |
| Excluí uma tecla e quero de volta | Toque em **Desfazer** logo em seguida. Depois disso, volte a uma das **Cópias de segurança**, ou crie outra com a mesma ação. |
| O cenário do tema ficou escuro | É o descanso da tela, depois de cinco minutos sem toque, ou o painel está sem conexão. Toque em qualquer lugar. |
| O painel não abre a minha foto | O celular pode guardar fotos em HEIC, um formato que o Chrome não abre. Tire um print dela e escolha o print. |
| A edição abre sem querer | Nos Ajustes do painel, desligue **Segurar para editar**. |
| Um aplicativo abre atrás das outras janelas | Acontece se você clicar em outra janela enquanto ele carrega. Toque de novo na tecla. |
| O firewall é pedido de novo | A liberação vale para o arquivo naquela pasta. Se o `.exe` mudou de lugar ou de nome, libere outra vez. |
| O painel diz que o Chrome esqueceu a sua confirmação | Toque em **Reconectar** e siga os passos: o PIN não é pedido. Acontece a cada semana, até você **Remover o aviso do Chrome**, nos Ajustes. |
| O painel está sem conexão | Toque em **O que fazer?**, que aparece depois de alguns segundos. Ele lista o que conferir. |
| O celular não conecta em outro Wi-Fi | Cada rede precisa ser permitida. Com o PC nela, abra a janela do MeuDeck e clique em **Permitir nesta rede**. |
| O celular não abre o endereço | Confira se ele está no mesmo Wi-Fi, e não em uma rede de convidados ou nos dados móveis. Desligue a VPN, no celular e no PC. Se o seu antivírus tem o próprio firewall, libere o MeuDeck nele. Alguns roteadores têm uma opção que isola os aparelhos uns dos outros: ela precisa estar desligada. |
| Android 17 com o Chrome | Nas permissões do Chrome, libere **Dispositivos por perto**. |
| O endereço do PC mudou | O PC avisa. Leia o QR code de novo, sem precisar do PIN. Reservar o endereço (IP) no roteador evita isso. |
| "O seu painel foi guardado por uma versão mais nova" | Você abriu um `MeuDeck.exe` antigo. Nada se perdeu: abra o mais novo. |
| Outra coisa | [Abra um chamado](https://github.com/HenriqueLA2/MeuDeck/issues) e conte o que aconteceu. No menu do ícone na bandeja, **Copiar diagnóstico** junta os detalhes técnicos. Leia antes de colar: ele mostra o nome e os endereços da sua rede, os nomes dos seus celulares e os aplicativos do painel. |

## Segurança

- **Só nas redes que você permitir.** Nas outras, como o Wi-Fi de um café, o servidor nem abre para fora
  do PC. O Windows pode continuar tratando a rede como pública, que é o recomendado.
- **Só rede local.** O firewall e o próprio servidor recusam quem não está na mesma sub-rede.
- **PIN com bloqueio.** Depois de cinco erros, a espera entre tentativas cresce até 15 minutos. O QR code leva
  o PIN em uma parte do link que o navegador não envia pela rede. O celular troca o PIN por uma chave própria,
  que pode ser removida na janela do PC: ele deixa de ser obedecido na mesma hora. O PIN muda junto, porque o
  antigo fica no histórico do navegador de quem leu o código. Quando um celular novo entra ou alguém erra o PIN
  várias vezes, o PC avisa.
- **Só ações cadastradas.** O celular envia o identificador de um botão. O que ele executa está no PC,
  e não existe um tipo de ação para comandos livres.
- **Editar não abre brechas.** Ao montar uma tecla, o celular escolhe em uma lista de ações oferecida pelo PC
  e devolve só o código da escolhida. O PC confere cada mudança antes de gravar.
- **Só aplicativos da sua lista.** A lista é feita no PC e fica em um arquivo separado dos botões. O celular
  não consegue mudá-la nem saber onde os programas estão.
- **Foto é só foto.** Só um celular autorizado manda a foto do tema, e ela é o único arquivo que o PC aceita dele, com
  até 3 MB. O PC a guarda e a devolve aos seus celulares, sem abri-la.
- **OBS só pelo PC.** Quem fala com o OBS é o MeuDeck, dentro do próprio PC. O celular não recebe a senha
  dele nem a chave da live.
- **Certificado restrito.** A autoridade criada pelo MeuDeck só vale para endereços de rede local.
  Mesmo que a chave vazasse, não serviria para imitar um site.

O programa roda sem privilégios de administrador; só a liberação no firewall os pede, uma vez. Os dados ficam
em `%AppData%\MeuDeck`. O PIN, as chaves e a senha do OBS, se você a digitar, são criptografados com a conta
do Windows.

**Nada do que você faz sai da sua rede.** A única conversa com a internet é a pergunta diária ao GitHub, para saber
qual é a última versão. Ela abre a mesma página que qualquer visitante abriria, sem dizer nada sobre você, o seu PC
ou o seu painel, e pode ser desligada na janela.

## Desenvolvimento

Requer o SDK do .NET 10. O app de Windows também compila no Linux e no macOS.

```
dotnet publish src/MeuDeck.App -c Release -o out   # gera out/MeuDeck.exe
dotnet test tests/MeuDeck.Tests                    # núcleo e servidor
dotnet run --project tests/MeuDeck.DevHost         # servidor sem a parte do Windows
```

Os testes do painel usam um celular simulado e precisam também do Node 22 ou mais novo:

```
dotnet build tests/MeuDeck.DevHost
cd tests/panel
npm ci
npx playwright install chromium
npm test
```

| Pasta | Conteúdo |
| --- | --- |
| `src/MeuDeck.Core` | Servidor HTTPS, segurança, configuração e o painel em `wwwroot`. Roda em qualquer sistema. |
| `src/MeuDeck.App` | O que só existe no Windows: bandeja, janelas, firewall, início com o sistema, abertura de aplicativos e criptografia da conta. |
| `tools` | O que desenha os cenários dos temas. |
| `tests` | Testes automáticos. O `windows/smoke.ps1` testa o `.exe` em um Windows de verdade, com o OBS e o Edge de verdade. No lugar do Spotify, do YouTube e do site de lives, há imitações. |

Para publicar uma versão, mude o número em `Directory.Build.props`, descreva o que mudou em `CHANGELOG.md` e, no
GitHub, abra **Actions**, **Testes**, **Run workflow** e marque a opção de publicar. Depois de passar em todos os
testes, o `.exe` vai para Releases.

## Licença

O MeuDeck é distribuído sob a [licença MIT](LICENSE): você pode usar, modificar e distribuir, desde que mantenha o
aviso de autoria.

O painel usa a fonte [B612](https://b612-font.com) e, nos temas, Barlow Condensed, EB Garamond, Pixelify Sans e Rajdhani
(todas com licença OFL), além dos ícones [Lucide](https://lucide.dev) (licença ISC). O programa inclui o [QRCoder](https://github.com/Shane32/QRCoder) e o .NET (licença MIT), e partes do
SDK do Windows. Os textos completos estão em `src/MeuDeck.Core/wwwroot/licenses.txt` e no painel, em **Ajustes**.

Este é um projeto independente. Stream Deck é marca da Elgato; Spotify, OBS, Windows e Android são marcas dos
respectivos donos, que não têm relação com ele.
