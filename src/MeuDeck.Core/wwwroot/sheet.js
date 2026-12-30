import { h } from './dom.js';
import { icon } from './icons.js';

/** Folha que cobre o painel, como a dos ajustes. Cada uma troca o próprio conteúdo para avançar e voltar. */
export class Sheet {
  #dialog = h('dialog', { class: 'sheet', 'aria-labelledby': 'sheet-title' });
  #error = h('p', { class: 'error', role: 'alert' });
  #leave = null;
  #onClose;

  constructor(onClose = () => {}) {
    this.#onClose = onClose;
    this.#dialog.addEventListener('close', () => {
      if (this.#dialog.open) return; // já foi aberta de novo
      this.#dialog.remove();
      this.#onClose();
    });
    // O gesto de voltar do Android faz o mesmo que o botão do alto da folha.
    this.#dialog.addEventListener('cancel', (event) => {
      event.preventDefault();
      this.#leave();
    });
  }

  /**
   * @param back Mostra a tela anterior da folha. Sem ele, o botão do alto fecha a folha.
   * @param actions Botões que ficam sempre à vista, embaixo.
   */
  show(title, { back, actions }, ...content) {
    this.#leave = back ?? (() => this.close());
    this.fail('');
    const heading = h('h2', { id: 'sheet-title', tabindex: -1 }, title);
    const parts = [
      h('header', { class: 'header' },
        heading,
        h('button', { class: 'command', type: 'button', 'aria-label': back ? 'Voltar' : 'Fechar', onclick: () => this.#leave() },
          icon(back ? 'back' : 'close'))),
      ...content,
      actions && h('footer', { class: 'actions' }, this.#error, actions),
    ];
    this.#dialog.replaceChildren(...parts.filter(Boolean));
    this.#dialog.scrollTop = 0;
    if (!this.#dialog.open) {
      document.body.append(this.#dialog);
      this.#dialog.showModal();
    }
    heading.focus(); // o leitor de tela anuncia cada tela nova, e o teclado do celular não abre sozinho
  }

  /** Um aviso por cima do painel ficaria escondido atrás da folha: o erro aparece junto dos botões. */
  fail(message) { this.#error.textContent = message; }

  close() { this.#dialog.close(); }
}

/** Uma linha que abre outra tela ou faz algo. */
export const action = (title, text, onClick, kind = '') =>
  h('button', { class: `row ${kind}`, type: 'button', onclick: onClick }, h('strong', {}, title), text && h('span', {}, text));
