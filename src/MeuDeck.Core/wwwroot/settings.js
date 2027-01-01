import { h } from './dom.js';
import { installation } from './install.js';
import { Sheet, action } from './sheet.js';
import { createGallery } from './theme-gallery.js';
import { theme } from './theme.js';

const AWAKE_TEXT = {
  on: 'A tela não apaga enquanto o painel estiver aberto.',
  off: 'A tela apaga no tempo normal do celular.',
  resting: 'Sem o PC, a tela apaga no tempo normal do celular.',
  denied: 'O Android recusou. Desligue a economia de bateria e toque em uma tecla do painel.',
  unsupported: 'Este navegador não permite. Use o Chrome.',
};

/** Folha de ajustes deste celular, aberta por cima do painel. */
export class Settings {
  #screen;
  #connection;
  #getDeck;
  #onEdit;
  #onUnpaired;
  #sheet = new Sheet(() => this.#stopWatching());
  #timer = null;
  #refresh = () => this.#showState();
  #awakeText = h('span');
  #connectionText = h('span');

  constructor({ screen, connection, getDeck, onEdit, onUnpaired }) {
    this.#screen = screen;
    this.#connection = connection;
    this.#getDeck = getDeck;
    this.#onEdit = onEdit;
    this.#onUnpaired = onUnpaired;
  }

  open() {
    this.#timer = setInterval(this.#refresh, 1000);
    this.#screen.addEventListener('change', this.#refresh);
    this.#showMain();
  }

  close() { this.#sheet.close(); }

  /** Aberto direto pelo convite do painel. Voltar leva aos ajustes, onde a mesma opção continua. */
  openCertificateGuide() {
    this.open();
    this.#showCertificateGuide();
  }

  #stopWatching() {
    clearInterval(this.#timer);
    this.#screen.removeEventListener('change', this.#refresh);
  }

  #showState() {
    const { state, pcName, latency } = this.#connection;
    this.#awakeText.textContent = AWAKE_TEXT[this.#screen.awake];
    this.#connectionText.textContent = state !== 'online'
      ? 'Sem conexão com o PC agora.'
      : latency === null ? `Conectado a ${pcName}.` : `${pcName} responde em ${latency} ms.`;
  }

  #showMain() {
    const screen = this.#screen;
    this.#showState();
    this.#sheet.show('Ajustes', {},
      h('div', { class: 'list' },
        action('Editar o painel', 'Criar, mudar e organizar as teclas.', () => {
          this.close();
          this.#onEdit();
        }),
        action('Tema', theme.current.name, () => this.#showThemes()),
        toggle('Segurar para editar', 'Desligue para não abrir a edição sem querer, como no meio de uma live.',
          this.#getDeck().holdToEdit, (value) => { this.#getDeck().holdToEdit = value; }),
        !screen.installed && toggle('Tela cheia', 'Liga no primeiro toque em uma tecla.', screen.autoFullscreen,
          (value) => { screen.autoFullscreen = value; }),
        toggle('Tela sempre acesa', this.#awakeText, screen.keepAwake, (value) => { screen.keepAwake = value; }),
        h('div', { class: 'row' }, h('strong', {}, 'Conexão'), this.#connectionText),
        this.#installRow(),
        action('Desconectar este celular', 'Para voltar, será preciso digitar o PIN.', () => this.#showUnpair(), 'danger'),
        h('p', { class: 'fine-print' }, h('a', { href: '/licenses.txt', target: '_blank' }, 'Licenças dos componentes'), ' e ',
          h('a', { href: '/dotnet-notices.txt', target: '_blank' }, 'avisos do .NET'))));
  }

  #showThemes() {
    this.#sheet.show('Tema', { back: () => this.#showMain(), actions: [] },
      createGallery((id) => this.#chooseTheme(id)),
      h('p', { class: 'hint' }, 'Vale para todos os seus celulares. O Preto é o que gasta menos bateria.'));
  }

  /** Muda na hora. Se o PC não guardar, volta ao que era. */
  async #chooseTheme(id) {
    const before = theme.current.id;
    theme.set(id);
    const result = await this.#connection.edit({ kind: 'setTheme', theme: id });
    if (result.ok) return;
    theme.set(before);
    this.#showThemes();
    this.#sheet.fail(result.message);
  }

  #installRow() {
    if (this.#screen.installed) return null;
    if (installation.prompt) {
      return action('Instalar como app', 'Abre direto em tela cheia, pela tela inicial do celular.', async () => {
        await installation.prompt.prompt();
        installation.prompt = null;
        this.#showMain();
      });
    }
    return installation.trusted === false
      && action('Remover o aviso do Chrome', 'Instala o certificado do seu PC neste celular.', () => this.#showCertificateGuide());
  }

  #showCertificateGuide() {
    this.#sheet.show('Remover o aviso do Chrome', { back: () => this.#showMain() },
      h('div', { class: 'guide' },
        h('p', {}, 'O certificado identifica o seu PC. Ele só vale para endereços da rede local e não serve para sites da internet.'),
        h('ol', {},
          h('li', {}, h('a', { class: 'button', href: '/certificate', download: 'MeuDeck.crt' }, 'Baixar o certificado'),
            h('span', {}, 'Se o Android disser que ele deve ser instalado pelas configurações, feche a mensagem.')),
          h('li', {}, 'Abra as configurações do Android e procure por "certificado CA".',
            h('span', {}, 'Costuma ficar em Segurança e privacidade, dentro de Criptografia e credenciais.')),
          h('li', {}, 'Escolha "Certificado CA", confirme e selecione MeuDeck.crt na pasta Downloads.'),
          h('li', {}, 'Feche o Chrome por completo e abra o painel de novo.')),
        h('p', {}, 'O Android passa a avisar que a rede pode ser monitorada. É a mensagem padrão para qualquer certificado instalado à mão.')));
  }

  #showUnpair() {
    this.#sheet.show('Desconectar este celular?', { back: () => this.#showMain() },
      h('div', { class: 'guide' },
        h('p', {}, `Para usar o painel de novo, digite o PIN que aparece em ${this.#connection.pcName}.`),
        h('button', { class: 'button danger', type: 'button', onclick: () => this.#unpair() }, 'Desconectar')));
  }

  async #unpair() {
    try {
      await fetch('/api/unpair', { method: 'POST' });
    } catch {
      this.close();
      return;
    }
    this.close();
    this.#onUnpaired();
  }
}

const toggle = (title, text, on, onChange) =>
  h('label', { class: 'row toggle' }, h('strong', {}, title), typeof text === 'string' ? h('span', {}, text) : text,
    h('input', { type: 'checkbox', role: 'switch', checked: on, onchange: ({ target }) => onChange(target.checked) }));
