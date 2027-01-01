import { h } from './dom.js';
import { icon } from './icons.js';
import { Key } from './key.js';
import { THEMES, theme } from './theme.js';

/** Uma tecla em cada estado, para a miniatura mostrar como o tema diz cada coisa. */
const SAMPLES = [
  [{ icon: 'play', color: '#1db954' }, {}],
  [{ icon: 'record', color: '#f26b21' }, { active: false }],
  [{ icon: 'mic', color: '#1c9cf0' }, { open: true }],
  [{ icon: 'scene', color: '#7048e8' }, { active: true }],
  [{ icon: 'coffee', color: '#d6409f' }, { active: false }],
  [{ icon: 'volume-up', color: '#12a594' }, {}],
];

/** As miniaturas dos temas, com o em uso marcado. */
export const createGallery = (onChoose) =>
  h('div', { class: 'themes', role: 'radiogroup', 'aria-labelledby': 'sheet-title' }, THEMES.map(({ id, name }) =>
    h('label', { class: 'theme' },
      h('input', { type: 'radio', name: 'theme', value: id, checked: id === theme.current.id, onchange: () => onChoose(id) }),
      h('div', { class: 'stage', 'data-theme': id, 'data-light': 'on', inert: true }, SAMPLES.map(([button, live]) => createSample(button, live))),
      h('span', {}, name, icon('check')))));

function createSample(button, live) {
  const key = new Key({ name: '', ...button }, () => {});
  key.setLive(live);
  return key.element;
}
