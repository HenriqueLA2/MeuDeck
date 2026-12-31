import { h, vibrate, vibrateError } from './dom.js';
import { icon } from './icons.js';

const LENGTH = 6;
const KEYS = ['1', '2', '3', '4', '5', '6', '7', '8', '9', null, '0', 'backspace'];
const ERROR_TIME = 450;

/** Teclado do PIN: usa a mesma grade do painel, com uma luz para cada dígito. */
export class PinScreen {
  #digits = '';
  #busy = false;
  #lockTimer = null;
  #onSubmit;
  #onPaired;
  #lights = Array.from({ length: LENGTH }, () => h('span', { class: 'light' }));
  #message = h('p', { class: 'message', role: 'status' });

  /** @param pin O PIN que veio no QR code, se veio. */
  constructor({ pc, retryAfterSeconds }, { pin, onSubmit, onPaired }) {
    this.#onSubmit = onSubmit;
    this.#onPaired = onPaired;
    this.element = h('main', { class: 'pin' },
      h('div', { class: 'pin-text' },
        h('h1', {}, 'Digite o PIN'),
        h('p', {}, `Ele aparece na janela do MeuDeck em ${pc}.`),
        h('div', { class: 'lights', 'aria-hidden': 'true' }, this.#lights),
        this.#message),
      h('div', { class: 'keypad' }, KEYS.map((key) => this.#createKey(key))));
    addEventListener('keydown', this.#onKeyDown);
    if (retryAfterSeconds > 0) this.#lock(retryAfterSeconds);
    else if (pin) {
      this.#show(pin);
      this.#submit({ isFromCode: true });
    }
  }

  destroy() {
    removeEventListener('keydown', this.#onKeyDown);
    clearInterval(this.#lockTimer);
  }

  #createKey(key) {
    if (key === null) return h('span', { class: 'slot' });
    if (key === 'backspace') {
      return h('button', { class: 'key', type: 'button', 'aria-label': 'Apagar', onclick: () => this.#erase() }, icon(key));
    }
    return h('button', { class: 'key', type: 'button', onclick: () => this.#type(key) }, key);
  }

  #onKeyDown = (event) => {
    if (/^\d$/.test(event.key)) this.#type(event.key);
    else if (event.key === 'Backspace') this.#erase();
  };

  #type(digit) {
    if (this.#busy || this.#lockTimer || this.#digits.length === LENGTH) return;
    vibrate(8);
    if (this.#digits === '') this.#say('');
    this.#show(this.#digits + digit);
    if (this.#digits.length === LENGTH) this.#submit();
  }

  #erase() {
    if (!this.#busy) this.#show(this.#digits.slice(0, -1));
  }

  async #submit({ isFromCode = false } = {}) {
    this.#busy = true;
    if (!isFromCode) this.#onSubmit();
    const response = await sendPin(this.#digits);
    if (response?.status === 204) {
      this.#onPaired();
      return;
    }
    if (response) await this.#showError();
    this.#show('');
    this.#busy = false;
    if (!response) {
      this.#say('Sem resposta do PC. Confira se o MeuDeck está aberto.');
      return;
    }
    const { attemptsLeft, retryAfterSeconds } = await response.json().catch(() => ({}));
    if (retryAfterSeconds) this.#lock(retryAfterSeconds);
    else if (attemptsLeft === undefined) this.#say('O PC não conseguiu autorizar este celular. Tente de novo.');
    else if (isFromCode) this.#say('Este QR code é antigo. Digite o PIN que aparece agora no PC.');
    else if (attemptsLeft === 1) this.#say('PIN incorreto. Mais um erro bloqueia novas tentativas.');
    else this.#say(`PIN incorreto. Restam ${attemptsLeft} tentativas.`);
  }

  #lock(seconds) {
    const until = Date.now() + seconds * 1000;
    const update = () => {
      const left = Math.ceil((until - Date.now()) / 1000);
      if (left > 0) {
        this.#say(`Muitos erros seguidos. Tente de novo em ${formatClock(left)}.`);
        return;
      }
      clearInterval(this.#lockTimer);
      this.#lockTimer = null;
      this.element.removeAttribute('data-locked');
      this.#say('Pode tentar de novo.');
    };
    this.element.setAttribute('data-locked', '');
    this.#lockTimer = setInterval(update, 500);
    update();
  }

  async #showError() {
    vibrateError();
    this.element.setAttribute('data-wrong', '');
    await new Promise((resolve) => setTimeout(resolve, ERROR_TIME));
    this.element.removeAttribute('data-wrong');
  }

  #show(digits) {
    this.#digits = digits;
    this.#lights.forEach((light, i) => {
      light.textContent = digits[i] ?? '';
      light.toggleAttribute('data-on', i < digits.length);
    });
  }

  #say(text) {
    if (this.#message.textContent !== text) this.#message.textContent = text;
  }
}

async function sendPin(pin) {
  try {
    return await fetch('/api/pair', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ pin, device: await describeDevice() }),
      signal: AbortSignal.timeout(5000),
    });
  } catch {
    return null;
  }
}

/** Algo como "SM-S911B, Android 15", para reconhecer o aparelho na lista do PC. */
async function describeDevice() {
  try {
    const { model, platform, platformVersion } =
      await navigator.userAgentData.getHighEntropyValues(['model', 'platformVersion']);
    const system = platform === 'Android' ? `Android ${platformVersion.split('.')[0]}` : platform;
    return [model, system].filter(Boolean).join(', ');
  } catch {
    return /Android/.test(navigator.userAgent) ? 'Celular Android' : 'Navegador';
  }
}

/** 90 vira "1:30". */
const formatClock = (seconds) => `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`;
