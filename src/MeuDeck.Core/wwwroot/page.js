import { arrange, h } from './dom.js';
import { icon } from './icons.js';

/** Sobras menores que isto são arredondamento, e não teclas escondidas. */
const HIDDEN_KEYS = 8;
const SLIDE = { duration: 180, easing: 'cubic-bezier(.2, .8, .3, 1)' };

/** Uma página do painel: a grade com as teclas e as vagas livres até preencher a tela, como em um deck físico. */
export class Page {
  keys = [];
  #isEditing = false;
  #add;

  constructor(id, onAdd) {
    this.id = id;
    this.element = h('section', { class: 'grid' });
    this.#add = h('button', { class: 'slot add', type: 'button', 'aria-label': 'Nova tecla', onclick: () => onAdd(this) }, icon('plus'));
    new ResizeObserver(() => this.fillSlots()).observe(this.element);
    this.element.addEventListener('scroll', () => this.#markHiddenKeys(), { passive: true });
  }

  set name(name) { this.element.setAttribute('aria-label', name); }

  set isEditing(value) {
    this.#isEditing = value;
    this.fillSlots();
  }

  setKeys(keys) {
    this.keys = keys;
    keys.forEach(({ element }, order) => element.style.setProperty('--order', order));
    arrange(this.element, keys.map(({ element }) => element));
  }

  /** Põe a tecla nessa posição; as outras deslizam para abrir espaço. */
  place(key, index) {
    if (this.keys[index] === key) return;
    const others = this.keys.filter((other) => other !== key);
    const before = others.map(({ element }) => element.getBoundingClientRect());
    this.setKeys(others.toSpliced(index, 0, key));
    this.fillSlots();
    slide(others, before);
  }

  remove(key) {
    const others = this.keys.filter((other) => other !== key);
    const before = others.map(({ element }) => element.getBoundingClientRect());
    key.element.remove();
    this.setKeys(others);
    this.fillSlots();
    slide(others, before);
  }

  /** Rola até a tecla aparecer. */
  reveal({ element }) {
    this.element.scrollTo({ top: element.offsetTop - (this.element.clientHeight - element.offsetHeight) / 2, behavior: 'smooth' });
  }

  /** Posição na grade em que um ponto da tela cai. Pode passar da última tecla. */
  indexAt(x, y) {
    const { columns, gap } = this.#measure();
    const { left, top } = this.element.getBoundingClientRect();
    // offsetLeft ignora as animações: medir a tecla em movimento faria a vaga ir e voltar.
    const { offsetLeft, offsetTop, offsetWidth, offsetHeight } = this.element.firstElementChild;
    const column = Math.floor((x - left - offsetLeft + gap / 2) / (offsetWidth + gap));
    const row = Math.floor((y - top + this.element.scrollTop - offsetTop + gap / 2) / (offsetHeight + gap));
    return Math.max(0, row) * columns + Math.min(Math.max(0, column), columns - 1);
  }

  fillSlots() {
    const { columns, rows, isVisible } = this.#measure();
    if (!isVisible) return;
    // A primeira vaga vira o botão de nova tecla. Em uma página vazia, ele está sempre lá.
    const canAdd = this.#isEditing || this.keys.length === 0;
    const fixed = this.keys.length + (canAdd ? 1 : 0);
    const wanted = Math.max(rows, Math.ceil(fixed / columns)) * columns - fixed;
    const slots = [...this.element.querySelectorAll('span.slot')];
    slots.slice(Math.max(0, wanted)).forEach((slot) => slot.remove());
    if (canAdd) arrange(this.element, [...this.keys.map(({ element }) => element), this.#add]);
    else this.#add.remove();
    for (let i = slots.length; i < wanted; i++) this.element.append(h('span', { class: 'slot' }));
    this.#markHiddenKeys();
  }

  #measure() {
    const style = getComputedStyle(this.element);
    const gap = parseFloat(style.rowGap);
    const rowHeight = parseFloat(style.gridAutoRows) + gap;
    const height = this.element.clientHeight - parseFloat(style.paddingTop) - parseFloat(style.paddingBottom);
    return {
      gap,
      isVisible: rowHeight > gap && height > 0,
      columns: style.gridTemplateColumns.split(' ').length,
      rows: Math.floor((height + gap + 1) / rowHeight),
    };
  }

  #markHiddenKeys() {
    const { scrollHeight, clientHeight, scrollTop } = this.element;
    this.element.toggleAttribute('data-more', scrollHeight - clientHeight - scrollTop > HIDDEN_KEYS);
  }
}

/** Leva cada tecla de onde estava até onde está. */
function slide(keys, before) {
  if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  keys.forEach(({ element }, i) => {
    const now = element.getBoundingClientRect();
    const [x, y] = [before[i].left - now.left, before[i].top - now.top];
    if (x || y) element.animate([{ translate: `${x}px ${y}px` }, { translate: '0px 0px' }], SLIDE);
  });
}
