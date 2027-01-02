// Liga o MeuDeck de desenvolvimento e abre o painel em um celular simulado.
const { spawn } = require('node:child_process');
const crypto = require('node:crypto');
const fs = require('node:fs');
const net = require('node:net');
const os = require('node:os');
const path = require('node:path');
const readline = require('node:readline');
const tls = require('node:tls');
const { chromium } = require('playwright');

const HOST = path.join(__dirname, '../MeuDeck.DevHost/bin/Debug/net10.0/MeuDeck.DevHost.dll');
const PHONE = { viewport: { width: 412, height: 860 }, hasTouch: true, isMobile: true };

/** A tecla que mostra uma notificação no PC. */
const TEST_KEY = '.key[aria-label="Testar conexão"]';
/** Um painel pequeno, para os testes não mudarem a cada tecla pronta que o app ganhar. */
const SMALL_PANEL = {
  version: 5,
  pages: [{ id: 'main', name: 'Principal', buttons: [
    { id: 'spotify-previous', name: 'Anterior', icon: 'previous', color: '#1db954', action: { type: 'spotify', command: 'previous' } },
    { id: 'spotify-play-pause', name: 'Tocar', icon: 'play', color: '#1db954', action: { type: 'spotify', command: 'playPause' } },
    { id: 'spotify-next', name: 'Próxima', icon: 'next', color: '#1db954', action: { type: 'spotify', command: 'next' } },
    { id: 'test-connection', name: 'Testar conexão', icon: 'signal', color: '#2f6bff', action: { type: 'test' } },
  ] }],
};
/** Só no Linux e no macOS dá para pausar o programa que faz o papel do PC. */
const CAN_FREEZE = process.platform !== 'win32';

/** O PC: o servidor de verdade, com comandos para simular o que acontece nele. */
class Pc {
  /** @param panel Conteúdo do arquivo do painel. Nulo começa com o de uma instalação nova. */
  static async start({ panel = SMALL_PANEL } = {}) {
    const pc = new Pc();
    pc.folder = fs.mkdtempSync(path.join(os.tmpdir(), 'meudeck-painel-'));
    if (panel) fs.writeFileSync(path.join(pc.folder, 'panel.json'), JSON.stringify(panel));
    // Cada PC de teste tem a própria porta: assim vários testes podem rodar ao mesmo tempo.
    const security = path.join(pc.folder, 'security.json');
    if (!fs.existsSync(security)) {
      fs.writeFileSync(security, JSON.stringify({ version: 1, port: await findFreePort(), protectedPin: '', devices: [] }));
    }
    await pc.#open();
    return pc;
  }

  async #open() {
    this.events = [];
    this.process = spawn('dotnet', [HOST, this.folder]);
    readline.createInterface({ input: this.process.stdout }).on('line', (line) => this.events.push(JSON.parse(line)));
    await this.waitFor('ready');
  }

  /** Cai sem se despedir, como em uma queda de energia, e volta com os mesmos arquivos. */
  async restart(whileOff = () => {}) {
    const gone = new Promise((resolve) => this.process.once('exit', resolve));
    this.process.kill('SIGKILL');
    await gone;
    whileOff(this.folder);
    await this.#open();
  }

  get pin() { return this.last('pin'); }

  /** Prefere o endereço da rede local, como no celular; "localhost" tem regras próprias no navegador. */
  get url() { return this.last('url') ?? this.last('ready'); }

  last(name) { return this.events.findLast((event) => event.name === name)?.value; }

  count(name) { return this.events.filter((event) => event.name === name).length; }

  async waitFor(name, count = 1) {
    await until(() => this.count(name) >= count, `evento "${name}" do PC`);
    return this.last(name);
  }

  async command(text, reply) {
    const before = this.count(reply);
    this.process.stdin.write(`${text}\n`);
    await this.waitFor(reply, before + 1);
  }

  stopServer() { return this.command('stop', 'stopped'); }

  startServer() { return this.command('start', 'ready'); }

  /** Para de responder sem fechar nada, como um Wi-Fi que morre em silêncio. O Windows não tem como: ver {@link CAN_FREEZE}. */
  freeze() { this.process.kill('SIGSTOP'); }

  unfreeze() { if (CAN_FREEZE) this.process.kill('SIGCONT'); }

  async exit() {
    this.unfreeze();
    const gone = new Promise((resolve) => this.process.once('exit', resolve));
    this.process.stdin.write('exit\n');
    await gone;
    fs.rmSync(this.folder, { recursive: true, force: true });
  }
}

/** Um dedo na tela. Os toques seguem o mesmo caminho dos de um celular, com rolagem e gestos. */
class Finger {
  #page;
  #browser;
  #at = [0, 0];

  static async on(page) {
    const finger = new Finger();
    finger.#page = page;
    finger.#browser = await page.context().newCDPSession(page);
    return finger;
  }

  /** @param target Um seletor ou um ponto da tela. */
  async press(target) {
    this.#at = await this.#find(target);
    await this.#send('touchStart');
  }

  async moveTo(target, { steps = 10, pause = 12 } = {}) {
    const [from, to] = [this.#at, await this.#find(target)];
    for (let i = 1; i <= steps; i++) {
      this.#at = from.map((start, axis) => start + ((to[axis] - start) * i) / steps);
      await this.#send('touchMove');
      await this.#page.waitForTimeout(pause);
    }
  }

  release() { return this.#send('touchEnd'); }

  /** Segura uma tecla, durante a edição, até ela sair do lugar. */
  async lift(target) {
    await this.press(target);
    await this.#page.waitForSelector('.deck[data-dragging]');
  }

  /** Leva uma tecla até outro lugar e solta. */
  async drag(from, to) {
    await this.lift(from);
    await this.moveTo(to);
    await this.release();
  }

  async swipe(from, to) {
    await this.press(from);
    await this.moveTo(to, { steps: 6 });
    await this.release();
  }

  async #find(target) {
    if (Array.isArray(target)) return target;
    const { x, y, width, height } = await this.#page.locator(target).first().boundingBox();
    return [x + width / 2, y + height / 2];
  }

  #send(type) {
    const [x, y] = this.#at;
    return this.#browser.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x, y }] });
  }
}

function findFreePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer().on('error', reject).listen(0, '127.0.0.1', () => {
      const { port } = probe.address();
      probe.close(() => resolve(port));
    });
  });
}

/**
 * Abre o painel. Sem "trusted", passa pelo aviso do Chrome, como no modo rápido.
 * Com "pin", abre pelo link do QR code, que leva o PIN depois do "#".
 */
async function openPhone(browser, pc, { trusted = false, pin } = {}) {
  const context = await browser.newContext(PHONE);
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto(pin ? `${pc.url}/#${pin}` : pc.url).catch(() => {});
  if (!trusted) await acceptWarning(page);
  await page.waitForSelector('.pin, .deck');
  return { context, page, errors };
}

/** O aviso do Chrome para um certificado que ele não conhece: Avançadas e o link para continuar. */
async function acceptWarning(page) {
  await page.click('#details-button');
  await page.click('#proceed-link');
}

async function typePin(page, pin) {
  for (const digit of pin) await page.tap(`.keypad .key:text-is("${digit}")`);
}

async function pair(page, pc) {
  await typePin(page, pc.pin);
  await lights(page, 'on');
}

/** Espera a página do painel chegar e parar. */
const arrive = (page, name) => page.waitForFunction((wanted) => {
  const grid = document.querySelector(`.grid[aria-label="${wanted}"]`);
  const strip = document.querySelector('.strip');
  return grid && Math.abs(grid.getBoundingClientRect().left - strip.getBoundingClientRect().left) < 2
    && document.querySelector('.tab[aria-current]').textContent === wanted;
}, name);

const lights = (page, state, timeout = 5000) => page.waitForSelector(`.deck[data-light="${state}"]`, { timeout });

/** Navegador que confia no certificado do PC, como um celular com ele instalado. */
async function launchTrusting(pc) {
  const { hostname, port } = new URL(pc.url);
  const key = await new Promise((resolve, reject) => {
    const socket = tls.connect({ host: hostname, port, rejectUnauthorized: false }, () => {
      resolve(new crypto.X509Certificate(socket.getPeerCertificate().raw).publicKey.export({ type: 'spki', format: 'der' }));
      socket.end();
    }).on('error', reject);
  });
  const hash = crypto.createHash('sha256').update(key).digest('base64');
  return launch(`--ignore-certificate-errors-spki-list=${hash}`);
}

/** MEUDECK_BROWSER troca o navegador: no teste do Windows, o Edge que já vem instalado. */
const launch = (...args) =>
  chromium.launch({ channel: process.env.MEUDECK_BROWSER ?? 'chromium', args: ['--no-proxy-server', ...args] });

async function until(check, what, limit = 10000) {
  const deadline = Date.now() + limit;
  while (!(await check())) {
    if (Date.now() > deadline) throw new Error(`Tempo esgotado esperando ${what}.`);
    await new Promise((resolve) => setTimeout(resolve, 25));
  }
}

module.exports = { CAN_FREEZE, Finger, PHONE, SMALL_PANEL, TEST_KEY, Pc, acceptWarning, arrive, launch, launchTrusting, lights, openPhone, pair, typePin, until };
