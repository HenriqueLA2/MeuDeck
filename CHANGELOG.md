# Versões

O que está escrito aqui para cada versão aparece na página dela em [Releases](https://github.com/HenriqueLA2/MeuDeck/releases). Cada parágrafo fica em uma linha só, porque lá as quebras de linha aparecem.

## 1.3.1

Silenciar a captura de um jogo, de uma janela ou de um navegador agora funciona, ou diz o que falta. Esta versão também traz [tudo o que chegou na 1.3.0](https://github.com/HenriqueLA2/MeuDeck/blob/main/CHANGELOG.md#130): live, microfone, volume e os modos Spotify e YouTube.

- **Só o que funciona na lista:** o OBS aceita silenciar essas fontes mesmo quando o som delas não passa por ali. A tecla era oferecida, parecia funcionar e não mudava nada. Agora o **+** só mostra o que tem som separado e diz qual opção marcar no OBS para ter as outras.
- **Teclas que você já tinha criado:** ficam apagadas, dizem o que falta quando você toca e acendem sozinhas assim que a opção é marcada.
- **Áudio do desktop:** ao silenciar um jogo, o celular avisa se o som dele continua saindo por ali.
- **Webcam sem microfone:** o celular avisa que não há o que silenciar.
- **Avisos longos** ficam mais tempo na tela.

O guia mostra o [passo a passo no OBS](https://github.com/HenriqueLA2/MeuDeck#silenciar-só-um-jogo-uma-janela-ou-um-navegador).

**Para atualizar:** no ícone ao lado do relógio, clique em **Sair**, salve o `MeuDeck.exe` novo no lugar do antigo e abra. PIN, celulares e teclas continuam. **Para instalar** pela primeira vez, siga o [passo a passo](https://github.com/HenriqueLA2/MeuDeck#instalar).

## 1.3.0

O celular agora cuida também da live, do microfone, do volume e do YouTube.

- **Modos Spotify e YouTube:** a tecla **Modo** escolhe de quem cuidam as teclas de tocar, avançar e voltar. No modo YouTube, elas ficam vermelhas e controlam o vídeo do navegador.
- **Volume:** duas teclas mudam só o volume do Spotify ou do navegador, e mostram em quanto ele está.
- **Spotify fechado:** a tecla de tocar abre o programa já com música.
- **Live e gravação:** teclas para começar e encerrar no OBS, com o tempo no ar. Encerrar pede um segundo toque, e a live também para começar.
- **Microfone:** uma tecla silencia no OBS e avisa quando ele está mudo.
- **No ar:** a barra de baixo do painel mostra que há uma live ou uma gravação em andamento, mesmo sem uma tecla para isso.
- As teclas de volume e de modo aparecem sozinhas junto das do Spotify. As do OBS ficam no **+**, em **Controles do OBS**.

O painel passa a ser guardado em outro arquivo. Se você voltar para uma versão anterior, encontra o painel como ele era antes desta.

**Para atualizar:** no ícone ao lado do relógio, clique em **Sair**, salve o `MeuDeck.exe` novo no lugar do antigo e abra. PIN, celulares e teclas continuam. **Para instalar** pela primeira vez, siga o [passo a passo](https://github.com/HenriqueLA2/MeuDeck#instalar).

## 1.2.0

Agora dá para voltar atrás dias depois, levar o painel para outro PC e saber quando sai uma versão nova.

- **Cópias de segurança:** antes de uma mudança, o MeuDeck guarda sozinho como o painel estava. Escolha uma data e volte a ela, ou salve em um arquivo e abra em outro PC.
- **Versão nova:** o programa avisa quando sai uma e mostra de onde baixar. Para isso, pergunta ao GitHub uma vez por dia, sem dizer nada sobre você. Dá para desligar na janela.
- **Segurar para editar:** nos Ajustes do celular, dá para desligar isso e não abrir a edição sem querer no meio de uma live.
- Segurar um lugar vazio do painel também abre a edição.
- Um toque um pouco mais demorado em uma tecla podia não fazer nada em alguns celulares. Agora ela sempre age.
- O guia diz o que é preciso para usar, como conferir o arquivo baixado e o que fazer com antivírus, VPN e roteador.
- O programa não precisa mais extrair nada para a pasta temporária ao abrir.

Se você ainda usa a 1.0.0, esta versão traz também as [correções da 1.1.0](https://github.com/HenriqueLA2/MeuDeck/blob/main/CHANGELOG.md#110).

**Para atualizar:** no ícone ao lado do relógio, clique em **Sair**, salve o `MeuDeck.exe` novo no lugar do antigo e abra. PIN, celulares e teclas continuam. **Para instalar** pela primeira vez, siga o [passo a passo](https://github.com/HenriqueLA2/MeuDeck#instalar).

## 1.1.0

Reconectar ficou mais fácil, e o MeuDeck protege melhor o que você montou. Quem usa a 1.0.0 deve atualizar.

**Mais fácil de usar**
- O QR code já leva o PIN: aponte a câmera e o painel abre conectado.
- Sem conexão, o painel diz o motivo certo e mostra o que fazer. Quando o Chrome esquece a sua confirmação, basta tocar em **Reconectar**.
- O PC avisa quando entra em uma rede ainda não permitida ou quando o endereço dele muda, mesmo com a janela fechada.
- Com o PC desligado, a tela do celular volta a apagar depois de cinco minutos.
- Desmarcar um aplicativo pede confirmação, e marcar de novo devolve as teclas como estavam.
- Ligar um cabo ou uma VPN no PC não derruba mais o celular que está no Wi-Fi.

**Corrigido**
- A partir da segunda, uma tecla nova entrava na penúltima posição da página.
- Um arquivo em uso por outro programa na hora de abrir, como um antivírus, podia custar as últimas mudanças ou o painel inteiro.
- Com o disco do PC cheio, nenhum celular conectava, e o PIN certo aparecia como errado.
- Abrir por engano uma versão antiga podia apagar o painel feito em uma mais nova.

**Mais seguro**
- Um celular removido deixa de ser obedecido na mesma hora, mesmo que tente segurar a conexão.
- Um aparelho só não consegue mais ocupar todas as conexões do painel.

**Para atualizar:** no ícone da bandeja, clique em **Sair**, salve o `MeuDeck.exe` novo no lugar do antigo e abra. PIN, celulares e teclas continuam. **Para instalar** pela primeira vez, siga o [passo a passo](https://github.com/HenriqueLA2/MeuDeck#instalar).

## 1.0.0

A primeira versão pública. O MeuDeck transforma um celular Android em um painel de botões que controla um PC com Windows 11 pelo Wi-Fi de casa.

- **Celular sem instalar nada:** o painel abre no navegador, com QR code e PIN. Tem tela cheia, reconexão automática e tela sempre acesa.
- **Spotify:** tocar, pausar, próxima e anterior, com a capa e o nome da música.
- **OBS:** troca de cena, com destaque para a que está no ar. As teclas acompanham as cenas do OBS.
- **Aplicativos:** abre ou, se já estiver aberto, traz a janela para a frente.
- **Do seu jeito:** teclas e páginas são criadas, editadas e arrastadas no próprio celular.
- **Seguro:** só rede local, só nas redes que você permitir e só ações cadastradas no PC.
- **Discreto:** fica na bandeja e pode iniciar com o Windows.

**Para instalar:** baixe o `MeuDeck.exe` abaixo, guarde em uma pasta fixa e abra. Se aparecer "O Windows protegeu o computador", clique em **Mais informações** e em **Executar assim mesmo**: o programa não tem uma assinatura digital paga. O [passo a passo completo](https://github.com/HenriqueLA2/MeuDeck#instalar) está na página do projeto.
