import { Connection } from './connection.js';
import { Deck } from './deck.js';
import { storage } from './dom.js';
import { detectTrust } from './install.js';
import { KeyEditor } from './key-editor.js';
import { PageEditor } from './page-editor.js';
import { PinScreen } from './pin.js';
import { DeviceScreen } from './screen.js';
import { Settings } from './settings.js';

const screen = new DeviceScreen();
const connection = new Connection();
const settings = new Settings({
  screen, connection,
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
  press: (button) => {
    screen.handleTap();
    return connection.press(button.id);
  },
  edit: edition.edit,
  open: {
    key: (button, page) => keyEditor.open(button, page),
    newKey: (page) => keyEditor.create(page),
    page: (id) => pageEditor.open(id),
    newPage: () => pageEditor.create(),
  },
  onToggleFullscreen: () => screen.toggleFullscreen(),
  onOpenSettings: () => settings.open(),
});
let pinScreen = null;

function showDeck() {
  pinScreen?.destroy();
  pinScreen = null;
  document.body.replaceChildren(deck.element);
}

function showPin(session) {
  for (const sheet of [settings, keyEditor, pageEditor]) sheet.close();
  deck.stopEditing();
  pinScreen?.destroy();
  pinScreen = new PinScreen(session, {
    // Só no último dígito: entrar em tela cheia antes moveria as teclas no meio da digitação.
    onSubmit: () => screen.handleTap(),
    onPaired: () => {
      showDeck();
      connection.start();
    },
  });
  document.body.replaceChildren(pinScreen.element);
}

connection.addEventListener('state', () => deck.setConnection(connection));
connection.addEventListener('unpaired', ({ detail }) => showPin(detail));
connection.addEventListener('layout', ({ detail }) => {
  storage.set('layout', detail);
  deck.setLayout(detail);
});
connection.addEventListener('live', ({ detail }) => deck.setLive(detail));
screen.addEventListener('change', () => deck.setFullscreen(screen.isFullscreen));

// Enquanto a conexão não chega, mostra apagadas as últimas teclas conhecidas.
deck.setLayout(storage.get('layout', []));
deck.setConnection(connection);
showDeck();
connection.start();
detectTrust();
