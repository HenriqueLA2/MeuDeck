# MeuDeck

Transforma um celular Android em um painel de botões que controla um PC com Windows 11 pela rede
local. No PC, um único `.exe` na bandeja do sistema; no celular, só o navegador.

> Em desenvolvimento. A conexão e o Spotify estão prontos. OBS, aplicativos e a edição dos botões
> pelo celular vêm nas próximas etapas.

## Como usar

1. Abra o `MeuDeck.exe` e clique em **Permitir nesta rede**. O Windows pede permissão uma vez.
2. No celular, no mesmo Wi-Fi, aponte a câmera para o QR code e abra o link.
3. O Chrome avisa que a conexão não é particular. Toque em **Avançado** e no link para continuar.
4. Digite o PIN mostrado no PC.

O aviso aparece porque o certificado é criado pelo seu próprio PC. Para removê-lo e instalar o painel
como app, abra **Ajustes** no painel e siga **Remover o aviso do Chrome**.

## Spotify

As teclas **Anterior**, **Tocar** e **Próxima** controlam só o aplicativo do Spotify, mesmo que um vídeo
esteja tocando no navegador. A tecla do meio mostra a capa e o nome da música.

## Se algo não funcionar

| O que acontece | O que fazer |
| --- | --- |
| As teclas do Spotify ficam apagadas | Abra o app do Spotify e toque uma música: antes disso o Windows não o enxerga. Se continuar, ative nas configurações dele a sobreposição das teclas de mídia. |
| O firewall é pedido de novo | A liberação vale para o arquivo naquela pasta. Se o `.exe` mudou de lugar ou de nome, libere outra vez. |
| O celular não conecta em outro Wi-Fi | Cada rede precisa ser permitida. Com o PC nela, abra a janela do MeuDeck e clique em **Permitir nesta rede**. |
| O celular não abre o endereço | Confira se ele está no mesmo Wi-Fi, e não em uma rede de convidados ou nos dados móveis. |
| Android 17 com o Chrome | Nas permissões do Chrome, libere **Dispositivos por perto**. |
| O IP do PC mudou | Leia o QR code de novo. Reservar o IP no roteador evita isso. |
| Outra coisa | No menu do ícone na bandeja, use **Copiar diagnóstico**. |

## Segurança

- **Só nas redes que você permitir.** Nas outras, como o Wi-Fi de um café, o servidor nem abre para fora
  do PC. O Windows pode continuar tratando a rede como pública, que é o recomendado.
- **Só rede local.** O firewall e o próprio servidor recusam quem não está na mesma sub-rede.
- **PIN com bloqueio.** Depois de cinco erros, a espera entre tentativas cresce até 15 minutos. O
  celular troca o PIN por uma chave própria, que pode ser removida na janela do PC.
- **Só ações cadastradas.** O celular envia o identificador de um botão. O que ele executa está no PC,
  e não existe um tipo de ação para comandos livres.
- **Certificado restrito.** A autoridade criada pelo MeuDeck só vale para endereços de rede local.
  Mesmo que a chave vazasse, não serviria para imitar um site.

Os dados ficam em `%AppData%\MeuDeck`. O PIN e as chaves são criptografados com a conta do Windows.

## Desenvolvimento

Requer o SDK do .NET 10. O app de Windows também compila no Linux e no macOS.

```
dotnet publish src/MeuDeck.App -c Release -o out   # gera out/MeuDeck.exe
dotnet test tests/MeuDeck.Tests                    # núcleo e servidor
dotnet run --project tests/MeuDeck.DevHost         # servidor sem a parte do Windows
cd tests/panel && npm ci && npm test               # painel em um celular simulado
```

| Pasta | Conteúdo |
| --- | --- |
| `src/MeuDeck.Core` | Servidor HTTPS, segurança, configuração e o painel em `wwwroot`. Roda em qualquer sistema. |
| `src/MeuDeck.App` | O que só existe no Windows: bandeja, janela, firewall e criptografia da conta. |
| `tests` | Testes automáticos. O `windows/smoke.ps1` testa o `.exe` em um Windows de verdade, com um player de mentira no lugar do Spotify. |

O painel usa a fonte [B612](https://b612-font.com) (licença OFL) e ícones [Lucide](https://lucide.dev)
(licença ISC). Os textos completos estão em `src/MeuDeck.Core/wwwroot/licenses.txt`.
