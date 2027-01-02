import { storage } from './dom.js';
import { installation } from './install.js';

const PING_INTERVAL = 4000;
const MAX_SILENCE = 9000;
const RESUME_REPLY_LIMIT = 1500;
const SESSION_LIMIT = 3000;
const OPEN_LIMIT = 5000;
const REPLY_LIMIT = 7000;
const UPLOAD_LIMIT = 30_000;
const RECOVERY_LIMIT = 10_000;
const RETRY_DELAYS = [300, 700, 1500, 3000, 5000];
/** Um PC desligado não responde nada. Uma recusa, como a do Chrome ao certificado, chega na hora. */
const REFUSAL_LIMIT = 800;
/** Uma tentativa só pode ter sido um soluço da rede. */
const ATTEMPTS_TO_BELIEVE = 3;

/** Códigos de fechamento enviados pelo PC. */
const CLOSED_BY_PC = 1001;
const ACCESS_REVOKED = 4001;

/**
 * Mantém o WebSocket com o PC. Reconecta sozinha e percebe quedas silenciosas, como quando o
 * celular sai do alcance do Wi-Fi sem que o sistema avise.
 *
 * Eventos: "state", "theme" (com "theme", o em uso, e "customTheme", o que a pessoa montou), "layout" (com as páginas),
 * "live" (o que muda sozinho) e "unpaired" (com a sessão).
 */
export class Connection extends EventTarget {
  /** "connecting", "online" ou "offline". */
  state = 'connecting';
  /**
   * Por que está offline: "no-wifi", "mobile-data", "pc-closed", "permission" (o PC responde, mas o Chrome
   * esqueceu que a pessoa aceitou o certificado) ou "unreachable".
   */
  reason = null;
  pcName = storage.get('pc-name', '');
  latency = null;

  #active = false;
  #socket = null;
  #attempt = 0;
  #failures = 0;
  /** Tentativas seguidas recusadas na hora e tentativas seguidas sem resposta nenhuma. */
  #refusals = 0;
  #silences = 0;
  /** O PC sumiu ou respondeu depois de avisar que ia fechar. Se então recusar, não é por estar fechado. */
  #isGoodbyeOld = false;
  #lastSeq = 0;
  #lastHeard = 0;
  #retryTimer = null;
  #openTimer = null;
  #pingTimer = null;
  #resumeTimer = null;
  #replies = new Map();

  constructor() {
    super();
    addEventListener('online', () => this.#retryNow());
    addEventListener('offline', () => { if (this.#active) this.#fail(); });
    // Na primeira vez, quem abre a conexão é start().
    addEventListener('pageshow', ({ persisted }) => { if (persisted) this.#resume(); });
    navigator.connection?.addEventListener('change', () => this.#retryNow());
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible') this.#resume();
    });
  }

  start() {
    this.#active = true;
    this.#retryNow();
  }

  /**
   * Toca um botão e devolve { ok, message, confirm }. Com "confirm", nada aconteceu ainda: o PC quer um segundo toque.
   * @param confirmed É o segundo toque.
   */
  press(buttonId, confirmed) { return this.#ask({ type: 'press', button: buttonId, confirmed }); }

  /** Pede uma mudança no painel e devolve { ok, message, id }, com o que ela criou. */
  edit(change) { return this.#ask({ type: 'edit', edit: change }); }

  /** Busca o que pode ser posto em uma tecla: { groups, buttons }. Em caso de falha, { ok: false, message }. */
  loadCatalog() { return this.#ask({ type: 'catalog' }); }

  /**
   * Manda a foto do tema. Devolve o identificador dela no PC, ou nulo se não chegou.
   * Escolher a foto tira o painel da frente, e a conexão pode ter caído nesse tempo: antes, espera ela voltar.
   */
  async sendPhoto(blob) {
    if (!await this.#waitForPc()) return null;
    try {
      const response = await fetch('/api/photo', { method: 'POST', body: blob, signal: AbortSignal.timeout(UPLOAD_LIMIT) });
      return response.ok ? (await response.json()).id : null;
    } catch {
      return null;
    }
  }

  /** Espera até haver uma conexão com sinal recente. Devolve se houve. */
  async #waitForPc() {
    const deadline = Date.now() + RECOVERY_LIMIT;
    while (this.state !== 'online' || Date.now() - this.#lastHeard > PING_INTERVAL) {
      if (Date.now() > deadline) return false;
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    return true;
  }

  /** Sem conexão, o pedido é descartado, nunca guardado para depois. */
  #ask(message) {
    if (this.state !== 'online') return Promise.resolve({ ok: false, message: 'Sem conexão com o PC.' });
    return new Promise((resolve) => {
      const seq = this.#send(message);
      const limit = setTimeout(() => this.#reply(seq, { ok: false, message: 'O PC não respondeu.' }), REPLY_LIMIT);
      this.#replies.set(seq, (result) => {
        clearTimeout(limit);
        resolve(result);
      });
    });
  }

  #retryNow() {
    if (!this.#active || this.state === 'online') return;
    this.#failures = 0;
    this.#open();
  }

  async #open() {
    clearTimeout(this.#retryTimer);
    this.#release(); // uma tentativa pela metade deixaria duas conexões, e a esquecida derrubaria o painel ao morrer
    const attempt = this.#attempt;
    // Pergunta antes de abrir o WebSocket: quando ele é recusado, o navegador não diz se faltou
    // o PIN ou se o PC sumiu.
    const startedAt = performance.now();
    const session = await fetchSession();
    if (attempt !== this.#attempt || !this.#active) return;
    if (!session) {
      const isRefused = performance.now() - startedAt < REFUSAL_LIMIT;
      this.#refusals = isRefused ? this.#refusals + 1 : 0;
      this.#silences = isRefused ? 0 : this.#silences + 1;
      this.#isGoodbyeOld ||= this.#silences >= ATTEMPTS_TO_BELIEVE;
      this.#fail();
      return;
    }

    this.#isGoodbyeOld = true;
    this.pcName = session.pc;
    storage.set('pc-name', session.pc);
    if (!session.paired) {
      this.#active = false;
      this.#release();
      this.#setState('connecting');
      this.dispatchEvent(new CustomEvent('unpaired', { detail: session }));
      return;
    }

    const socket = this.#socket = new WebSocket(`wss://${location.host}/ws`);
    this.#openTimer = setTimeout(() => this.#fail(), OPEN_LIMIT);
    let isOpen = false;
    socket.onopen = () => {
      isOpen = true;
      clearTimeout(this.#openTimer);
    };
    socket.onmessage = ({ data }) => this.#receive(JSON.parse(data));
    socket.onclose = ({ code }) => {
      clearTimeout(this.#openTimer);
      // O PC acabou de responder, mas por uma conexão antiga: o Chrome recusou abrir outra.
      if (!isOpen) this.#refusals++;
      if (code === ACCESS_REVOKED) this.#open();
      else this.#fail(code === CLOSED_BY_PC ? 'pc-closed' : undefined);
    };
  }

  #receive(message) {
    this.#lastHeard = Date.now();
    clearTimeout(this.#resumeTimer);
    switch (message.type) {
      case 'hello':
        if (reloadIfOutdated(message.panelVersion)) return;
        this.#failures = 0;
        this.#refusals = this.#silences = 0;
        this.#isGoodbyeOld = false;
        clearInterval(this.#pingTimer);
        this.#pingTimer = setInterval(() => this.#checkPulse(), PING_INTERVAL);
        this.#setState('online');
        this.#ping();
        break;
      case 'layout':
        this.dispatchEvent(new CustomEvent('theme', { detail: message }));
        this.dispatchEvent(new CustomEvent('layout', { detail: message.pages }));
        break;
      case 'live':
        this.dispatchEvent(new CustomEvent('live', { detail: message }));
        break;
      case 'pong':
      case 'result':
      case 'catalog':
        this.#reply(message.seq, message);
        break;
    }
  }

  #checkPulse() {
    if (Date.now() - this.#lastHeard > MAX_SILENCE) this.#fail();
    else this.#ping();
  }

  #ping() {
    const startedAt = performance.now();
    const seq = this.#send({ type: 'ping' });
    this.#replies.set(seq, () => { this.latency = Math.round(performance.now() - startedAt); });
  }

  /** A tela acendeu ou a página voltou: confere na hora, sem esperar o próximo pulso. */
  #resume() {
    if (!this.#active) return;
    if (this.state !== 'online') {
      this.#retryNow();
      return;
    }
    if (Date.now() - this.#lastHeard < PING_INTERVAL) return;
    this.#ping();
    clearTimeout(this.#resumeTimer);
    this.#resumeTimer = setTimeout(() => {
      this.#fail();
      this.#retryNow();
    }, RESUME_REPLY_LIMIT);
  }

  #fail(reason = this.#guessReason()) {
    this.#release();
    this.#setState('offline', reason);
    const delay = RETRY_DELAYS[Math.min(this.#failures++, RETRY_DELAYS.length - 1)];
    clearTimeout(this.#retryTimer);
    this.#retryTimer = setTimeout(() => this.#open(), delay);
  }

  #guessReason() {
    if (!navigator.onLine) return 'no-wifi';
    if (navigator.connection?.type === 'cellular') return 'mobile-data';
    // Depois de um fechamento avisado, não achar o PC é o esperado: mantém a explicação.
    const isClosed = this.reason === 'pc-closed';
    const isRefused = installation.trusted === false && this.#refusals >= ATTEMPTS_TO_BELIEVE;
    if (isRefused && (!isClosed || this.#isGoodbyeOld)) return 'permission';
    return isClosed ? 'pc-closed' : 'unreachable';
  }

  /** Abandona o soquete sem esperar o navegador: em uma rede morta, o fechamento leva minutos. */
  #release() {
    this.#attempt++;
    clearTimeout(this.#openTimer);
    clearInterval(this.#pingTimer);
    clearTimeout(this.#resumeTimer);
    if (this.#socket) {
      this.#socket.onopen = this.#socket.onmessage = this.#socket.onclose = null;
      this.#socket.close();
      this.#socket = null;
    }
    for (const seq of [...this.#replies.keys()]) {
      this.#reply(seq, { ok: false, message: 'A conexão caiu antes da resposta.' });
    }
  }

  #send(message) {
    const seq = ++this.#lastSeq;
    if (this.#socket?.readyState === WebSocket.OPEN) this.#socket.send(JSON.stringify({ ...message, seq }));
    return seq;
  }

  #reply(seq, message) {
    const deliver = this.#replies.get(seq);
    this.#replies.delete(seq);
    deliver?.(message);
  }

  #setState(state, reason = null) {
    if (this.state === state && this.reason === reason) return;
    this.state = state;
    this.reason = reason;
    this.dispatchEvent(new Event('state'));
  }
}

async function fetchSession() {
  try {
    const response = await fetch('/api/session', { cache: 'no-store', signal: AbortSignal.timeout(SESSION_LIMIT) });
    return response.ok ? await response.json() : null;
  } catch {
    return null;
  }
}

/** Depois de trocar o .exe no PC, o painel aberto no celular se atualiza sozinho. */
function reloadIfOutdated(versionOnPc) {
  const versionHere = document.querySelector('meta[name="panel-version"]').content;
  if (versionOnPc === versionHere || sessionStorage.getItem('reloaded-for') === versionOnPc) return false;
  sessionStorage.setItem('reloaded-for', versionOnPc);
  location.reload();
  return true;
}
