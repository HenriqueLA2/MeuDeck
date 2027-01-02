import { Clock } from './clock.js';
import { luminanceOf, readableInk } from './color.js';
import { h, loadImage, vibrate, vibrateError } from './dom.js';
import { icon } from './icons.js';

const BUSY_AFTER = 250;
const OLD_IMAGE_TIME = 1500;
/** Como o branco e o amarelo. */
const BRIGHT = .45;

/** Uma tecla do painel: a aparência cadastrada e, por cima dela, o que o PC informa ao vivo. */
export class Key {
  #icon = h('span', { class: 'icon' });
  #name = h('span', { class: 'name' });
  #clock = new Clock(this.#name);
  #live = {};
  #isArmed = false;
  #shape = null;
  #image = null;

  constructor(button, onTap) {
    this.element = h('button', { class: 'key cap', type: 'button', onclick: () => onTap(this) },
      this.#icon, this.#name, h('span', { class: 'tally' }));
    this.dress(button);
  }

  /** Troca a aparência cadastrada. */
  dress(button) {
    this.button = button;
    this.setLive();
  }

  /** @param live O que muda sozinho; o que faltar mantém a aparência cadastrada. */
  setLive(live = {}) {
    this.#live = live;
    const color = live.color ?? this.button.color;
    this.element.style.setProperty('--color', color);
    this.element.style.setProperty('--ink', readableInk(color));
    // Alguns temas escrevem em branco sobre quase todas as cores. Nestas, não daria para ler.
    this.element.toggleAttribute('data-bright', luminanceOf(color) > BRIGHT);
    this.#showName();
    this.element.toggleAttribute('data-idle', live.available === false);
    this.element.toggleAttribute('data-busy', live.busy === true);
    // Só existe no que vai ao ar: diz qual cena é a atual, e se há uma live ou uma gravação.
    if (live.active == null) this.element.removeAttribute('aria-pressed');
    else this.element.setAttribute('aria-pressed', live.active);
    // Só existe no que se liga: um aplicativo, um modo, um microfone.
    if (live.open == null) delete this.element.dataset.open;
    else this.element.dataset.open = live.open;
    this.#describe(live);
    this.#setIcon(live.icon ?? this.button.icon, live.iconImage);
    this.#setImage(live.image ?? null);
  }

  /** Na edição, a tecla mostra a aparência cadastrada, que é o que se está mudando. */
  setEditing({ iconImage } = {}) {
    this.setLive({ iconImage });
    this.element.setAttribute('aria-label', `Editar ${this.button.name}`);
  }

  /** Pede o segundo toque, na própria tecla, que é para onde a pessoa está olhando. */
  set isArmed(value) {
    this.#isArmed = value;
    this.element.toggleAttribute('data-armed', value);
    this.#showName();
  }

  /**
   * Mostra que a tecla foi tocada e, quando o PC responder, se deu certo.
   * @param action Devolve "ok", "error" ou nada, se ainda não há o que mostrar.
   */
  async run(action) {
    vibrate(12);
    const busy = setTimeout(() => this.element.setAttribute('aria-busy', 'true'), BUSY_AFTER);
    const result = await action();
    clearTimeout(busy);
    this.element.removeAttribute('aria-busy');
    if (result) this.flash(result);
    if (result === 'error') vibrateError();
  }

  /** @param result "ok" ou "error". */
  flash(result) {
    delete this.element.dataset.result;
    void this.element.offsetWidth; // sem isto, a animação não recomeça em toques seguidos
    this.element.dataset.result = result;
  }

  /** O que só a luz da tecla diz, para quem usa um leitor de tela. O que está no ar já é dito pelo "aria-pressed". */
  #describe({ available, open }) {
    const state = available === false ? 'indisponível' : open == null ? null : open ? 'ativo' : 'inativo';
    if (state) this.element.setAttribute('aria-description', state);
    else this.element.removeAttribute('aria-description');
  }

  #showName() {
    this.#clock.stop();
    const text = this.#isArmed ? 'Toque de novo' : this.#live.name;
    this.element.setAttribute('aria-label', text ? `${this.button.name}: ${text}` : this.button.name);
    if (!text && this.#live.elapsed != null) this.#clock.start(this.#live.elapsed);
    else this.#name.textContent = text ?? this.button.name;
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
}
