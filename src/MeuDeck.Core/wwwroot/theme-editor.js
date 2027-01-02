import { h } from './dom.js';
import { icon } from './icons.js';
import { preparePhoto } from './photo.js';
import { createSwatches } from './swatches.js';
import { CUSTOM, theme } from './theme.js';
import { createStage } from './theme-gallery.js';

/** Fundos em que todas as cores de tecla aparecem bem: metade escuros, metade claros. */
const COLORS = [
  ['#1d2024', 'Grafite'], ['#0b3a41', 'Petróleo'], ['#12301f', 'Mata'], ['#14224a', 'Noite'], ['#2c1548', 'Uva'], ['#451527', 'Vinho'],
  ['#cfd6de', 'Nuvem'], ['#c4e2ec', 'Céu'], ['#c9e8d2', 'Menta'], ['#dccff3', 'Lavanda'], ['#f6cdd8', 'Rosa-claro'],
];
const SHAPES = [['square', 'Quadrado'], ['rounded', 'Arredondado'], ['round', 'Redondo']];

/** A tela de montar o próprio tema: o fundo, o formato das teclas e uma prévia dos dois. */
export class ThemeEditor {
  #options;
  /** O que está sendo feito com uma foto escolhida, em palavras. */
  #step = null;
  /** A foto que acabou de ser trocada por uma cor, para dar para voltar atrás. */
  #lastPhoto = null;
  #preview = createStage(CUSTOM);
  #photoText = h('span', { 'aria-live': 'polite' });
  #photoInput = h('input', { type: 'file', accept: 'image/*', onchange: () => this.#takePhoto() });
  #photoButton = h('label', { class: 'button photo-button' }, icon('image'), this.#photoText, this.#photoInput);
  #undo = h('button', { class: 'button quiet', type: 'button', onclick: () => this.#change(this.#lastPhoto) }, 'Voltar à foto');
  #colorHint = h('p', { class: 'hint' });
  #colors = createSwatches({ name: 'background', colors: COLORS, kind: 'plain', onChoose: (color) => this.#chooseColor(color) });
  #shapes = new Map(SHAPES.map(([shape]) => [shape, h('input', { type: 'radio', name: 'shape', onchange: () => this.#change({ shape }) })]));

  /**
   * @param onChange Recebe o tema, como { color, shape, photo }.
   * @param sendPhoto Manda uma foto ao PC e devolve o identificador dela, ou nulo.
   * @param onFail Recebe uma frase para a pessoa, ou um texto vazio quando ela tenta de novo.
   */
  constructor({ onChange, sendPhoto, onFail }) { this.#options = { onChange, sendPhoto, onFail }; }

  createContent() {
    this.sync();
    return [
      h('div', { class: 'big-preview' }, this.#preview),
      h('section', { class: 'group' },
        h('h3', {}, 'Fundo'),
        h('div', { class: 'photo-row' }, this.#photoButton, this.#undo),
        h('div', { role: 'radiogroup', 'aria-label': 'Cor do fundo' }, this.#colorHint, this.#colors.element)),
      h('section', { class: 'group' },
        h('h3', { id: 'shape-label' }, 'Formato das teclas'),
        h('div', { class: 'shapes', role: 'radiogroup', 'aria-labelledby': 'shape-label' }, SHAPES.map(([shape, label]) =>
          h('label', { class: 'shape', 'data-shape': shape }, this.#shapes.get(shape), h('i', {}), label)))),
      h('p', { class: 'hint' }, 'A foto fica só no seu PC e nos seus celulares, sem dados como o lugar em que foi tirada.'),
    ];
  }

  /** Mostra o tema como ele está agora. */
  sync() {
    const { color, shape, photo } = theme.custom;
    theme.dress(this.#preview, CUSTOM);
    this.#photoText.textContent = this.#step ?? (photo ? 'Trocar a foto' : 'Escolher uma foto');
    this.#photoButton.toggleAttribute('data-busy', Boolean(this.#step));
    this.#photoInput.disabled = Boolean(this.#step);
    this.#undo.hidden = Boolean(photo || this.#step || !this.#lastPhoto);
    this.#colorHint.textContent = photo ? 'Para tirar a foto, escolha uma cor:' : 'Ou uma cor:';
    this.#colors.select(photo ? null : color);
    for (const [name, input] of this.#shapes) input.checked = name === shape;
  }

  #change(part) { this.#options.onChange({ ...theme.custom, ...part }); }

  #chooseColor(color) {
    const { photo, color: tone } = theme.custom;
    if (photo) this.#lastPhoto = { photo, color: tone };
    this.#change({ color, photo: null });
  }

  async #takePhoto() {
    const [file] = this.#photoInput.files;
    if (!file) return;
    const tell = (step) => {
      this.#step = step;
      this.sync();
    };
    this.#options.onFail('');
    tell('Preparando a foto');
    const prepared = await preparePhoto(file).catch(() => null);
    if (prepared) tell('Enviando ao PC');
    const photo = prepared && await this.#options.sendPhoto(prepared.blob);
    this.#photoInput.value = ''; // para dar para escolher a mesma foto de novo
    tell(null);
    if (photo) this.#change({ photo, color: prepared.color });
    else this.#options.onFail(prepared ? 'A foto não chegou ao PC. Tente de novo.' : 'Não deu para abrir essa foto. Escolha outra, ou um print dela.');
  }
}
