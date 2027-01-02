import { deepen, lighten, luminanceOf } from './color.js';
import { loadImage, storage } from './dom.js';

/** O tema que a pessoa monta. */
export const CUSTOM = 'custom';

/** "page" é a cor do alto da tela, para a barra de status do Android acompanhar. */
export const THEMES = [
  { id: 'black', name: 'Preto', page: '#000000' },
  { id: 'white', name: 'Branco', page: '#f4f5f7' },
  { id: 'sunset', name: 'Pôr do sol', page: '#170b3b' },
  { id: 'bonfire', name: 'Fogueira', page: '#0b0908' },
  { id: 'blocks', name: 'Blocos', page: '#70a5ff' },
  { id: 'future', name: 'Futuro', page: '#fcea10' },
  { id: CUSTOM, name: 'Personalizado' },
];
const DEFAULT = THEMES[0];
/** Como ele começa, para quem ainda não mudou nada. */
const FIRST_CUSTOM = { color: '#0b3a41', shape: 'rounded', photo: null };
/** Acima desta luz, um texto escuro se lê melhor sobre a cor que um claro. */
const LIGHT = .2;
/** Perto dela, nenhum dos dois se lê bem. Nas folhas, onde há mais para ler, o tom se afasta até uma destas. */
const PAPER = { dark: .05, light: .5 };
/** Quanto do fundo entra nos textos apagados do painel, no máximo. Perto do meio, eles ficam fortes como os outros. */
const MAX_SOFTNESS = 26;

let chosen = storage.get('theme');
let custom = storage.get('custom-theme') ?? FIRST_CUSTOM;
let wantedPhoto = null;
/** O que o PC disse por último que está valendo. */
let confirmed = [chosen, custom];
/** Quantas mudanças feitas aqui ele ainda não respondeu. */
let pending = 0;

/** O tema em uso. Cada celular guarda o último que o PC informou, para abrir já com ele. */
export const theme = {
  /** O que o PC não conhece, ou este painel ainda não, aparece como o Preto. */
  get current() { return THEMES.find(({ id }) => id === chosen) ?? DEFAULT; },

  /** O tema montado, mesmo que não esteja em uso: { color, shape, photo }. */
  get custom() { return custom; },

  /** O PC disse o que está valendo. Até responder a uma mudança feita aqui, ele pode estar falando de antes dela. */
  receive(id, settings) {
    confirmed = [id, settings];
    if (!pending) this.set(id, settings);
  },

  /**
   * Muda na hora, sem esperar o PC. Depois da última resposta dele, vale o que ele disse: a mudança ou, se não a
   * aceitou, o que era antes.
   * @param save Pede a mudança ao PC. Devolve { ok, message }.
   */
  async change(id, settings, save) {
    this.set(id, settings);
    pending++;
    const result = await save();
    pending--;
    if (!pending) this.set(...confirmed);
    return result;
  },

  /** @param settings Como a pessoa montou o próprio. Nada, se ela ainda não montou. */
  set(id, settings) {
    chosen = id;
    custom = settings ? { color: settings.color, shape: settings.shape, photo: settings.photo ?? null } : FIRST_CUSTOM;
    storage.set('theme', id);
    storage.set('custom-theme', { ...custom, tone: toneOf(custom) });
    this.show();
  },

  /** @param isPlain Sem tema, como na tela do PIN: quem ainda não conectou não escolheu nenhum. */
  show({ isPlain = false } = {}) {
    const { id, page = custom.color } = isPlain ? DEFAULT : this.current;
    const root = document.documentElement;
    mixPaints(root.style);
    showPhoto(isPlain ? null : custom.photo);
    for (const element of [root, document.querySelector('.deck')]) if (element) this.dress(element, id);
    document.querySelector('meta[name="theme-color"]').content = page;
    document.querySelector('meta[name="color-scheme"]').content = id === 'white' || root.dataset.tone === 'light' ? 'light' : 'dark';
  },

  /** Faz um elemento seguir um tema. */
  dress(element, id = this.current.id) {
    const isCustom = id === CUSTOM;
    const look = { theme: id, tone: isCustom && toneOf(custom), shape: isCustom && custom.shape };
    for (const [name, value] of Object.entries(look)) {
      if (value) element.dataset[name] = value;
      else delete element.dataset[name];
    }
  },
};

/** De que lado fica o texto: claro sobre "dark" e "photo", escuro sobre "light". */
function toneOf({ color, photo }) {
  if (photo) return 'photo';
  return luminanceOf(color) > LIGHT ? 'light' : 'dark';
}

/** Do fundo escolhido saem todas as outras cores; ver themes.css. */
function mixPaints(style) {
  const { color } = custom;
  const luminance = luminanceOf(color);
  const isLight = toneOf(custom) === 'light';
  const distance = isLight ? (luminance - LIGHT) / (1 - LIGHT) : 1 - luminance / LIGHT;
  style.setProperty('--custom', color);
  style.setProperty('--paper', isLight ? lighten(color, PAPER.light) : deepen(color, PAPER.dark));
  style.setProperty('--softness', `${Math.round(MAX_SOFTNESS * Math.max(0, distance))}%`);
}

/** Enquanto ela não chega, aparece o tom dela ou a foto de antes. */
async function showPhoto(id) {
  if (id === wantedPhoto) return;
  wantedPhoto = id;
  const isWanted = () => wantedPhoto === id;
  const path = `/api/images/${id}`;
  const image = id && await loadImage(path, isWanted);
  if (!isWanted()) return;
  document.documentElement.style.setProperty('--photo', image ? `url("${path}")` : 'none');
  if (!image) wantedPhoto = null; // tenta de novo na próxima conexão
}
