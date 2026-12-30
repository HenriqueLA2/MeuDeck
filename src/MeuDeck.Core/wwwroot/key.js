import { h, loadImage, vibrate, vibrateError } from './dom.js';
import { icon } from './icons.js';

const BUSY_AFTER = 250;
const OLD_IMAGE_TIME = 1500;

/** Uma tecla do painel: a aparência cadastrada e, por cima dela, o que o PC informa ao vivo. */
export class Key {
  #icon = h('span', { class: 'icon' });
  #name = h('span', { class: 'name' });
  #onPress;
  #shape = null;
  #image = null;

  constructor(button, onPress) {
    this.button = button;
    this.#onPress = onPress;
    this.element = h('button', { class: 'key', type: 'button', onclick: () => this.#press() },
      this.#icon, this.#name, h('span', { class: 'tally' }));
    this.element.style.setProperty('--color', button.color);
    this.element.style.setProperty('--ink', readableInk(button.color));
    this.setLive();
  }

  /** @param live O que muda sozinho; o que faltar mantém a aparência cadastrada. */
  setLive(live = {}) {
    this.#name.textContent = live.name ?? this.button.name;
    this.element.setAttribute('aria-label', live.name ? `${this.button.name}: ${live.name}` : this.button.name);
    this.element.toggleAttribute('data-idle', live.available === false);
    // Só existe em botões de um grupo, como as cenas do OBS: diz qual é a atual.
    if (live.active == null) this.element.removeAttribute('aria-pressed');
    else this.element.setAttribute('aria-pressed', live.active);
    // Só existe em botões de aplicativo: diz se ele está aberto no PC.
    if (live.open == null) delete this.element.dataset.open;
    else this.element.dataset.open = live.open;
    this.#setIcon(live.icon ?? this.button.icon, this.button.icon === 'app' ? live.iconImage : null);
    this.#setImage(live.image ?? null);
  }

  /** @param path Ícone do próprio aplicativo. Até ele chegar, ou se falhar, fica o desenho genérico. */
  async #setIcon(shape, path) {
    const wanted = path ?? shape;
    if (wanted === this.#shape) return;
    this.#shape = wanted;
    if (!path) {
      this.#icon.replaceChildren(icon(shape));
      return;
    }
    const picture = await loadImage(path, () => this.#shape === wanted);
    if (picture) this.#icon.replaceChildren(picture);
    else if (this.#shape === wanted) this.#shape = null; // tenta outra vez na próxima novidade do PC
  }

  /** Só troca depois de a imagem nova chegar, para a tecla não piscar entre duas músicas. */
  async #setImage(path) {
    if (path === this.#image) return;
    this.#image = path;
    const isWanted = () => this.#image === path;
    // Se ela demorar, melhor ficar sem capa do que com a da música anterior.
    const late = setTimeout(() => isWanted() && this.#showImage(null), OLD_IMAGE_TIME);
    const image = path && await loadImage(path, isWanted);
    clearTimeout(late);
    if (!isWanted()) return;
    this.#showImage(image ? path : null);
    if (!image) this.#image = null;
  }

  #showImage(path) {
    this.element.toggleAttribute('data-image', Boolean(path));
    this.element.style.setProperty('--image', path ? `url("${path}")` : 'none');
  }

  async #press() {
    vibrate(12);
    const busy = setTimeout(() => this.element.setAttribute('aria-busy', 'true'), BUSY_AFTER);
    const ok = await this.#onPress(this.button);
    clearTimeout(busy);
    this.element.removeAttribute('aria-busy');

    delete this.element.dataset.result;
    void this.element.offsetWidth; // sem isto, a animação não recomeça em toques seguidos
    this.element.dataset.result = ok ? 'ok' : 'error';
    if (!ok) vibrateError();
  }
}

/** Texto branco ou escuro: o que se ler melhor sobre a cor escolhida para a tecla. */
function readableInk(color) {
  const channels = /^#([\da-f]{2})([\da-f]{2})([\da-f]{2})$/i.exec(color);
  if (!channels) return '#ffffff';
  const [r, g, b] = channels.slice(1).map((hex) => {
    const value = parseInt(hex, 16) / 255;
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  });
  const luminance = 0.2126 * r + 0.7152 * g + 0.0722 * b;
  return 1.05 / (luminance + 0.05) >= 3.6 ? '#ffffff' : '#0d0f12';
}
