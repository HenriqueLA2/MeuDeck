import { h } from './dom.js';
import { icon } from './icons.js';
import { Key } from './key.js';

const TOAST_TIME = 3500;
const HELP_AFTER = 12000;
/** Sobras menores que isto são arredondamento, e não teclas escondidas. */
const HIDDEN_KEYS = 8;

const OFFLINE_TEXT = {
  'no-wifi': 'O celular está sem Wi-Fi.',
  'mobile-data': 'O celular está nos dados móveis. Conecte ao Wi-Fi de casa.',
  'pc-closed': 'O MeuDeck foi fechado no PC.',
};

/** O painel: a grade de teclas e a barra com a música atual ou o estado da conexão. */
export class Deck {
  #keys = [];
  #signature = null;
  #live = {};
  #nowPlaying = null;
  #pcName = null;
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
    this.#grid.addEventListener('scroll', () => this.#markHiddenKeys(), { passive: true });
  }

  setLayout(pages) {
    // A mesma lista chega a cada reconexão; redesenhar à toa apagaria as luzes por um instante.
    const signature = JSON.stringify(pages);
    if (signature === this.#signature) return;
    this.#signature = signature;
    // Só mexe nas teclas que mudaram: tirar as outras da página, mesmo para pôr de volta, faria todas
    // acenderem de novo a cada cena nova no OBS.
    const current = new Map(this.#keys.map((key) => [JSON.stringify(key.button), key]));
    this.#keys = pages.flatMap((page) => page.buttons)
      .map((button) => current.get(JSON.stringify(button)) ?? new Key(button, (pressed) => this.#press(pressed)));
    for (const key of current.values()) if (!this.#keys.includes(key)) key.element.remove();
    this.#keys.forEach((key, order) => {
      key.element.style.setProperty('--order', order);
      const occupant = this.#grid.children[order] ?? null;
      if (occupant !== key.element) this.#grid.insertBefore(key.element, occupant);
    });
    this.#applyLive();
    this.#fillSlots();
  }

  /** O que muda sozinho: a aparência das teclas, pelo identificador, e a música atual. */
  setLive({ buttons, nowPlaying }) {
    this.#live = buttons;
    this.#nowPlaying = nowPlaying ?? null;
    this.#applyLive();
    if (this.#pcName !== null) this.#showOnlineStatus();
  }

  setConnection({ state, reason, pcName }) {
    clearTimeout(this.#helpTimer);
    this.element.dataset.light = state === 'online' ? 'on' : 'off';
    this.#lamp.dataset.state = state;
    this.#pcName = state === 'online' ? pcName : null;
    if (state === 'online') {
      this.#showOnlineStatus();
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

  #applyLive() {
    for (const key of this.#keys) key.setLive(this.#live[key.button.id]);
  }

  #showOnlineStatus() {
    if (!this.#nowPlaying) {
      this.#status.textContent = this.#pcName;
      return;
    }
    const { title, artist } = this.#nowPlaying;
    this.#status.replaceChildren(h('strong', {}, title), h('span', {}, artist));
  }

  async #press(button) {
    const { ok, message } = await this.#onPress(button);
    if (message) this.toast(message, ok ? 'info' : 'error');
    return ok;
  }

  /** Desenha as vagas livres até preencher a tela, como em um deck físico. */
  #fillSlots() {
    const style = getComputedStyle(this.#grid);
    const gap = parseFloat(style.rowGap);
    const rowHeight = parseFloat(style.gridAutoRows) + gap;
    if (!rowHeight) return;
    const columns = style.gridTemplateColumns.split(' ').length;
    const rows = Math.max(
      Math.floor((this.#grid.clientHeight - parseFloat(style.paddingTop) * 2 + gap + 1) / rowHeight),
      Math.ceil(this.#keys.length / columns));
    const wanted = Math.max(0, rows * columns - this.#keys.length);
    const slots = [...this.#grid.querySelectorAll('.slot')];
    slots.slice(wanted).forEach((slot) => slot.remove());
    for (let i = slots.length; i < wanted; i++) this.#grid.append(h('span', { class: 'slot' }));
    this.#markHiddenKeys();
  }

  #markHiddenKeys() {
    const { scrollHeight, clientHeight, scrollTop } = this.#grid;
    this.#grid.toggleAttribute('data-more', scrollHeight - clientHeight - scrollTop > HIDDEN_KEYS);
  }
}
