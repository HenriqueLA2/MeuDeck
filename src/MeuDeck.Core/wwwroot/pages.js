import { arrange, h, storage } from './dom.js';
import { icon } from './icons.js';
import { Page } from './page.js';

/** As páginas lado a lado, que se trocam deslizando ou pelas abas. Cada celular lembra em qual estava. */
export class Pages {
  all = [];
  strip = h('div', { class: 'strip' });
  /** As abas rolam quando não cabem; a de criar outra página fica sempre à vista, ao lado delas. */
  #list = h('div', { class: 'tab-list' });
  #add = h('button', { class: 'tab', type: 'button', 'aria-label': 'Nova página', onclick: () => this.#onAddPage() }, icon('plus'));
  tabs = h('nav', { class: 'tabs', 'aria-label': 'Páginas' }, this.#list, this.#add);
  #names = new Map();
  #current = storage.get('page');
  #isEditing = false;
  #isTurning = false;
  #width = 0;
  #onAddKey;
  #onEditPage;
  #onAddPage;

  /**
   * @param onAddKey Tocaram na vaga livre de uma página.
   * @param onEditPage Tocaram na aba da página atual, durante a edição.
   * @param onAddPage Tocaram em "Nova página".
   */
  constructor({ onAddKey, onEditPage, onAddPage }) {
    this.#onAddKey = onAddKey;
    this.#onEditPage = onEditPage;
    this.#onAddPage = onAddPage;
    this.strip.addEventListener('scroll', () => this.#followScroll(), { passive: true });
    this.strip.addEventListener('scrollend', () => {
      this.#isTurning = false;
      this.#followScroll();
    });
    this.strip.addEventListener('pointerdown', () => { this.#isTurning = false; });
    // Ao girar o celular, a página atual continua na tela.
    new ResizeObserver(() => {
      this.#width = this.strip.clientWidth;
      this.show(this.#current, { instantly: true });
      this.#revealTab('instant');
    }).observe(this.strip);
  }

  get current() { return this.all.find((page) => page.id === this.#current) ?? this.all[0]; }

  get isTurning() { return this.#isTurning; }

  set isEditing(value) {
    this.#isEditing = value;
    for (const page of this.all) page.isEditing = value;
    this.#drawTabs();
  }

  pageOf(key) { return this.all.find((page) => page.keys.includes(key)); }

  /** @param layout Páginas com identificador, nome e as teclas já criadas. */
  set(layout) {
    const place = this.all.indexOf(this.current);
    const known = new Map(this.all.map((page) => [page.id, page]));
    this.#names = new Map(layout.map(({ id, name }) => [id, name]));
    this.all = layout.map(({ id, name, keys }) => {
      const page = known.get(id) ?? new Page(id, this.#onAddKey);
      page.name = name;
      page.setKeys(keys);
      return page;
    });
    for (const page of known.values()) if (!this.all.includes(page)) page.element.remove();
    arrange(this.strip, this.all.map((page) => page.element));
    for (const page of this.all) page.isEditing = this.#isEditing;
    // A página em que o celular estava pode ter sido excluída por outro.
    if (!this.#names.has(this.#current)) this.#current = this.all[Math.max(0, Math.min(place, this.all.length - 1))]?.id;
    this.#drawTabs();
    this.show(this.#current, { instantly: true });
  }

  show(id, { instantly = false } = {}) {
    const index = this.all.findIndex((page) => page.id === id);
    if (index < 0) return;
    this.#setCurrent(id);
    const left = index * this.strip.clientWidth;
    if (Math.abs(this.strip.scrollLeft - left) < 2) return;
    this.#isTurning = true; // as páginas do caminho não contam como atuais
    this.strip.scrollTo({ left, behavior: instantly ? 'instant' : 'smooth' });
  }

  /** @param step 1 para a próxima página, -1 para a anterior. Devolve falso se não houver. */
  turn(step) {
    const target = this.all[this.all.indexOf(this.current) + step];
    if (target) this.show(target.id);
    return Boolean(target);
  }

  /** A página cuja aba está nesse ponto da tela. */
  tabAt(x, y) {
    const tab = document.elementFromPoint(x, y)?.closest('.tab[data-page]');
    return tab && this.all.find((page) => page.id === tab.dataset.page);
  }

  #followScroll() {
    // Durante o giro do celular, a largura muda antes da posição.
    if (this.#isTurning || this.strip.clientWidth !== this.#width) return;
    const page = this.all[Math.round(this.strip.scrollLeft / this.#width)];
    if (page) this.#setCurrent(page.id);
  }

  #setCurrent(id) {
    const changed = this.#current !== id;
    this.#current = id;
    for (const tab of this.#list.children) {
      if (tab.dataset.page === id) tab.setAttribute('aria-current', 'page');
      else tab.removeAttribute('aria-current');
    }
    if (!changed) return;
    storage.set('page', id);
    this.#revealTab('smooth');
  }

  #revealTab(behavior) {
    this.#list.querySelector('[aria-current]')?.scrollIntoView({ block: 'nearest', inline: 'center', behavior });
  }

  #drawTabs() {
    this.tabs.hidden = this.all.length < 2 && !this.#isEditing;
    this.#add.hidden = !this.#isEditing;
    this.#list.replaceChildren(...this.all.map(({ id }) => h('button', { class: 'tab', type: 'button', 'data-page': id, onclick: () => this.#tap(id) },
      h('span', {}, this.#names.get(id)), this.#isEditing && icon('pencil'))));
    this.#setCurrent(this.#current);
    this.#revealTab('instant');
  }

  #tap(id) {
    if (this.#isEditing && id === this.#current) this.#onEditPage(id);
    else this.show(id);
  }
}
