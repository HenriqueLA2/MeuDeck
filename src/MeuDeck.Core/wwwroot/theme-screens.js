import { h } from './dom.js';
import { CUSTOM, theme } from './theme.js';
import { ThemeEditor } from './theme-editor.js';
import { createGallery } from './theme-gallery.js';

/** As telas de escolher um tema e de montar o próprio, dentro da folha dos ajustes. */
export class ThemeScreens {
  #sheet;
  #connection;
  #onBack;
  #editor = new ThemeEditor({
    onChange: (settings) => this.#change(CUSTOM, settings),
    sendPhoto: (photo) => this.#connection.sendPhoto(photo),
    onFail: (message) => this.#sheet.fail(message),
  });

  constructor(sheet, connection, onBack) {
    this.#sheet = sheet;
    this.#connection = connection;
    this.#onBack = onBack;
  }

  showGallery() {
    this.#sheet.show('Tema', { back: this.#onBack, actions: [] },
      createGallery((id) => this.#choose(id)),
      h('p', { class: 'hint' }, 'Vale para todos os seus celulares. O Preto é o que gasta menos bateria.'));
  }

  #choose(id) {
    if (id !== theme.current.id) this.#change(id);
    if (id === CUSTOM) this.#sheet.show('Personalizado', { back: () => this.showGallery(), actions: [] }, ...this.#editor.createContent());
  }

  /** Muda na hora. Se o PC não guardar, volta ao que era e diz por quê. */
  async #change(id, settings = theme.custom) {
    const before = [theme.current.id, theme.custom];
    this.#sheet.fail('');
    this.#wear(id, settings);
    const { color, shape, photo } = settings;
    const result = await this.#connection.edit(id === CUSTOM ? { kind: 'setCustomTheme', color, shape, photo } : { kind: 'setTheme', theme: id });
    if (result.ok) return;
    this.#wear(...before);
    if (id !== CUSTOM) this.showGallery();
    this.#sheet.fail(result.message);
  }

  #wear(id, settings) {
    theme.set(id, settings);
    this.#editor.sync();
  }
}
