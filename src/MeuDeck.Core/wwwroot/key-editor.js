import { h } from './dom.js';
import { LIBRARY } from './icon-library.js';
import { icon } from './icons.js';
import { Key, readableInk } from './key.js';
import { Sheet } from './sheet.js';
import { theme } from './theme.js';

const COLORS = [
  ['#e5383b', 'Vermelho'], ['#f26b21', 'Laranja'], ['#f5b301', 'Amarelo'], ['#1db954', 'Verde'],
  ['#12a594', 'Turquesa'], ['#1c9cf0', 'Azul-claro'], ['#2f6bff', 'Azul'], ['#7048e8', 'Roxo'],
  ['#d6409f', 'Rosa'], ['#48515e', 'Grafite'], ['#e8eaed', 'Branco'],
];
/** Nas teclas de aplicativo, este nome vale pelo ícone do próprio aplicativo. */
const APP_ICON = 'app';
const MAX_NAME = 40;

/**
 * Folha que cria ou muda uma tecla. As ações vêm sempre de uma lista do PC: daqui só sai o código da que
 * foi escolhida.
 */
export class KeyEditor {
  #sheet = new Sheet();
  #options;
  #catalog = null;
  #draft = null;
  #preview = new Key({ name: '', icon: 'default', color: '#000000' }, () => {});

  /**
   * @param loadCatalog Busca as ações no PC. Devolve { ok, message, groups, buttons }.
   * @param edit Pede uma mudança ao PC. Devolve { ok, message, id }.
   * @param getLayout As páginas como estão agora.
   * @param onSaved Recebe o identificador da tecla.
   */
  constructor({ loadCatalog, edit, getLayout, onSaved, onDelete, onFail }) {
    this.#options = { loadCatalog, edit, getLayout, onSaved, onDelete, onFail };
    this.#preview.element.inert = true;
  }

  async open(button, page) {
    if (!await this.#load()) return;
    const offer = this.#catalog.buttons[button.id];
    if (!offer) return; // foi excluída por outro celular neste instante
    this.#draft = { ...button, page, index: this.#placeOf(button.id, page), offer };
    this.#draft.original = { ...this.#draft };
    this.#showForm();
  }

  async create(page) {
    if (!await this.#load()) return;
    this.#draft = null; // a tecla editada antes desta também conta para saber onde é o fim da página
    this.#draft = { id: null, page, index: this.#othersIn(page).length, offer: null };
    this.#showActions();
  }

  close() { this.#sheet.close(); }

  async #load() {
    const catalog = await this.#options.loadCatalog();
    if (catalog.ok === false) {
      this.#options.onFail(catalog.message);
      return false;
    }
    this.#catalog = catalog;
    return true;
  }

  // ---------- a tecla ----------

  #showForm() {
    const draft = this.#draft;
    const { offer } = draft;
    const name = h('input', {
      type: 'text', value: draft.name, placeholder: offer.name, maxlength: Math.max(MAX_NAME, draft.name.length),
      autocomplete: 'off', enterkeyhint: 'done',
      oninput: ({ target }) => { draft.name = target.value; this.#refresh(); },
      onkeydown: ({ key, target }) => { if (key === 'Enter') target.blur(); },
    });
    this.#refresh();
    this.#sheet.show(draft.id ? 'Editar tecla' : 'Nova tecla', {
      back: draft.id ? null : () => this.#showActions(),
      actions: [
        h('button', { class: 'button', type: 'button', onclick: ({ currentTarget }) => this.#save(currentTarget) },
          draft.id ? 'Salvar' : 'Criar tecla'),
        draft.id && h('button', { class: 'button quiet danger', type: 'button', onclick: () => this.#delete() }, 'Excluir tecla'),
      ].filter(Boolean),
    },
    h('div', { class: 'workbench' },
      h('div', { class: 'preview stage', 'data-light': 'on', 'data-theme': theme.current.id }, this.#preview.element),
      h('label', { class: 'field' }, h('span', {}, 'Nome'), name)),
    offer.note && h('p', { class: 'hint' }, offer.note),
    choice('O que ela faz', `${offer.group}: ${offer.label}`, () => this.#showActions(() => this.#showForm())),
    choice('Ícone', this.#iconLabel(), () => this.#showIcons()),
    this.#createColors(),
    this.#createPlace());
  }

  /** Mostra na prévia o que já foi escolhido. */
  #refresh() {
    const { name, color, offer } = this.#draft;
    this.#preview.dress({ name: name.trim() || offer.name, color, icon: this.#draft.icon });
    this.#preview.setLive({ iconImage: this.#usesAppIcon() ? offer.iconImage : null });
  }

  #usesAppIcon() { return this.#draft.icon === APP_ICON && Boolean(this.#draft.offer.iconImage); }

  #iconLabel() {
    if (this.#usesAppIcon()) return 'O do próprio aplicativo';
    return LIBRARY.flatMap(([, icons]) => icons).find(([name]) => name === this.#draft.icon)?.[1] ?? '';
  }

  #createColors() {
    const select = (color) => {
      this.#draft.color = color;
      this.#refresh();
    };
    const swatches = COLORS.map(([color, label]) => tint(color, h('label', { class: 'swatch' },
      h('input', { type: 'radio', name: 'color', 'aria-label': label, checked: color === this.#draft.color, onchange: () => select(color) }))));
    const isCustom = !COLORS.some(([color]) => color === this.#draft.color);
    const custom = h('label', { class: 'swatch custom' },
      h('input', { type: 'radio', name: 'color', tabindex: -1, 'aria-hidden': 'true', checked: isCustom }),
      h('input', {
        type: 'color', 'aria-label': 'Outra cor', value: this.#draft.color,
        oninput: ({ target }) => {
          target.previousElementSibling.checked = true;
          custom.toggleAttribute('data-chosen', true);
          tint(target.value, custom);
          select(target.value);
        },
      }));
    custom.toggleAttribute('data-chosen', isCustom);
    return h('div', { class: 'field', role: 'radiogroup', 'aria-labelledby': 'color-label' }, h('span', { id: 'color-label' }, 'Cor'),
      h('div', { class: 'swatches' }, swatches, isCustom ? tint(this.#draft.color, custom) : custom));
  }

  #createPlace() {
    const draft = this.#draft;
    const layout = this.#options.getLayout();
    const position = h('select', { onchange: ({ target }) => { draft.index = Number(target.value); } });
    const listPositions = () => {
      const total = this.#othersIn(draft.page).length + 1;
      position.replaceChildren(...Array.from({ length: total }, (_, i) =>
        h('option', { value: i, selected: i === draft.index }, `${i + 1} de ${total}`)));
    };
    listPositions();
    const page = h('select', {
      onchange: ({ target }) => {
        draft.page = target.value;
        draft.index = draft.page === draft.original?.page ? draft.original.index : this.#othersIn(draft.page).length;
        listPositions();
      },
    }, layout.map(({ id, name }) => h('option', { value: id, selected: id === draft.page }, name)));
    return h('div', { class: 'place' },
      layout.length > 1 && h('label', { class: 'field' }, h('span', {}, 'Página'), page),
      h('label', { class: 'field' }, h('span', {}, 'Posição'), position));
  }

  // ---------- o que ela faz ----------

  #showActions(back) {
    const canBring = !back && this.#options.getLayout().some(({ id, buttons }) => id !== this.#draft.page && buttons.length > 0);
    this.#sheet.show(back ? 'O que ela faz' : 'Nova tecla', { back },
      !back && h('p', { class: 'hint' }, 'Escolha o que ela vai fazer. O nome, o ícone e a cor vêm depois.'),
      canBring && choice('Trazer teclas de outra página', 'Muda de lugar as que já existem.', () => this.#showOthers()),
      ...this.#catalog.groups.map(({ name, note, actions }) => h('section', { class: 'group' },
        h('h3', {}, name),
        actions.map((offer) => h('button', {
          class: 'row offer', type: 'button', 'aria-current': offer.key === this.#draft.offer?.key && 'true',
          onclick: () => this.#choose({ ...offer, group: name }),
        }, cap(offer, offer.iconImage), h('strong', {}, offer.label), offer.key === this.#draft.offer?.key && icon('check'))),
        note && h('p', { class: 'hint' }, note))));
  }

  /** O que a pessoa não mudou acompanha a ação; o que ela escolheu fica. */
  #choose(offer) {
    const draft = this.#draft;
    const before = draft.offer;
    for (const part of ['name', 'icon', 'color']) {
      if (!before || draft[part] === before[part]) draft[part] = offer[part];
    }
    if (draft.icon === APP_ICON && !offer.iconImage) draft.icon = offer.icon;
    draft.offer = offer;
    this.#showForm();
  }

  // ---------- ícone ----------

  #showIcons() {
    const { offer, color } = this.#draft;
    const select = (name) => {
      this.#draft.icon = name;
      this.#showForm();
    };
    const cell = (name, label, content) => h('button', {
      class: 'cell', type: 'button', 'aria-label': label, 'aria-pressed': String(name === this.#draft.icon), onclick: () => select(name),
    }, content);
    const sections = LIBRARY.map(([title, icons]) => {
      const cells = icons.filter(([name]) => name !== APP_ICON || !offer.iconImage).map(([name, label, words]) =>
        ({ element: cell(name, label, icon(name)), text: searchable(`${label} ${words} ${title}`) }));
      return { cells, element: h('section', { class: 'group' }, h('h3', {}, title), h('div', { class: 'cells' }, cells.map(({ element }) => element))) };
    });
    const own = offer.iconImage && h('section', { class: 'group' }, h('h3', {}, 'Do próprio aplicativo'),
      h('div', { class: 'cells' }, cell(APP_ICON, 'Ícone do próprio aplicativo', h('img', { src: offer.iconImage, alt: '' }))));
    const nothing = h('p', { class: 'hint', hidden: true }, 'Nenhum ícone com esse nome. Tente outra palavra.');
    const filter = ({ target }) => {
      const terms = searchable(target.value).split(' ').filter(Boolean);
      if (own) own.hidden = terms.length > 0; // quem está buscando quer outro
      for (const section of sections) {
        for (const { element, text } of section.cells) element.hidden = !terms.every((term) => text.includes(` ${term}`));
        section.element.hidden = section.cells.every(({ element }) => element.hidden);
      }
      nothing.hidden = !sections.every(({ element }) => element.hidden);
    };
    this.#sheet.show('Ícone', { back: () => this.#showForm() },
      h('div', { class: 'search' }, icon('search'),
        h('input', { type: 'search', 'aria-label': 'Buscar um ícone', placeholder: 'Buscar: microfone, jogo, casa', autocomplete: 'off', enterkeyhint: 'search', oninput: filter })),
      tint(color, h('div', { class: 'icons' }, own, sections.map(({ element }) => element), nothing)));
  }

  // ---------- trazer teclas de outra página ----------

  #showOthers() {
    const { page } = this.#draft;
    const chosen = new Set();
    const bring = h('button', { class: 'button', type: 'button', disabled: true, onclick: async ({ currentTarget }) => {
      currentTarget.disabled = true;
      const result = await this.#options.edit({ kind: 'moveButtons', ids: [...chosen], page });
      if (result.ok) this.#finish([...chosen][0]);
      else this.#fail(result, currentTarget);
    } }, 'Trazer teclas');
    const toggle = (id, isChosen) => {
      if (isChosen) chosen.add(id);
      else chosen.delete(id);
      bring.disabled = chosen.size === 0;
      bring.textContent = chosen.size === 0 ? 'Trazer teclas' : `Trazer ${chosen.size} ${chosen.size === 1 ? 'tecla' : 'teclas'}`;
    };
    this.#sheet.show('Trazer teclas', { back: () => this.#showActions(), actions: [bring] },
      ...this.#options.getLayout().filter(({ id, buttons }) => id !== page && buttons.length > 0).map(({ name, buttons }) =>
        h('section', { class: 'group' }, h('h3', {}, name), buttons.map((button) => h('label', { class: 'row offer' },
          cap(button, button.icon === APP_ICON ? this.#catalog.buttons[button.id]?.iconImage : null), h('strong', {}, button.name),
          h('input', { type: 'checkbox', onchange: ({ target }) => toggle(button.id, target.checked) }))))));
  }

  // ---------- guardar ----------

  async #save(button) {
    const { id, name, icon: shape, color, offer, original } = this.#draft;
    button.disabled = true;
    const look = { name, icon: shape, color };
    const result = await this.#options.edit(id
      // Sem mudança na ação, ela não vai no pedido: pode ser uma cena, com o OBS fechado agora.
      ? { kind: 'changeButton', id, ...look, action: offer.key === original.offer.key ? undefined : offer.key }
      : { kind: 'createButton', page: this.#draft.page, ...look, action: offer.key });
    if (!result.ok) {
      this.#fail(result, button);
      return;
    }
    const saved = this.#draft.id ??= result.id;
    const move = this.#findMove(saved);
    const moved = move && await this.#options.edit(move);
    if (moved?.ok === false) this.#fail(moved, button);
    else this.#finish(saved);
  }

  /** O pedido que leva a tecla para o lugar escolhido, se ela já não estiver nele. */
  #findMove(id) {
    const { page, index } = this.#draft;
    if (this.#placeOf(id, page) === index) return null;
    return { kind: 'moveButtons', ids: [id], page, before: this.#othersIn(page)[index]?.id };
  }

  #delete() {
    this.#sheet.close();
    this.#options.onDelete(this.#draft.id);
  }

  #finish(id) {
    this.#sheet.close();
    this.#options.onSaved(id);
  }

  #fail({ message }, button) {
    button.disabled = false;
    this.#sheet.fail(message);
  }

  /** As teclas da página, sem contar a que está sendo editada. */
  #othersIn(page) {
    const found = this.#options.getLayout().find(({ id }) => id === page);
    return (found?.buttons ?? []).filter(({ id }) => id !== this.#draft?.id);
  }

  #placeOf(id, page) {
    return this.#options.getLayout().find((candidate) => candidate.id === page)?.buttons.findIndex((button) => button.id === id) ?? -1;
  }
}

const choice = (title, text, onClick) =>
  h('button', { class: 'row choice', type: 'button', onclick: onClick }, h('strong', {}, title), h('span', {}, text), icon('forward'));

/** Uma tecla pequena, acesa, para reconhecer a ação na lista. */
const cap = ({ color, icon: shape }, image) =>
  tint(color, h('span', { class: 'mini' }, image ? h('img', { src: image, alt: '' }) : icon(shape)));

function tint(color, element) {
  element.style.setProperty('--color', color);
  element.style.setProperty('--ink', readableInk(color));
  return element;
}

/** Sem acentos nem maiúsculas, e com um espaço antes de cada palavra, para a busca achar pelo começo delas. */
const searchable = (text) => ` ${text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().replace(/[^\p{L}\p{N}]+/gu, ' ').trim()}`;
