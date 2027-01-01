const pad = (value) => String(value).padStart(2, '0');

/** 5:07 ou 1:02:03. */
function format(seconds) {
  const [hours, minutes] = [Math.floor(seconds / 3600), Math.floor(seconds / 60) % 60];
  return hours ? `${hours}:${pad(minutes)}:${pad(seconds % 60)}` : `${minutes}:${pad(seconds % 60)}`;
}

/** Um tempo que anda sozinho. O PC só diz onde ele estava: uma mensagem por segundo gastaria a bateria à toa. */
export class Clock {
  #element;
  #timer = null;

  /** @param element Onde escrever. Fora da tela, o relógio para. */
  constructor(element) { this.#element = element; }

  /** @param elapsed Quanto já se passou, em milissegundos. */
  start(elapsed) {
    this.stop();
    const origin = performance.now() - elapsed;
    const tick = () => {
      const time = performance.now() - origin;
      this.#element.textContent = format(Math.floor(time / 1000));
      if (this.#element.isConnected) this.#timer = setTimeout(tick, 1000 - (time % 1000));
    };
    tick();
  }

  stop() { clearTimeout(this.#timer); }
}
