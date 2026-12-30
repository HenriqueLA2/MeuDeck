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

/** O PC: o servidor de verdade, com comandos para simular o que acontece nele. */
class Pc {
  static async start() {
    const pc = new Pc();
    pc.folder = fs.mkdtempSync(path.join(os.tmpdir(), 'meudeck-painel-'));
    // Cada PC de teste tem a própria porta: assim vários testes podem rodar ao mesmo tempo.
    const security = path.join(pc.folder, 'security.json');
    if (!fs.existsSync(security)) {
      fs.writeFileSync(security, JSON.stringify({ version: 1, port: await findFreePort(), protectedPin: '', devices: [] }));
    }
    pc.events = [];
    pc.process = spawn('dotnet', [HOST, pc.folder]);
    readline.createInterface({ input: pc.process.stdout }).on('line', (line) => pc.events.push(JSON.parse(line)));
    await pc.waitFor('ready');
    return pc;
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

  /** Para de responder sem fechar nada, como um Wi-Fi que morre em silêncio. */
  freeze() { this.process.kill('SIGSTOP'); }

  unfreeze() { this.process.kill('SIGCONT'); }

  async exit() {
    this.unfreeze();
    const gone = new Promise((resolve) => this.process.once('exit', resolve));
    this.process.stdin.write('exit\n');
    await gone;
    fs.rmSync(this.folder, { recursive: true, force: true });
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

/** Abre o painel. Sem "trusted", passa pelo aviso do Chrome, como no modo rápido. */
async function openPhone(browser, pc, { trusted = false } = {}) {
  const context = await browser.newContext(PHONE);
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.goto(pc.url).catch(() => {});
  if (!trusted) {
    await page.click('#details-button');
    await page.click('#proceed-link');
  }
  await page.waitForSelector('.pin, .deck');
  return { context, page, errors };
}

async function typePin(page, pin) {
  for (const digit of pin) await page.tap(`.keypad .key:text-is("${digit}")`);
}

async function pair(page, pc) {
  await typePin(page, pc.pin);
  await lights(page, 'on');
}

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

module.exports = { TEST_KEY, Pc, launch, launchTrusting, lights, openPhone, pair, typePin, until };
