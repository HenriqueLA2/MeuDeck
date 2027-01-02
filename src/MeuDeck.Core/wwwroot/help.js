import { h } from './dom.js';
import { installation } from './install.js';
import { Sheet } from './sheet.js';

/** Quantas conexões comuns o navegador mantém com o mesmo endereço. */
const MAX_CONNECTIONS = 6;

/** O que fazer quando o painel não conecta. */
export class Help {
  #sheet = new Sheet();

  open({ reason, pcName }) {
    if (reason === 'permission') this.#showPermission();
    else this.#showChecks(pcName || 'o PC');
  }

  close() { this.#sheet.close(); }

  #showPermission() {
    this.#sheet.show('Confirme de novo no Chrome', { actions: [this.#reloadButton()] },
      h('div', { class: 'guide' },
        h('p', {}, 'O PC respondeu, mas o Chrome não deixou o painel conectar. Ele esquece a sua confirmação depois de uma semana.'),
        h('ol', {},
          h('li', {}, 'Toque em Recarregar.'),
          h('li', {}, 'Na tela de aviso, toque em Avançadas e no link para continuar.', h('span', {}, 'O PIN não é pedido de novo.'))),
        h('p', {}, 'Se o aviso não aparecer, veja se o MeuDeck está aberto no PC.')));
  }

  /** Na ordem em que costuma resolver. */
  #showChecks(pc) {
    const isQuickMode = installation.trusted === false;
    this.#sheet.show(`Sem conexão com ${pc}`, { actions: isQuickMode && [this.#reloadButton()] },
      h('div', { class: 'guide' },
        h('p', {}, 'O painel continua tentando e volta sozinho assim que conseguir.'),
        h('ol', {},
          h('li', {}, 'Veja se o PC está ligado, com o MeuDeck aberto.',
            h('span', {}, 'O ícone dele fica ao lado do relógio, às vezes atrás da setinha.')),
          h('li', {}, 'Veja se o celular está no Wi-Fi de casa.',
            h('span', {}, 'Rede de convidados, dados móveis e VPN no celular impedem a conexão.')),
          isQuickMode && h('li', {}, 'Com o PC ligado, toque em Recarregar.',
            h('span', {}, 'O Chrome esquece a sua confirmação depois de uma semana e pede de novo.')),
          h('li', {}, 'Leia de novo o QR code, na janela do MeuDeck.',
            h('span', {}, 'É preciso quando o PC muda de rede ou de endereço.')))));
  }

  #reloadButton() { return h('button', { class: 'button', type: 'button', onclick: reload }, 'Recarregar'); }
}

/**
 * Uma conexão de antes de o Chrome esquecer a confirmação entregaria a página pela metade, sem mostrar o aviso. Como o
 * PC fecha a conexão depois desta pergunta, fazê-la em todas ao mesmo tempo garante que a página venha por uma nova.
 */
async function reload() {
  const ask = () => fetch('/api/session', { cache: 'no-store', signal: AbortSignal.timeout(1500) });
  await Promise.allSettled(Array.from({ length: MAX_CONNECTIONS }, ask));
  location.reload();
}
