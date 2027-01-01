import { Connection } from './connection.js';
import { Deck } from './deck.js';
import { storage } from './dom.js';
import { Help } from './help.js';
import { detectTrust, installation } from './install.js';
import { KeyEditor } from './key-editor.js';
import { PageEditor } from './page-editor.js';
import { PinScreen } from './pin.js';
import { letRest } from './rest.js';
import { DeviceScreen } from './screen.js';
import { Settings } from './settings.js';
import { theme } from './theme.js';

const screen = new DeviceScreen();
const connection = new Connection();
const help = new Help();
const settings = new Settings({
  screen, connection,
  getDeck: () => deck,
  onEdit: () => deck.startEditing(),
  onUnpaired: () => location.reload(),
});
const edition = {
  edit: (change) => connection.edit(change),
  getLayout: () => deck.layout,
  onSaved: (id) => deck.reveal(id),
};
const keyEditor = new KeyEditor({
  ...edition,
  loadCatalog: () => connection.loadCatalog(),
  onDelete: (id) => deck.deleteKey(id),
  onFail: (message) => deck.toast(message, { kind: 'error' }),
});
const pageEditor = new PageEditor({ ...edition, onDelete: (id) => deck.deletePage(id) });
const deck = new Deck({
  press: (button, isConfirmed) => {
    screen.handleTap();
    return connection.press(button.id, isConfirmed);
  },
  edit: edition.edit,
  open: {
    key: (button, page) => keyEditor.open(button, page),
    newKey: (page) => keyEditor.create(page),
    page: (id) => pageEditor.open(id),
    newPage: () => pageEditor.create(),
  },
  onHelp: () => help.open(connection),
  onToggleFullscreen: () => screen.toggleFullscreen(),
  onOpenSettings: () => settings.open(),
});
let pinScreen = null;
let linkPin = takePinFromLink();

/** O QR code leva o PIN depois do "#", parte que o navegador não envia a ninguém. Sai do endereço assim que é lido. */
function takePinFromLink() {
  const pin = /^#(\d{6})$/.exec(location.hash)?.[1];
  if (location.hash) history.replaceState(null, '', location.pathname);
  return pin;
}

function showDeck() {
  pinScreen?.destroy();
  pinScreen = null;
  document.body.replaceChildren(deck.element);
  theme.show();
}

function showPin(session) {
  for (const sheet of [help, settings, keyEditor, pageEditor]) sheet.close();
  deck.stopEditing();
  pinScreen?.destroy();
  pinScreen = new PinScreen(session, {
    pin: linkPin,
    // Só no último dígito: entrar em tela cheia antes moveria as teclas no meio da digitação.
    onSubmit: () => screen.handleTap(),
    onPaired: () => {
      showDeck();
      connection.start();
    },
  });
  linkPin = null;
  document.body.replaceChildren(pinScreen.element);
  theme.show({ isPlain: true });
}

/**
 * Sem o certificado instalado, o Chrome esquece a confirmação toda semana. O convite para resolver isso aparece
 * uma vez, e de novo só se ele esquecer.
 */
function inviteToTrust() {
  const forgot = storage.get('confirmation-lost', false);
  if (installation.trusted !== false || connection.state !== 'online' || (storage.get('trust-invited', false) && !forgot)) return;
  const settle = () => {
    storage.set('trust-invited', true);
    storage.set('confirmation-lost', false);
  };
  deck.showNotice({
    text: forgot
      ? 'Para o Chrome não esquecer de novo, instale o certificado do PC.'
      : 'O Chrome vai repetir o aviso de segurança toda semana. Dá para tirar de vez.',
    label: 'Ver como',
    run: () => {
      settle();
      settings.openCertificateGuide();
    },
    onDismiss: settle,
  });
}

connection.addEventListener('state', () => {
  const isOnline = connection.state === 'online';
  screen.connected = isOnline;
  deck.setConnection(connection);
  if (connection.reason === 'permission') storage.set('confirmation-lost', true);
  if (!isOnline) return;
  help.close();
  inviteToTrust();
});
connection.addEventListener('unpaired', ({ detail }) => showPin(detail));
connection.addEventListener('theme', ({ detail }) => theme.receive(detail.theme, detail.customTheme));
connection.addEventListener('layout', ({ detail }) => {
  storage.set('layout', detail);
  deck.setLayout(detail);
});
connection.addEventListener('live', ({ detail }) => deck.setLive(detail));
screen.addEventListener('change', () => deck.setFullscreen(screen.isFullscreen));

// Enquanto a conexão não chega, mostra apagadas as últimas teclas conhecidas.
deck.setLayout(storage.get('layout', []));
deck.setConnection(connection);
letRest(deck.element);
showDeck();
connection.start();
detectTrust().then(inviteToTrust);
// O código lido com o painel já aberto só muda o fim do endereço, e a página não recarrega sozinha.
addEventListener('hashchange', () => location.reload());
