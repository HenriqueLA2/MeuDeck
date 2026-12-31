import { h, vibrate } from './dom.js';

/** Quanto segurar para levantar a tecla, na edição e fora dela. */
const LIFT_AFTER = 180;
const EDIT_AFTER = 600;
/** Depois de um toque mais longo que isto, o Android não manda o clique: quem age é este módulo. */
const LONG_TOUCH = 350;
/** Quanto o dedo pode escorregar enquanto segura, em pixels. */
const SLOP = 10;
/** Faixa junto das bordas que passa de página ou rola a que está na tela. */
const EDGE = 30;
const TURN_AFTER = 600;
const OPEN_TAB_AFTER = 350;
const SCROLL_SPEED = 7;
const LAND = { duration: 150, easing: 'ease-out' };

/**
 * Arrastar teclas: segurar levanta, mover abre espaço entre as outras e soltar guarda. Fora da edição,
 * segurar por mais tempo entra nela já com a tecla na mão, como na tela inicial do Android. Quem não quer
 * correr esse risco no meio de uma live desliga a opção, e segurar passa a ser só um toque demorado.
 */
export class KeyDrag {
  #pages;
  #options;
  #hold = null;
  #lifted = null;
  #dropped = false;

  /**
   * @param layer Onde a tecla levantada flutua.
   * @param trash Onde soltar exclui.
   * @param canHold Diz se segurar abre a edição neste celular.
   * @param canStart Diz se dá para começar a editar agora.
   * @param onTap A tecla foi solta sem sair do lugar: era só um toque demorado.
   * @param onMove Recebe a tecla, a página e a tecla que ficou logo depois.
   * @param onEnd A tecla foi solta. Diz se houve mudança e se o sistema interrompeu o gesto.
   */
  constructor(pages, { layer, trash, isEditing, canHold, canStart, onStart, onTap, onMove, onDelete, onEnd }) {
    this.#pages = pages;
    this.#options = { layer, trash, isEditing, canHold, canStart, onStart, onTap, onMove, onDelete, onEnd };
    const { strip } = pages;
    strip.addEventListener('pointerdown', (event) => this.#press(event));
    strip.addEventListener('pointermove', (event) => { if (this.#isOurs(event)) this.#follow(event); });
    strip.addEventListener('pointerup', (event) => { if (this.#isOurs(event)) this.#release(); });
    strip.addEventListener('pointercancel', (event) => { if (this.#isOurs(event)) this.#release({ cancelled: true }); });
    // Sem isto, o navegador rolaria a página com a tecla na mão.
    strip.addEventListener('touchmove', (event) => { if (this.#lifted) event.preventDefault(); }, { passive: false });
    strip.addEventListener('contextmenu', (event) => event.preventDefault());
    // Ao soltar uma tecla, o navegador ainda pode mandar um clique. Os do teclado têm "detail" zero.
    strip.addEventListener('click', (event) => { if (this.#dropped && event.detail > 0) event.stopPropagation(); }, { capture: true });
    strip.addEventListener('scrollend', () => { if (this.#lifted) this.#hover(); });
  }

  get isActive() { return this.#lifted !== null; }

  /** Um segundo dedo na tela não interfere. */
  #isOurs({ pointerId }) { return pointerId === (this.#lifted ?? this.#hold)?.pointerId; }

  #press({ isPrimary, button, target, pointerId, clientX: x, clientY: y }) {
    if (!isPrimary || button !== 0 || this.#lifted) return;
    this.#dropped = false;
    this.#letGo();
    const element = target.closest('.cap');
    const key = this.#pages.current?.keys.find((candidate) => candidate.element === element) ?? null;
    const isEditing = this.#options.isEditing();
    if (!key && isEditing) return; // o "+" cuida do próprio toque
    const canLift = isEditing || this.#options.canHold();
    const timer = canLift && setTimeout(() => (key ? this.#lift() : this.#startEmpty()), isEditing ? LIFT_AFTER : EDIT_AFTER);
    this.#hold = { key, pointerId, x, y, timer, since: performance.now() };
  }

  /** Seguraram um lugar vazio: abre a edição, onde o "+" espera por uma tecla nova. */
  #startEmpty() {
    this.#hold = null;
    if (!this.#options.canStart()) return;
    vibrate(15);
    this.#dropped = true; // soltar o dedo não pode valer como um toque no "+" que acabou de surgir ali
    this.#options.onStart();
  }

  #letGo() {
    clearTimeout(this.#hold?.timer);
    this.#hold = null;
  }

  #lift() {
    const { key, pointerId, x, y } = this.#hold;
    this.#hold = null;
    const isStart = !this.#options.isEditing();
    if (isStart) {
      if (!this.#options.canStart()) return;
      this.#options.onStart();
    }
    vibrate(15);
    const { element } = key;
    const { offsetWidth: size } = element;
    const box = element.getBoundingClientRect();
    const ghost = h('div', { class: 'ghost', 'aria-hidden': 'true' }, element.cloneNode(true));
    ghost.style.setProperty('--key', `${size}px`);
    ghost.style.left = `${box.left + box.width / 2 - size / 2}px`;
    ghost.style.top = `${box.top + box.height / 2 - size / 2}px`;
    element.toggleAttribute('data-lifted', true);
    this.#options.layer.append(ghost);
    this.#options.layer.toggleAttribute('data-dragging', true);
    const page = this.#pages.current;
    this.#lifted = {
      key, ghost, pointerId, isStart, start: { x, y }, x, y, hasMoved: false, zone: null, timer: null,
      from: { page, next: nextOf(page, key) },
    };
    this.#pages.strip.setPointerCapture(pointerId);
  }

  #follow({ clientX: x, clientY: y }) {
    if (this.#hold && Math.hypot(x - this.#hold.x, y - this.#hold.y) > SLOP) this.#letGo();
    if (!this.#lifted) return;
    const { ghost, start } = this.#lifted;
    const hasMoved = this.#lifted.hasMoved || Math.hypot(x - start.x, y - start.y) > SLOP;
    Object.assign(this.#lifted, { x, y, hasMoved });
    ghost.style.translate = `${x - start.x}px ${y - start.y}px`;
    this.#hover();
  }

  /** Decide o que fazer com a tecla onde ela está agora. */
  #hover() {
    const lifted = this.#lifted;
    const { x, y } = lifted;
    const zone = this.#zoneAt(x, y);
    if (zone.name !== lifted.zone) {
      clearTimeout(lifted.timer);
      lifted.zone = zone.name;
      lifted.timer = zone.enter && setTimeout(() => {
        lifted.zone = null; // continua valendo se o dedo ficar parado
        zone.enter();
      }, zone.delay);
      this.#options.layer.toggleAttribute('data-deleting', zone.name === 'trash');
    }
    if (zone.isOutside || this.#pages.isTurning) return;

    const page = this.#pages.current;
    const home = this.#pages.pageOf(lifted.key);
    const index = Math.min(page.indexAt(x, y), page.keys.length - (home === page ? 1 : 0));
    if (home !== page) home.remove(lifted.key);
    page.place(lifted.key, index);
  }

  #zoneAt(x, y) {
    if (contains(this.#options.trash, x, y)) return { name: 'trash', isOutside: true };
    const tab = this.#pages.tabAt(x, y);
    if (tab) return { name: tab.id, isOutside: true, delay: OPEN_TAB_AFTER, enter: () => this.#pages.show(tab.id) };

    const { left, right, top, bottom } = this.#pages.strip.getBoundingClientRect();
    if (x < left + EDGE) return { name: 'previous', delay: TURN_AFTER, enter: () => this.#pages.turn(-1) };
    if (x > right - EDGE) return { name: 'next', delay: TURN_AFTER, enter: () => this.#pages.turn(1) };
    if (y < top + EDGE) return { name: 'up', delay: 0, enter: () => this.#scroll(-SCROLL_SPEED) };
    if (y > bottom - EDGE) return { name: 'down', delay: 0, enter: () => this.#scroll(SCROLL_SPEED) };
    return { name: 'grid' };
  }

  #scroll(speed) {
    requestAnimationFrame(() => {
      if (!this.#lifted) return;
      const { element } = this.#pages.current;
      const before = element.scrollTop;
      element.scrollTop += speed;
      if (element.scrollTop !== before) this.#hover();
    });
  }

  #release({ cancelled = false } = {}) {
    const held = this.#hold;
    this.#letGo();
    if (!this.#lifted) {
      if (!held?.key || cancelled || performance.now() - held.since < LONG_TOUCH) return;
      this.#dropped = true; // se o navegador mandar o clique mesmo assim, ele não conta de novo
      this.#options.onTap(held.key);
      return;
    }
    const { key, ghost, timer, zone, from, isStart, hasMoved } = this.#lifted;
    clearTimeout(timer);
    this.#lifted = null;
    this.#dropped = true;
    this.#options.layer.removeAttribute('data-dragging');
    this.#options.layer.removeAttribute('data-deleting');

    const page = this.#pages.pageOf(key);
    const next = nextOf(page, key);
    if (zone === 'trash' && !cancelled) {
      vanish(ghost);
      page.remove(key);
      this.#options.onDelete(key);
      this.#options.onEnd({ cancelled, changed: true });
      return;
    }
    const changed = !cancelled && (page !== from.page || next !== from.next);
    if (changed) this.#options.onMove(key, page, next);
    this.#options.onEnd({ cancelled, changed });
    land(ghost, key.element); // por último: se foi cancelado, a tecla já voltou para o lugar de antes
    if (!hasMoved && !isStart && !cancelled) this.#options.onTap(key);
  }
}

const nextOf = (page, key) => page.keys[page.keys.indexOf(key) + 1] ?? null;

function contains(element, x, y) {
  const { left, right, top, bottom } = element.getBoundingClientRect();
  return x >= left && x <= right && y >= top && y <= bottom;
}

/** A tecla pousa na vaga que abriu. */
async function land(ghost, element) {
  const [from, to] = [ghost.getBoundingClientRect(), element.getBoundingClientRect()];
  const [x, y] = ghost.style.translate.split(' ').map(parseFloat);
  const translate = `${(x || 0) + to.left + to.width / 2 - from.left - from.width / 2}px ${(y || 0) + to.top + to.height / 2 - from.top - from.height / 2}px`;
  await ghost.animate([{ translate, scale: to.width / element.offsetWidth }], { ...LAND, fill: 'forwards' }).finished;
  element.removeAttribute('data-lifted');
  ghost.remove();
}

async function vanish(ghost) {
  await ghost.animate([{ scale: .4, opacity: 0 }], LAND).finished;
  ghost.remove();
}
