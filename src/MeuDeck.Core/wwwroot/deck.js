import { Clock } from './clock.js';
import { h, storage, vibrateError } from './dom.js';
import { KeyDrag } from './drag.js';
import { icon } from './icons.js';
import { Key } from './key.js';
import { Pages } from './pages.js';

const TOAST_TIME = 3500;
/** Um aviso longo espera quem o lê. */
const READING_TIME = 65;
const UNDO_TIME = 7000;
const HELP_AFTER = 12000;
const MAX_HOLD_TIPS = 3;
/** Quanto a tecla espera pelo segundo toque. Um toque duplo sem querer é mais rápido que o mínimo. */
const CONFIRM_TIME = 4000;
const CONFIRM_AFTER = 350;

const OFFLINE_TEXT = {
  'no-wifi': 'O celular está sem Wi-Fi.',
  'mobile-data': 'O celular está nos dados móveis. Conecte ao Wi-Fi de casa.',
  'pc-closed': 'O MeuDeck foi fechado no PC.',
  permission: 'O Chrome esqueceu a sua confirmação.',
};

/** A live ou a gravação em andamento, na barra: aparece mesmo sem uma tecla para ela, como a luz na porta de um estúdio. */
class Sign {
  #text = h('span', {});
  #clock = new Clock(this.#text);

  constructor(kind, shape, label) {
    this.element = h('p', { class: 'sign', 'data-kind': kind, role: 'img', 'aria-label': label, hidden: true }, icon(shape), this.#text);
  }

  /** @param output { elapsed, isPaused, isReconnecting }, ou nada se não há uma em andamento. */
  show(output) {
    this.#clock.stop();
    this.element.hidden = !output;
    this.element.toggleAttribute('data-trouble', output?.isReconnecting === true);
    if (!output) return;
    if (output.isReconnecting) this.#text.textContent = 'caiu';
    else if (output.isPaused) this.#text.textContent = 'pausada';
    else this.#clock.start(output.elapsed);
  }
}

/**
 * O painel: as páginas de teclas e a barra com a música atual ou o estado da conexão. Durante a edição,
 * tocar em uma tecla abre as opções dela, em vez de agir no PC.
 */
export class Deck {
  #keys = [];
  #layout = [];
  #signature = null;
  #waiting = null;
  #live = {};
  #nowPlaying = null;
  #pcName = null;
  #isEditing = false;
  /** A edição foi aberta segurando uma tecla, e nada mudou desde então. */
  #isUnintended = false;
  #backGesture = null;
  /** A tecla que espera um segundo toque: { key, since, timer }. */
  #armed = null;
  #options;
  #pages;
  #drag;
  #offlineSince = null;
  #helpTimer = null;
  #toastTimer = null;
  #lamp = h('span', { class: 'lamp' });
  #status = h('p', { class: 'status', role: 'status' });
  #liveSign = new Sign('live', 'signal', 'Ao vivo');
  #recordingSign = new Sign('recording', 'record', 'Gravando');
  #help = h('button', { class: 'help', type: 'button', hidden: true });
  #toast = h('div', { class: 'toast', role: 'alert' });
  #notice = h('div', { class: 'notice', role: 'status', hidden: true });
  #fullscreen = h('button', { class: 'command', type: 'button' });

  /**
   * @param press Aciona uma tecla no PC: (tecla, é o segundo toque). Devolve { ok, message, confirm }.
   * @param edit Pede uma mudança no painel. Devolve { ok, message, id }.
   * @param open Telas da edição: key(tecla, página), newKey(página), page(página) e newPage().
   * @param onHelp A pessoa quer saber por que não conecta.
   */
  constructor({ press, edit, open, onHelp, onToggleFullscreen, onOpenSettings }) {
    this.#options = { press, edit, open };
    this.#pages = new Pages({
      onAddKey: (page) => {
        this.#isUnintended = false;
        this.startEditing();
        if (this.#isEditing) open.newKey(page.id);
      },
      onEditPage: (id) => open.page(id),
      onAddPage: () => open.newPage(),
    });
    this.#help.addEventListener('click', onHelp);
    this.#fullscreen.addEventListener('click', onToggleFullscreen);
    this.setFullscreen(false);

    const trash = h('div', { class: 'trash' }, icon('trash'), h('span', {}, 'Solte aqui para excluir'));
    this.element = h('main', { class: 'deck stage', 'data-light': 'off' },
      h('div', { class: 'area' }, this.#pages.strip, this.#notice, this.#toast),
      this.#pages.tabs,
      h('footer', { class: 'bar' },
        this.#lamp, this.#liveSign.element, this.#recordingSign.element, this.#status, this.#help, this.#fullscreen,
        h('button', { class: 'command', type: 'button', 'aria-label': 'Ajustes', onclick: onOpenSettings }, icon('settings'))),
      h('footer', { class: 'bar edit-bar' },
        h('p', {}, 'Toque para mudar. Segure para arrastar.'),
        h('button', { class: 'button done', type: 'button', onclick: () => this.stopEditing() }, icon('check'), h('span', {}, 'Concluir')),
        trash));

    this.#drag = new KeyDrag(this.#pages, {
      layer: this.element,
      trash,
      isEditing: () => this.#isEditing,
      canHold: () => this.holdToEdit,
      canStart: () => this.#canEdit(),
      onStart: () => {
        this.startEditing();
        this.#isUnintended = this.#isEditing;
      },
      onTap: (key) => this.#tap(key),
      onMove: (key, page, next) => this.edit({ kind: 'moveButtons', ids: [key.button.id], page: page.id, before: next?.button.id }),
      onDelete: (key) => this.deleteKey(key.button.id),
      onEnd: (result) => this.#finishDrag(result),
    });
  }

  get isEditing() { return this.#isEditing; }

  /** Segurar uma tecla abre a edição? Cada celular escolhe. */
  get holdToEdit() { return storage.get('hold-to-edit', true); }

  set holdToEdit(value) { storage.set('hold-to-edit', value); }

  /** As páginas como o PC informou por último. */
  get layout() { return this.#layout; }

  get currentPage() { return this.#pages.current?.id; }

  setLayout(layout) {
    this.#layout = layout;
    if (this.#drag.isActive) {
      this.#waiting = layout; // redesenhar agora tiraria a tecla da mão da pessoa
      return;
    }
    // A mesma lista chega a cada reconexão; redesenhar à toa apagaria as luzes por um instante.
    const signature = JSON.stringify(layout);
    if (signature === this.#signature) return;
    this.#signature = signature;

    const known = new Map(this.#keys.map((key) => [JSON.stringify(key.button), key]));
    const pages = layout.map(({ id, name, buttons }) => ({
      id, name, keys: buttons.map((button) => known.get(JSON.stringify(button)) ?? new Key(button, (key) => this.#tap(key))),
    }));
    this.#keys = pages.flatMap((page) => page.keys);
    for (const key of known.values()) if (!this.#keys.includes(key)) key.element.remove();
    this.#pages.set(pages);
    this.#applyLive();
  }

  /** O que muda sozinho: a aparência das teclas, pelo identificador, o que está tocando e o que está no ar. */
  setLive({ buttons, nowPlaying, stream, recording }) {
    this.#live = buttons;
    this.#nowPlaying = nowPlaying ?? null;
    this.#liveSign.show(stream);
    this.#recordingSign.show(recording);
    this.#applyLive();
    if (this.#pcName !== null) this.#showOnlineStatus();
  }

  setConnection({ state, reason, pcName }) {
    this.element.dataset.light = state === 'online' ? 'on' : 'off';
    this.#lamp.dataset.state = state;
    this.#pcName = state === 'online' ? pcName : null;
    this.#offlineSince = state === 'online' ? null : this.#offlineSince ?? Date.now();
    this.#offerHelp(state === 'offline' ? reason : null);
    if (state === 'online') {
      this.#showOnlineStatus();
      return;
    }
    this.#toast.removeAttribute('data-visible');
    this.showNotice(null);
    this.#disarm();
    this.#liveSign.show(null); // sem o PC, ninguém sabe se ainda está no ar
    this.#recordingSign.show(null);
    this.#status.textContent = state === 'connecting'
      ? `Conectando a ${pcName || 'seu PC'}`
      : OFFLINE_TEXT[reason] ?? `Sem conexão com ${pcName || 'o PC'}.`;
  }

  /** Um recado que fica até a pessoa resolver ou dispensar. Sem ele, some. */
  showNotice(notice) {
    this.#notice.hidden = !notice;
    if (!notice) return;
    const close = (then) => () => { this.showNotice(null); then(); };
    this.#notice.replaceChildren(
      h('p', {}, notice.text),
      h('button', { class: 'button', type: 'button', onclick: close(notice.run) }, notice.label),
      h('button', { class: 'command', type: 'button', 'aria-label': 'Agora não', onclick: close(notice.onDismiss) }, icon('close')));
  }

  setFullscreen(active) {
    this.#fullscreen.replaceChildren(icon(active ? 'exit-fullscreen' : 'enter-fullscreen'));
    this.#fullscreen.setAttribute('aria-label', active ? 'Sair da tela cheia' : 'Tela cheia');
  }

  startEditing() {
    if (this.#isEditing || !this.#canEdit()) return;
    this.#setEditing(true);
    // O gesto de voltar do Android sai da edição, em vez de sair do painel.
    if ('CloseWatcher' in window) {
      this.#backGesture = new CloseWatcher();
      this.#backGesture.onclose = () => this.stopEditing();
    }
  }

  stopEditing() {
    if (!this.#isEditing) return;
    this.#setEditing(false);
    this.#backGesture?.destroy();
    this.#backGesture = null;
    if (this.#isUnintended) this.#offerLock();
    this.#isUnintended = false;
  }

  /** Quem segurou uma tecla e saiu sem mudar nada talvez não quisesse a edição. */
  #offerLock() {
    const tips = storage.get('hold-tips', 0);
    if (tips >= MAX_HOLD_TIPS) return;
    storage.set('hold-tips', tips + 1);
    const run = () => {
      this.holdToEdit = false;
      this.toast('Pronto. Para editar, abra Ajustes.');
    };
    this.toast('Segurar uma tecla abre a edição.', { action: { label: 'Desligar', run } });
  }

  /** Pede uma mudança ao PC. Se ele recusar, o painel volta a ser como era e a pessoa fica sabendo. */
  async edit(change) {
    const result = await this.#options.edit(change);
    this.#isUnintended = false;
    if (result.ok) return result;
    vibrateError();
    this.toast(result.message, { kind: 'error' });
    this.#redraw();
    return result;
  }

  async deleteKey(id) {
    if ((await this.edit({ kind: 'deleteButton', id })).ok) this.#offerUndo('Tecla excluída.', id);
  }

  async deletePage(id) {
    if ((await this.edit({ kind: 'deletePage', id })).ok) this.#offerUndo('Página excluída.', id);
  }

  /** Mostra uma tecla ou uma página que acabou de mudar. */
  reveal(id) {
    this.#isUnintended = false;
    const key = this.#keys.find(({ button }) => button.id === id);
    const page = key && this.#pages.pageOf(key);
    this.#pages.show(page?.id ?? id);
    page?.reveal(key);
    key?.flash('ok');
  }

  /** Um aviso passageiro. Devolve como tirá-lo antes da hora, se ele ainda for o que está na tela. */
  toast(text, { kind = 'info', action } = {}) {
    clearTimeout(this.#toastTimer);
    const content = h('span', {}, text);
    const hide = () => { if (content.isConnected) this.#toast.removeAttribute('data-visible'); };
    const button = action && h('button', { type: 'button', onclick: () => { hide(); action.run(); } }, action.label);
    this.#toast.replaceChildren(...[content, button].filter(Boolean));
    this.#toast.dataset.kind = kind;
    this.#toast.setAttribute('data-visible', '');
    this.#toastTimer = setTimeout(hide, action ? UNDO_TIME : Math.max(TOAST_TIME, text.length * READING_TIME));
    return hide;
  }

  /**
   * Se o Chrome recusou o PC, a saída é conhecida e aparece na hora. Nos outros casos, só depois de um tempo:
   * quase sempre o painel reconecta antes de alguém precisar de ajuda.
   */
  #offerHelp(reason) {
    clearTimeout(this.#helpTimer);
    const isKnown = reason === 'permission';
    const label = isKnown ? 'Reconectar' : 'O que fazer?';
    this.#help.replaceChildren(icon('help'), h('span', {}, label));
    this.#help.setAttribute('aria-label', label);
    this.#help.hidden = !isKnown;
    if (reason !== 'unreachable' && reason !== 'pc-closed') return;
    this.#helpTimer = setTimeout(() => { this.#help.hidden = false; }, HELP_AFTER - (Date.now() - this.#offlineSince));
  }

  #offerUndo(text, id) {
    const run = async () => { if ((await this.edit({ kind: 'restore', id })).ok) this.reveal(id); };
    this.toast(text, { action: { label: 'Desfazer', run } });
  }

  #canEdit() {
    if (this.#pcName !== null) return true;
    this.toast('Sem conexão com o PC.', { kind: 'error' });
    return false;
  }

  #setEditing(value) {
    this.#disarm();
    this.#isEditing = value;
    this.element.toggleAttribute('data-editing', value);
    this.#pages.isEditing = value;
    this.#applyLive();
  }

  #finishDrag({ cancelled, changed }) {
    const layout = this.#waiting;
    this.#waiting = null;
    if (cancelled) this.#redraw();
    else if (layout && !changed) this.setLayout(layout); // com uma mudança, a resposta do PC já traz a lista nova
  }

  #redraw() {
    this.#signature = null;
    this.setLayout(this.#layout);
  }

  #applyLive() {
    for (const key of this.#keys) {
      const live = this.#live[key.button.id];
      if (this.#isEditing) key.setEditing(live);
      else key.setLive(live);
    }
  }

  #showOnlineStatus() {
    if (!this.#nowPlaying) {
      this.#status.textContent = this.#pcName;
      return;
    }
    const { title, artist } = this.#nowPlaying;
    this.#status.replaceChildren(h('strong', {}, title), h('span', {}, artist));
  }

  #tap(key) {
    if (!this.#isEditing) {
      key.run(() => this.#press(key));
      return;
    }
    this.#isUnintended = false;
    this.#options.open.key(key.button, this.#pages.pageOf(key).id);
  }

  async #press(key) {
    const wait = this.#armed?.key === key ? performance.now() - this.#armed.since : null;
    if (wait !== null && wait < CONFIRM_AFTER) return null;
    this.#disarm();
    const { ok, message, confirm } = await this.#options.press(key.button, wait !== null);
    const hide = message && this.toast(message, { kind: ok || confirm ? 'info' : 'error' });
    if (!confirm) return ok ? 'ok' : 'error';
    this.#disarm(); // outra tecla pode ter pedido o mesmo enquanto o PC respondia
    key.isArmed = true;
    this.#armed = { key, hide, since: performance.now(), timer: setTimeout(() => this.#disarm(), CONFIRM_TIME) };
    return null;
  }

  /** O pedido de "Toque de novo" vale só enquanto a tecla espera: depois, obedecer a ele faria o contrário. */
  #disarm() {
    if (!this.#armed) return;
    clearTimeout(this.#armed.timer);
    this.#armed.key.isArmed = false;
    this.#armed.hide();
    this.#armed = null;
  }
}
