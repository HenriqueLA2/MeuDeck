import { h } from './dom.js';
import { icon } from './icons.js';
import { Key } from './key.js';
import { CUSTOM, THEMES, theme } from './theme.js';

/** Uma tecla em cada estado, para a miniatura mostrar como o tema diz cada coisa. */
const SAMPLES = [
  [{ name: 'Tocar', icon: 'play', color: '#1db954' }, {}],
  [{ name: 'Gravar', icon: 'record', color: '#f26b21' }, { active: false }],
  [{ name: 'Microfone', icon: 'mic', color: '#1c9cf0' }, { open: true }],
  [{ name: 'No ar', icon: 'scene', color: '#7048e8' }, { active: true }],
  [{ name: 'Pausa', icon: 'coffee', color: '#d6409f' }, { active: false }],
  [{ name: 'Volume', icon: 'volume-up', color: '#12a594' }, {}],
];

/** Um painel de verdade, em miniatura. */
export function createStage(id) {
  const stage = h('div', { class: 'stage', 'data-light': 'on', inert: true }, SAMPLES.map(([button, live]) => {
    const key = new Key(button, () => {});
    key.setLive(live);
    return key.element;
  }));
  theme.dress(stage, id);
  return stage;
}

/** As miniaturas dos temas, com o em uso marcado. */
export const createGallery = (onChoose) =>
  h('div', { class: 'themes', role: 'radiogroup', 'aria-labelledby': 'sheet-title' }, THEMES.map(({ id, name }) =>
    // Não é "onchange": tocar no Personalizado já em uso também precisa abrir a tela dele.
    h('label', { class: id === CUSTOM ? 'theme own' : 'theme' },
      h('input', { type: 'radio', name: 'theme', value: id, checked: id === theme.current.id, onclick: () => onChoose(id) }),
      createStage(id),
      h('span', {}, name, icon('check')),
      id === CUSTOM && h('small', {}, 'A sua cor ou a sua foto no fundo, e o formato das teclas.'))));
