// Um celular sem navegador: fala com o PC pelo mesmo caminho do painel e diz o que veria na tela.
const fs = require('node:fs');

process.env.NODE_TLS_REJECT_UNAUTHORIZED = '0'; // o certificado é do próprio PC
process.removeAllListeners('warning');

class PocketPhone {
  #socket;
  #lastSeq = 0;
  #listeners = new Set();

  /** @param keyFile Onde guardar a chave, para as próximas vezes não precisarem do PIN. */
  static async connect(url, pin, keyFile) {
    if (!fs.existsSync(keyFile)) {
      const answer = await fetch(`${url}/api/pair`, {
        method: 'POST',
        headers: { 'content-type': 'application/json', origin: url },
        body: JSON.stringify({ pin, device: 'Celular do teste' }),
      });
      if (!answer.ok) throw new Error(`O PC recusou o PIN: ${answer.status}`);
      fs.writeFileSync(keyFile, answer.headers.get('set-cookie').split(';')[0]);
    }
    const phone = new PocketPhone();
    const socket = phone.#socket = new WebSocket(`${url.replace('https', 'wss')}/ws`, { headers: { cookie: fs.readFileSync(keyFile, 'utf8'), origin: url } });
    socket.addEventListener('message', ({ data }) => {
      const message = JSON.parse(data);
      if (message.type === 'layout') phone.buttons = message.pages.flatMap((page) => page.buttons);
      if (message.type === 'live') phone.live = message;
      for (const listener of phone.#listeners) listener(message);
    });
    await phone.#until(() => phone.buttons && phone.live, 'o painel chegar');
    return phone;
  }

  /** Toca em uma tecla, pelo nome cadastrado, e devolve { ok, message, ms }. */
  async press(name) {
    const seq = ++this.#lastSeq;
    const start = performance.now();
    let result = null;
    const listen = (message) => { if (message.type === 'result' && message.seq === seq) result = message; };
    this.#listeners.add(listen);
    this.#socket.send(JSON.stringify({ type: 'press', button: this.#find(name).id, seq }));
    await this.#until(() => result, `resposta para "${name}"`);
    this.#listeners.delete(listen);
    return { ok: result.ok, message: result.message, ms: Math.round(performance.now() - start) };
  }

  /** O que a tecla mostra agora. */
  see(name) { return this.live.buttons[this.#find(name).id]; }

  /** Espera o painel mostrar algo. */
  waitFor(check, what, seconds = 10) { return this.#until(() => check(this), what, seconds); }

  #find(name) {
    const button = this.buttons.find((candidate) => candidate.name === name);
    if (!button) throw new Error(`Não há tecla "${name}".`);
    return button;
  }

  #until(check, what, seconds = 10) {
    if (check()) return Promise.resolve();
    return new Promise((resolve, reject) => {
      const finish = (end) => { clearTimeout(timer); this.#listeners.delete(look); end(); };
      const look = () => { if (check()) finish(resolve); };
      const timer = setTimeout(() => finish(() => reject(new Error(`Tempo esgotado: ${what}. ${JSON.stringify(this.live?.nowPlaying)}`))), seconds * 1000);
      this.#listeners.add(look);
      this.#socket.addEventListener('close', ({ code }) => finish(() => reject(new Error(`A conexão fechou: ${code}`))));
    });
  }
}

/** Roda e sai, com o erro em uma linha só. */
const run = (main) => main().then(() => process.exit(0), (error) => {
  console.error(error.message);
  process.exit(1);
});

module.exports = { PocketPhone, run };
