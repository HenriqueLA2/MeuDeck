import { h } from './dom.js';
import { Sheet } from './sheet.js';

const MAX_NAME = 24;

/** Folha que cria uma página ou muda o nome e a ordem de uma. */
export class PageEditor {
  #sheet = new Sheet();
  #options;

  /**
   * @param edit Pede uma mudança ao PC. Devolve { ok, message, id }.
   * @param getLayout As páginas como estão agora.
   * @param onSaved Recebe o identificador da página.
   */
  constructor({ edit, getLayout, onSaved, onDelete }) {
    this.#options = { edit, getLayout, onSaved, onDelete };
  }

  close() { this.#sheet.close(); }

  create() {
    const name = this.#createName('', `Página ${this.#options.getLayout().length + 1}`);
    this.#sheet.show('Nova página', {
      actions: [h('button', {
        class: 'button', type: 'button',
        onclick: ({ currentTarget }) => this.#save(currentTarget, null, [{ kind: 'createPage', name: name.value }]),
      }, 'Criar página')],
    }, field('Nome', name));
    name.focus();
  }

  open(id) {
    const layout = this.#options.getLayout();
    const index = layout.findIndex((page) => page.id === id);
    if (index < 0) return;
    const { name: oldName, buttons } = layout[index];
    const others = layout.filter((page) => page.id !== id);
    const name = this.#createName(oldName, oldName);
    const position = h('select', {}, layout.map((_, i) => h('option', { value: i, selected: i === index }, `${i + 1} de ${layout.length}`)));
    const save = ({ currentTarget }) => this.#save(currentTarget, id, [
      name.value !== oldName && { kind: 'renamePage', id, name: name.value },
      Number(position.value) !== index && { kind: 'movePage', id, before: others[position.value]?.id },
    ].filter(Boolean));
    this.#sheet.show('Editar página', {
      actions: [
        h('button', { class: 'button', type: 'button', onclick: save }, 'Salvar'),
        others.length > 0 && h('button', { class: 'button quiet danger', type: 'button', onclick: () => this.#delete(id) }, 'Excluir página'),
      ].filter(Boolean),
    },
    field('Nome', name),
    others.length > 0 && field('Posição', position),
    others.length > 0 && buttons.length > 0 && h('p', { class: 'hint' }, buttons.length === 1
      ? 'Ao excluir a página, a tecla que está nela também sai do painel.'
      : `Ao excluir a página, as ${buttons.length} teclas que estão nela também saem do painel.`));
  }

  #createName(value, placeholder) {
    return h('input', {
      type: 'text', value, placeholder, maxlength: Math.max(MAX_NAME, value.length), autocomplete: 'off', enterkeyhint: 'done',
      onkeydown: ({ key, target }) => { if (key === 'Enter') target.blur(); },
    });
  }

  async #save(button, id, changes) {
    button.disabled = true;
    let shown = id;
    for (const change of changes) {
      const result = await this.#options.edit(change);
      if (!result.ok) {
        button.disabled = false;
        this.#sheet.fail(result.message);
        return;
      }
      shown ??= result.id;
    }
    this.#sheet.close();
    this.#options.onSaved(shown);
  }

  #delete(id) {
    this.#sheet.close();
    this.#options.onDelete(id);
  }
}

const field = (label, input) => h('label', { class: 'field' }, h('span', {}, label), input);
