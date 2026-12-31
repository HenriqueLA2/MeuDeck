import { storage } from './dom.js';

/** Quanto esperar pelo PC antes de deixar a tela apagar. Dá tempo de ele reiniciar. */
const REST_AFTER = 5 * 60_000;

/**
 * Tela cheia e tela sempre acesa.
 *
 * O navegador solta o bloqueio da tela sempre que a página some da frente, então ele é pedido de
 * novo a cada volta. Já a tela cheia só pode ser ligada em resposta a um toque.
 *
 * Com o PC desligado, não há por que passar a noite com a tela acesa: depois de um tempo sem ele, a
 * tela volta a apagar como em qualquer página.
 *
 * Evento: "change".
 */
export class DeviceScreen extends EventTarget {
  /** "on", "off", "resting" (sem o PC, a tela pode apagar), "denied" ou "unsupported". */
  awake = 'off';

  /** Aberto pelo ícone da tela inicial: o próprio Android mostra em tela cheia. */
  installed = matchMedia('(display-mode: fullscreen), (display-mode: standalone)').matches;

  #lock = null;
  #requesting = false;
  #connected = null;
  #isResting = false;
  #restTimer = null;
  #leftOnPurpose = false;

  constructor() {
    super();
    document.addEventListener('visibilitychange', () => this.#stayAwake());
    document.addEventListener('fullscreenchange', () => this.#notify());
    this.connected = false;
    this.#stayAwake();
  }

  /** Se o painel está conectado ao PC. */
  set connected(value) {
    if (value === this.#connected) return;
    this.#connected = value;
    clearTimeout(this.#restTimer);
    if (value) {
      this.#isResting = false;
      this.#stayAwake();
      return;
    }
    this.#restTimer = setTimeout(() => {
      this.#isResting = true;
      if (this.#lock) this.#lock.release();
      else if (this.keepAwake) this.#setAwake('resting');
    }, REST_AFTER);
  }

  get keepAwake() { return storage.get('keep-awake', true); }

  set keepAwake(value) {
    storage.set('keep-awake', value);
    if (value) this.#stayAwake();
    else this.#lock?.release();
  }

  get autoFullscreen() { return storage.get('auto-fullscreen', true); }

  set autoFullscreen(value) { storage.set('auto-fullscreen', value); }

  get isFullscreen() { return document.fullscreenElement !== null; }

  /** Chamado a cada toque no painel, quando o navegador permite as duas coisas. */
  handleTap() {
    if (this.awake === 'denied') this.#stayAwake();
    if (this.autoFullscreen && !this.#leftOnPurpose && !this.isFullscreen && !this.installed) this.#enterFullscreen();
  }

  toggleFullscreen() {
    this.#leftOnPurpose = this.isFullscreen;
    if (this.isFullscreen) document.exitFullscreen();
    else this.#enterFullscreen();
  }

  #enterFullscreen() {
    // Recusar é possível e inofensivo: o painel continua na janela normal.
    document.documentElement.requestFullscreen?.({ navigationUI: 'hide' }).catch(() => {});
  }

  async #stayAwake() {
    if (!this.keepAwake || this.#isResting || this.#lock || this.#requesting || document.visibilityState !== 'visible') return;
    if (!('wakeLock' in navigator)) {
      this.#setAwake('unsupported');
      return;
    }
    this.#requesting = true;
    try {
      this.#lock = await navigator.wakeLock.request('screen');
      this.#lock.addEventListener('release', () => {
        this.#lock = null;
        this.#setAwake(this.#isResting ? 'resting' : 'off');
      });
      this.#setAwake('on');
    } catch {
      this.#setAwake('denied');
    } finally {
      this.#requesting = false;
    }
  }

  #setAwake(awake) {
    this.awake = awake;
    this.#notify();
  }

  #notify() { this.dispatchEvent(new Event('change')); }
}
