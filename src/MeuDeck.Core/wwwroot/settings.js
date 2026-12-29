import { h } from './dom.js';
import { icon } from './icons.js';
import { installation } from './install.js';

const AWAKE_TEXT = {
  on: 'A tela não apaga enquanto o painel estiver aberto.',
  off: 'A tela apaga no tempo normal do celular.',
  denied: 'O Android recusou. Desligue a economia de bateria e toque em uma tecla do painel.',
  unsupported: 'Este navegador não permite. Use o Chrome.',
};

/** Folha de ajustes deste celular, aberta por cima do painel. */
export class Settings {
  #screen;
  #connection;
  #onUnpaired;
  #dialog = h('dialog', { class: 'settings', 'aria-labelledby': 'settings-title' });
  #awakeText = h('span');
  #connectionText = h('span');

  constructor({ screen, connection, onUnpaired }) {
    this.#screen = screen;
    this.#connection = connection;
    this.#onUnpaired = onUnpaired;
  }

  open() {
    const refresh = () => this.#refresh();
    const timer = setInterval(refresh, 1000);
    this.#screen.addEventListener('change', refresh);
    this.#dialog.addEventListener('close', () => {
      clearInterval(timer);
      this.#screen.removeEventListener('change', refresh);
      this.#dialog.remove();
    }, { once: true });

    this.#showMain();
    document.body.append(this.#dialog);
    this.#dialog.showModal();
  }

  close() { this.#dialog.close(); }

  #refresh() {
    const { state, pcName, latency } = this.#connection;
    this.#awakeText.textContent = AWAKE_TEXT[this.#screen.awake];
    this.#connectionText.textContent = state !== 'online'
      ? 'Sem conexão com o PC agora.'
      : latency === null ? `Conectado a ${pcName}.` : `${pcName} responde em ${latency} ms.`;
  }

  #showMain() {
    const screen = this.#screen;
    this.#refresh();
    this.#dialog.replaceChildren(
      this.#header('Ajustes', 'Fechar', 'close', () => this.close()),
      h('div', { class: 'list' },
        !screen.installed && toggle('Tela cheia', 'Liga no primeiro toque em uma tecla.', screen.autoFullscreen,
          (value) => { screen.autoFullscreen = value; }),
        toggle('Tela sempre acesa', this.#awakeText, screen.keepAwake, (value) => { screen.keepAwake = value; }),
        h('div', { class: 'row' }, h('strong', {}, 'Conexão'), this.#connectionText),
        this.#installRow(),
        action('Desconectar este celular', 'Para voltar, será preciso digitar o PIN.', () => this.#showUnpair(), 'danger'),
        h('a', { class: 'fine-print', href: '/licenses.txt', target: '_blank' }, 'Licenças da fonte e dos ícones')));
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
    this.#dialog.replaceChildren(
      this.#header('Remover o aviso do Chrome', 'Voltar', 'back', () => this.#showMain()),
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
    this.#dialog.replaceChildren(
      this.#header('Desconectar este celular?', 'Voltar', 'back', () => this.#showMain()),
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

  #header(title, label, shape, onClick) {
    return h('header', { class: 'header' },
      h('h2', { id: 'settings-title' }, title),
      h('button', { class: 'command', type: 'button', 'aria-label': label, onclick: onClick }, icon(shape)));
  }
}

const action = (title, text, onClick, kind = '') =>
  h('button', { class: `row ${kind}`, type: 'button', onclick: onClick }, h('strong', {}, title), h('span', {}, text));

const toggle = (title, text, on, onChange) =>
  h('label', { class: 'row toggle' }, h('strong', {}, title), typeof text === 'string' ? h('span', {}, text) : text,
    h('input', { type: 'checkbox', role: 'switch', checked: on, onchange: ({ target }) => onChange(target.checked) }));
