import { tint } from './color.js';
import { h } from './dom.js';

/**
 * Uma fileira de cores para escolher uma. A última abre o seletor do celular, para qualquer outra.
 * @param colors Pares [cor, nome].
 * @param kind Classe a mais das amostras.
 * @param onChoose Recebe a cor.
 * @returns {{ element: HTMLElement, select(color: ?string): void }} "select" só marca qual é, sem avisar.
 */
export function createSwatches({ name, colors, kind = '', onChoose }) {
  const radios = new Map(colors.map(([color, label]) =>
    [color, h('input', { type: 'radio', name, 'aria-label': label, onchange: () => onChoose(color) })]));
  const otherMark = h('input', { type: 'radio', name, tabindex: -1, 'aria-hidden': 'true' });
  const picker = h('input', { type: 'color', 'aria-label': 'Outra cor', onchange: () => {
    select(picker.value);
    onChoose(picker.value);
  } });
  const other = h('label', { class: `swatch ${kind} custom` }, otherMark, picker);

  const select = (color) => {
    for (const [known, radio] of radios) radio.checked = known === color;
    otherMark.checked = Boolean(color) && !radios.has(color);
    other.toggleAttribute('data-chosen', otherMark.checked);
    if (otherMark.checked) tint(color, other);
    if (color) picker.value = color;
  };

  const element = h('div', { class: 'swatches' },
    [...radios].map(([color, radio]) => tint(color, h('label', { class: `swatch ${kind}` }, radio))), other);
  return { element, select };
}
