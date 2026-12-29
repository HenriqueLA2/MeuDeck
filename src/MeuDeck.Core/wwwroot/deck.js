import { h, vibrate, vibrateError } from './dom.js';
import { icon } from './icons.js';

const BUSY_AFTER = 250;
const TOAST_TIME = 3500;
const HELP_AFTER = 12000;

const OFFLINE_TEXT = {
  'no-wifi': 'O celular está sem Wi-Fi.',
  'mobile-data': 'O celular está nos dados móveis. Conecte ao Wi-Fi de casa.',
  'pc-closed': 'O MeuDeck foi fechado no PC.',
};

/** O painel: a grade de teclas e a barra com o estado da conexão. */
export class Deck {
  #buttons = [];
  #signature = null;
  #onPress;
  #helpTimer = null;
  #toastTimer = null;
  #grid = h('div', { class: 'grid' });
  #lamp = h('span', { class: 'lamp' });
  #status = h('p', { class: 'status', role: 'status' });
  #toast = h('p', { class: 'toast', role: 'alert' });
  #fullscreen = h('button', { class: 'command', type: 'button' });

  constructor({ onPress, onToggleFullscreen, onOpenSettings }) {
    this.#onPress = onPress;
    this.#fullscreen.addEventListener('click', onToggleFullscreen);
    this.setFullscreen(false);
    this.element = h('main', { class: 'deck', 'data-light': 'off' },
      h('div', { class: 'area' }, this.#grid),
      h('footer', { class: 'bar' },
        this.#lamp, this.#status, this.#fullscreen,
        h('button', { class: 'command', type: 'button', 'aria-label': 'Ajustes', onclick: onOpenSettings }, icon('settings'))),
      this.#toast);
    new ResizeObserver(() => this.#fillSlots()).observe(this.#grid);
  }

  setLayout(pages) {
    // A mesma lista chega a cada reconexão; redesenhar à toa apagaria as luzes por um instante.
    const signature = JSON.stringify(pages);
    if (signature === this.#signature) return;
    this.#signature = signature;
    this.#buttons = pages.flatMap((page) => page.buttons);
    this.#grid.replaceChildren(...this.#buttons.map((button, i) => this.#createKey(button, i)));
    this.#fillSlots();
  }

  setConnection({ state, reason, pcName }) {
    clearTimeout(this.#helpTimer);
    this.element.dataset.light = state === 'online' ? 'on' : 'off';
    this.#lamp.dataset.state = state;
    if (state === 'online') {
      this.#status.textContent = pcName;
      return;
    }
    this.#toast.removeAttribute('data-visible');
    if (state === 'connecting') {
      this.#status.textContent = `Conectando a ${pcName || 'seu PC'}`;
      return;
    }
    this.#status.textContent = OFFLINE_TEXT[reason] ?? `Sem conexão com ${pcName || 'o PC'}. Tentando de novo.`;
    if (reason !== 'unreachable') return;
    this.#helpTimer = setTimeout(() => {
      this.#status.textContent = `Sem conexão com ${pcName || 'o PC'}. Ele está ligado e na mesma rede?`;
    }, HELP_AFTER);
  }

  setFullscreen(active) {
    this.#fullscreen.replaceChildren(icon(active ? 'exit-fullscreen' : 'enter-fullscreen'));
    this.#fullscreen.setAttribute('aria-label', active ? 'Sair da tela cheia' : 'Tela cheia');
  }

  toast(text, kind = 'info') {
    clearTimeout(this.#toastTimer);
    this.#toast.textContent = text;
    this.#toast.dataset.kind = kind;
    this.#toast.setAttribute('data-visible', '');
    this.#toastTimer = setTimeout(() => this.#toast.removeAttribute('data-visible'), TOAST_TIME);
  }

  #createKey(button, order) {
    const key = h('button', { class: 'key', type: 'button', onclick: () => this.#press(button, key) },
      icon(button.icon), h('span', { class: 'name' }, button.name));
    key.style.setProperty('--color', button.color);
    key.style.setProperty('--ink', readableInk(button.color));
    key.style.setProperty('--order', order);
    return key;
  }

  async #press(button, key) {
    vibrate(12);
    const busy = setTimeout(() => key.setAttribute('aria-busy', 'true'), BUSY_AFTER);
    const result = await this.#onPress(button);
    clearTimeout(busy);
    key.removeAttribute('aria-busy');

    delete key.dataset.result;
    void key.offsetWidth; // sem isto, a animação não recomeça em toques seguidos
    key.dataset.result = result.ok ? 'ok' : 'error';
    if (!result.ok) vibrateError();
    if (result.message) this.toast(result.message, result.ok ? 'info' : 'error');
  }

  /** Desenha as vagas livres até preencher a tela, como em um deck físico. */
  #fillSlots() {
    const style = getComputedStyle(this.#grid);
    const gap = parseFloat(style.rowGap);
    const rowHeight = parseFloat(style.gridAutoRows) + gap;
    if (!rowHeight) return;
    const columns = style.gridTemplateColumns.split(' ').length;
    const rows = Math.max(
      Math.floor((this.#grid.clientHeight + gap + 1) / rowHeight),
      Math.ceil(this.#buttons.length / columns));
    const wanted = Math.max(0, rows * columns - this.#buttons.length);
    const slots = [...this.#grid.querySelectorAll('.slot')];
    slots.slice(wanted).forEach((slot) => slot.remove());
    for (let i = slots.length; i < wanted; i++) this.#grid.append(h('span', { class: 'slot' }));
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
