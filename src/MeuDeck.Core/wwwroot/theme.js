import { storage } from './dom.js';

/** Os temas que o PC aceita. "page" é a cor do alto da tela, para a barra de status do Android acompanhar. */
export const THEMES = [
  { id: 'black', name: 'Preto', page: '#000000' },
  { id: 'white', name: 'Branco', page: '#f4f5f7' },
  { id: 'sunset', name: 'Pôr do sol', page: '#170b3b' },
  { id: 'bonfire', name: 'Fogueira', page: '#0b0908' },
  { id: 'blocks', name: 'Blocos', page: '#70a5ff' },
  { id: 'future', name: 'Futuro', page: '#fcea10' },
];
const DEFAULT = THEMES[0];
let chosen = storage.get('theme');

/** O tema em uso. Cada celular guarda o último que o PC informou, para abrir já com ele. */
export const theme = {
  /** O que o PC não conhece, ou este painel ainda não, aparece como o Preto. */
  get current() { return THEMES.find(({ id }) => id === chosen) ?? DEFAULT; },

  set(id) {
    chosen = id;
    storage.set('theme', id);
    this.show();
  },

  /** @param isPlain Sem tema, como na tela do PIN: quem ainda não conectou não escolheu nenhum. */
  show({ isPlain = false } = {}) {
    const { id, page } = isPlain ? DEFAULT : this.current;
    for (const element of [document.documentElement, document.querySelector('.deck')]) if (element) element.dataset.theme = id;
    document.querySelector('meta[name="theme-color"]').content = page;
    document.querySelector('meta[name="color-scheme"]').content = id === 'white' ? 'light' : 'dark';
  },
};
