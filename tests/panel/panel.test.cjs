const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { after, afterEach, before, beforeEach, describe, it } = require('node:test');
const { chromium } = require('playwright');
const { CAN_FREEZE, PHONE, TEST_KEY, Pc, acceptWarning, launch, launchTrusting, lights, openPhone, pair, typePin, until } = require('./phone.cjs');

const wrongPin = (pc) => (pc.pin === '000000' ? '111111' : '000000');
const message = (page) => page.textContent('.pin .message');
const status = (page) => page.textContent('.status');

describe('painel no celular', { concurrency: false }, () => {
  let browser, pc, phone, page;

  before(async () => { browser = await launch(); });
  after(() => browser.close());

  beforeEach(async () => {
    pc = await Pc.start();
    phone = await openPhone(browser, pc);
    page = phone.page;
  });

  afterEach(async () => {
    await phone.context.close();
    await pc.exit();
    assert.deepEqual(phone.errors, [], 'erros de JavaScript no painel');
  });

  it('pede o PIN uma vez e lembra do celular depois', async () => {
    await typePin(page, wrongPin(pc));
    await page.waitForFunction(() => document.querySelector('.message').textContent.includes('Restam 4'));
    await pair(page, pc);
    await page.reload();
    await lights(page, 'on');
    assert.equal(await status(page), 'PC-SALA');
  });

  it('entra direto pelo QR code, que leva o PIN, e tira o PIN do endereço', async () => {
    const [oldPin, scanned] = [pc.pin, await openPhone(browser, pc, { pin: pc.pin })];
    await lights(scanned.page, 'on');
    assert.equal(new URL(scanned.page.url()).hash, '');
    await scanned.context.close();

    // Com o painel já aberto na tela do PIN, ler o código só muda o fim do endereço.
    await page.evaluate((pin) => { location.hash = pin; }, pc.pin);
    await lights(page, 'on');

    await pc.command('new-pin', 'pin');
    const late = await openPhone(browser, pc, { pin: oldPin });
    await late.page.waitForSelector('text=Este QR code é antigo. Digite o PIN que aparece agora no PC.');
    await pair(late.page, pc);
    await late.context.close();
  });

  it('bloqueia o teclado depois de cinco PINs errados e mostra a contagem', async () => {
    for (let i = 0; i < 5; i++) {
      await typePin(page, wrongPin(pc));
      await page.waitForFunction(() => document.querySelectorAll('.light[data-on]').length === 0);
    }
    await page.waitForSelector('.pin[data-locked]');
    assert.match(await message(page), /Tente de novo em 0:(2\d|30)/);
    await page.reload();
    await page.waitForSelector('.pin[data-locked]');
  });

  it('executa a ação no PC e confirma o toque', async () => {
    await pair(page, pc);
    await page.tap(TEST_KEY);
    await page.waitForSelector('.key[data-result="ok"]');
    await pc.waitFor('notification');
    assert.equal(await page.textContent('.toast'), 'O PC recebeu o toque.');
  });

  it('apaga as teclas quando o PC fecha e reconecta sozinho quando ele volta', async () => {
    await pair(page, pc);
    await pc.stopServer();
    await lights(page, 'off', 1000);
    assert.equal(await status(page), 'O MeuDeck foi fechado no PC.');

    await page.tap(TEST_KEY);
    await page.waitForSelector('.key[data-result="error"]');
    assert.equal(await page.textContent('.toast'), 'Sem conexão com o PC.');

    await page.waitForTimeout(2500);
    assert.equal(await status(page), 'O MeuDeck foi fechado no PC.');
    await pc.startServer();
    await lights(page, 'on', 6000);
    assert.equal(pc.count('notification'), 0, 'um toque sem conexão não pode ser executado depois');
  });

  it('explica que o Chrome esqueceu a confirmação e reconecta sem pedir o PIN', async () => {
    await pair(page, pc);
    await page.tap('.notice [aria-label="Agora não"]');
    await page.reload();
    await lights(page, 'on');
    await page.waitForTimeout(300);
    assert.equal(await page.isVisible('.notice'), false, 'o convite dispensado não volta à toa');

    // Outro certificado no mesmo endereço: para o Chrome, é o mesmo que a confirmação ter vencido.
    await pc.restart((folder) => {
      const certificates = path.join(folder, 'certificates');
      for (const name of fs.readdirSync(certificates)) if (name.startsWith('server')) fs.rmSync(path.join(certificates, name));
    });
    await page.waitForFunction(() => document.querySelector('.status').textContent === 'O Chrome esqueceu a sua confirmação.');
    await page.tap('.help:has-text("Reconectar")');
    await page.waitForSelector('.sheet h2:text-is("Confirme de novo no Chrome")');
    await page.tap('.sheet .button:text-is("Recarregar")');
    await acceptWarning(page);
    await lights(page, 'on');

    await page.tap('.notice:has-text("Para o Chrome não esquecer de novo") .button');
    await page.waitForSelector('.sheet h2:text-is("Remover o aviso do Chrome")');
  });

  it('percebe a recusa do Chrome mesmo quando uma conexão antiga ainda responde', async () => {
    await pair(page, pc);
    // O pedido comum passa e o WebSocket não abre: é o que acontece quando a confirmação vence no meio do uso.
    await page.evaluate(() => {
      const Real = window.WebSocket;
      window.WebSocket = class extends Real { constructor() { super(`wss://${location.host}/recusado`); } };
    });
    await pc.stopServer();
    await pc.startServer();
    await page.waitForSelector('.help:has-text("Reconectar")', { timeout: 8000 });
  });

  it('não culpa o Chrome por um soluço da rede depois que o MeuDeck foi fechado', async () => {
    await pair(page, pc);
    await page.clock.install();
    await pc.stopServer();
    await lights(page, 'off');
    // Uma única tentativa que demora, entre outras recusadas na hora.
    await page.evaluate(() => {
      const [now, ask] = [performance.now.bind(performance), window.fetch];
      let [delay, attempts] = [0, 0];
      performance.now = () => now() + delay;
      window.fetch = async (...request) => {
        try { return await ask(...request); } finally {
          if (++attempts === 2) delay = 2000;
          window.attempts = attempts;
        }
      };
    });
    for (let i = 2; i < 9; i++) {
      await page.clock.fastForward(6000);
      await page.waitForFunction((count) => window.attempts >= count, i);
    }
    assert.equal(await status(page), 'O MeuDeck foi fechado no PC.');
  });

  it('oferece ajuda se o PC não volta, e a ajuda fecha sozinha quando ele volta', async () => {
    await pair(page, pc);
    await page.clock.install();
    await pc.stopServer();
    await lights(page, 'off');
    assert.equal(await page.isVisible('.help'), false, 'quase sempre o painel reconecta antes de alguém precisar');
    await page.clock.fastForward(13_000);
    await page.tap('.help:has-text("O que fazer?")');
    await page.waitForSelector('.sheet h2:text-is("Sem conexão com PC-SALA")');
    assert.equal(await page.locator('.sheet .button:text-is("Recarregar")').count(), 1);
    await pc.startServer();
    await page.waitForSelector('.sheet', { state: 'detached', timeout: 8000 });
    await lights(page, 'on');
    assert.equal(await page.isVisible('.help'), false);
  });

  it('percebe uma queda silenciosa, em que ninguém avisa que a rede morreu', { skip: !CAN_FREEZE }, async () => {
    await pair(page, pc);
    pc.freeze();
    await lights(page, 'off', 15000);
    pc.unfreeze();
    await lights(page, 'on', 8000);
  });

  it('confere a conexão assim que a tela volta, sem esperar o próximo pulso', { skip: !CAN_FREEZE }, async () => {
    await pair(page, pc);
    pc.freeze();
    // A página ficou parada enquanto a tela estava apagada: o último sinal do PC é antigo.
    await page.evaluate(() => {
      const now = Date.now;
      Date.now = () => now() + 5000;
      document.dispatchEvent(new Event('visibilitychange'));
    });
    await lights(page, 'off', 2500);
    pc.unfreeze();
    await lights(page, 'on', 8000);
  });

  it('volta para o PIN na hora em que o acesso é removido no PC', async () => {
    await pair(page, pc);
    await pc.command('revoke', 'revoked');
    await page.waitForSelector('.pin', { timeout: 2000 });
    await pair(page, pc);
    await page.tap(TEST_KEY);
    await page.waitForSelector('.key[data-result="ok"]');
  });

  /** O navegador guarda o endereço do QR code, com o PIN. Tocar nele no histórico não pode bastar para voltar. */
  it('quem foi removido não volta pelo endereço do QR code', async () => {
    const link = `${pc.url}/#${pc.pin}`;
    const other = await openPhone(browser, pc, { pin: pc.pin });
    await lights(other.page, 'on');
    await pc.command('revoke', 'revoked');
    await other.page.waitForSelector('.pin');
    await other.page.goto('about:blank');
    await other.page.goto(link);
    await other.page.waitForSelector('text=Este QR code é antigo. Digite o PIN que aparece agora no PC.');
    assert.equal(await other.page.locator('.deck').count(), 0);
    await other.context.close();
  });

  /** Com o Wi-Fi um pouco lento, uma tentativa começava antes de a anterior terminar, e as duas ficavam de pé. */
  it('abre uma conexão só, mesmo com a rede mudando no meio da abertura', async () => {
    await pair(page, pc);
    const browserSide = await page.context().newCDPSession(page);
    await browserSide.send('Network.enable');
    await browserSide.send('Network.emulateNetworkConditions', { offline: false, latency: 30, downloadThroughput: -1, uploadThroughput: -1 });
    const alive = new Set();
    page.on('websocket', (socket) => {
      alive.add(socket);
      socket.on('close', () => alive.delete(socket));
    });
    await page.addInitScript(() => {
      // Assim que a primeira conexão começa a abrir, o celular avisa que a rede mudou.
      const Real = window.WebSocket;
      window.WebSocket = class extends Real {
        constructor(...options) {
          super(...options);
          window.WebSocket = Real;
          setTimeout(() => dispatchEvent(new Event('online')));
        }
      };
      window.blinks = 0;
      addEventListener('DOMContentLoaded', () => new MutationObserver(() => {
        if (document.querySelector('.deck')?.dataset.light === 'off') window.blinks++;
      }).observe(document.body, { subtree: true, attributes: true, attributeFilter: ['data-light'] }));
    });
    let opened = 0;
    page.on('websocket', () => { opened++; });
    await page.reload();
    await lights(page, 'on');
    await page.evaluate(() => { window.blinks = 0; });
    await page.waitForTimeout(5500); // o limite de uma tentativa de abrir
    assert.equal(opened, 2, 'o teste precisa interromper a primeira');
    assert.equal(alive.size, 1);
    assert.equal(await page.evaluate(() => window.blinks), 0, 'uma tentativa abandonada derrubou a conexão');
  });

  it('desconecta pelo próprio celular', async () => {
    await pair(page, pc);
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('text=Desconectar este celular');
    await page.tap('.button.danger');
    await page.waitForSelector('.pin');
    await page.reload();
    await page.waitForSelector('.pin');
  });

  it('entra em tela cheia no último dígito, e não no meio da digitação', async () => {
    const isFullscreen = () => page.evaluate(() => document.fullscreenElement !== null);
    await typePin(page, pc.pin.slice(0, 5));
    assert.equal(await isFullscreen(), false);
    await typePin(page, pc.pin.slice(5));
    await lights(page, 'on');
    assert.equal(await isFullscreen(), true);

    await page.tap('[aria-label="Sair da tela cheia"]');
    await page.waitForFunction(() => document.fullscreenElement === null);
    await page.tap(TEST_KEY);
    await page.waitForSelector('.key[data-result="ok"]');
    assert.equal(await isFullscreen(), false, 'quem saiu de propósito não deve voltar sem pedir');
  });

  it('mantém a tela acesa e pede de novo quando o Android solta o bloqueio', async () => {
    await pair(page, pc);
    await page.evaluate(() => {
      window.requests = 0;
      const request = navigator.wakeLock.request.bind(navigator.wakeLock);
      navigator.wakeLock.request = async (type) => {
        window.requests++;
        return (window.lock = await request(type));
      };
    });
    const switchAwake = () => page.tap('.toggle:has-text("Tela sempre acesa") input');
    await page.tap('[aria-label="Ajustes"]');
    await page.waitForSelector('text=A tela não apaga enquanto o painel estiver aberto.');
    await switchAwake();
    await page.waitForSelector('text=A tela apaga no tempo normal do celular.');
    await switchAwake();
    await page.waitForSelector('text=A tela não apaga enquanto o painel estiver aberto.');

    await page.evaluate(async () => {
      await window.lock.release();
      document.dispatchEvent(new Event('visibilitychange'));
    });
    await page.waitForFunction(() => window.requests === 2 && !window.lock.released);
  });

  it('deixa a tela apagar depois de cinco minutos sem o PC e volta a segurá-la quando ele liga', async () => {
    const [held, resting] = ['A tela não apaga enquanto o painel estiver aberto.', 'Sem o PC, a tela apaga no tempo normal do celular.'];
    await pair(page, pc);
    await page.clock.install();
    await pc.stopServer();
    await lights(page, 'off');
    await page.tap('[aria-label="Ajustes"]');
    await page.clock.fastForward('04:50');
    await page.waitForSelector(`text=${held}`);
    await page.clock.fastForward('00:15');
    await page.waitForSelector(`text=${resting}`);
    await pc.startServer();
    await page.waitForSelector(`text=${held}`, { timeout: 8000 });
  });

  it('recarrega o painel quando o PC passa a ter outra versão', async () => {
    await pair(page, pc);
    await pc.stopServer();
    await lights(page, 'off');
    await page.evaluate(() => {
      window.oldPage = true;
      document.querySelector('meta[name="panel-version"]').content = 'versao-antiga';
    });
    await pc.startServer();
    await page.waitForFunction(() => !window.oldPage, null, { timeout: 8000 });
    await lights(page, 'on');
  });

  it('mostra a música do Spotify e acompanha pausa, troca e fechamento', async () => {
    const play = page.locator('.key[aria-label^="Tocar"]');
    const playIcon = (name) => play.locator(`[data-icon="${name}"]`).waitFor();
    const song = (title) => page.waitForFunction((text) => document.querySelector('.status strong')?.textContent === text, title);
    await pair(page, pc);
    await page.waitForSelector('.key[aria-label="Tocar"][data-open="false"]'); // fechado, mas dá para abrir
    await pc.command('spotify-open', 'spotify');
    await song('Águas de março');
    await page.waitForSelector('.key[data-image]');
    await playIcon('pause');
    assert.equal(await play.locator('.name').textContent(), 'Águas de março');
    const firstCover = await play.evaluate((key) => key.style.getPropertyValue('--image'));

    await play.tap();
    await playIcon('play');
    await page.tap('.key[aria-label="Próxima"]');
    await song('Uma música de nome bem comprido, só para testar');
    await playIcon('pause');
    await until(() => play.evaluate((key, old) => key.style.getPropertyValue('--image') !== old, firstCover), 'a capa trocar');
    await page.tap('.key[aria-label="Anterior"]');
    await song('Águas de março');

    await pc.command('spotify-close', 'spotify');
    await page.waitForFunction(() => document.querySelector('.status').textContent === 'PC-SALA');
    await page.waitForSelector('.key[data-open="false"][aria-label="Tocar"]:not([data-image])');
  });

  it('destaca a cena do OBS que está no ar, trocada pelo celular ou pelo PC', async () => {
    const onAir = (scene) => page.waitForFunction((name) => {
      const active = [...document.querySelectorAll('.key[aria-pressed="true"]')];
      return active.length === 1 && active[0].getAttribute('aria-label') === name;
    }, scene);
    await pair(page, pc);
    await pc.command('obs-open', 'obs');
    await onAir('Início');

    await page.tap('.key[aria-label="Jogo"]');
    await onAir('Jogo');
    await pc.command('obs-switch', 'obs');
    await onAir('Câmera');

    await pc.command('obs-close', 'obs');
    await page.waitForFunction(() => document.querySelectorAll('.key[aria-pressed]').length === 0);
    await page.tap('.key[aria-label="Jogo"]');
    await page.waitForFunction(() => document.querySelector('.toast').textContent === 'O OBS está fechado no PC.');
  });

  it('busca de novo a capa e os ícones quando o Wi-Fi falha na hora', async () => {
    let failures = 0;
    await page.route('**/api/images/*', (route) => (failures++ < 3 ? route.abort() : route.continue()));
    await pair(page, pc);
    await pc.command('apps-choose', 'apps');
    await pc.command('spotify-open', 'spotify');
    await page.waitForFunction(() => document.querySelectorAll('.icon img').length === 2);
    await page.waitForSelector('.key[data-image]');
    assert.ok(failures > 3);
  });

  it('abre aplicativos da lista do PC, com o ícone deles, e mostra quais estão abertos', async () => {
    const key = (name, state = '') => `.key[aria-label="${name}"]${state}`;
    await pair(page, pc);
    await pc.command('apps-choose', 'apps');
    await page.waitForSelector(key('Navegador', '[data-open="false"]'));
    await page.waitForFunction(() => document.querySelectorAll('.icon img').length === 2);
    assert.equal(await page.locator(`${key('Editor de vídeo')} svg[data-icon="app"]`).count(), 1);

    await page.tap(key('Navegador'));
    assert.equal(await pc.waitFor('app-opened'), 'navegador.exe');
    await page.waitForSelector(key('Navegador', '[data-open="true"][data-result="ok"]'));
    assert.equal(await page.locator('.key[data-open="true"]').count(), 1);

    await pc.command('apps-close', 'apps');
    await page.waitForSelector(key('Navegador', '[data-open="false"]'));
    await pc.command('apps-clear', 'apps');
    await page.waitForSelector(key('Navegador'), { state: 'detached' });
  });

  it('acende só as teclas das cenas novas, sem redesenhar as outras', async () => {
    await pair(page, pc);
    await pc.command('spotify-open', 'spotify');
    await page.waitForSelector('.key[data-image]');
    await page.waitForTimeout(800); // as teclas terminam de acender
    await page.evaluate(() => {
      window.lit = [];
      document.querySelector('.key[data-image]').dataset.original = '';
      document.addEventListener('animationstart', ({ target }) => window.lit.push(target.getAttribute('aria-label')));
    });
    await pc.command('obs-open', 'obs');
    await page.waitForFunction(() => window.lit.includes('Câmera'));
    await page.waitForTimeout(300);
    assert.deepEqual(await page.evaluate(() => window.lit), ['Início', 'Jogo', 'Câmera']);
    assert.equal(await page.locator('.key[data-image][data-original]').count(), 1);
  });

  it('avisa que há teclas escondidas embaixo só enquanto houver', async () => {
    const isSignOn = (on) => page.waitForFunction((fade) =>
      getComputedStyle(document.querySelector('.grid')).getPropertyValue('--fade') === fade, on ? '72px' : '0px');
    await pair(page, pc);
    await pc.command('obs-open', 'obs');
    await page.waitForSelector('.key[aria-label="Jogo"]');
    await isSignOn(false);

    await page.setViewportSize({ width: 330, height: 250 });
    await isSignOn(true);
    await page.$eval('.grid', (grid) => { grid.scrollTop = grid.scrollHeight; });
    await isSignOn(false);
  });

  it('oferece o certificado para baixar no modo rápido', async () => {
    await pair(page, pc);
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('text=Remover o aviso do Chrome');
    const [download] = await Promise.all([page.waitForEvent('download'), page.tap('text=Baixar o certificado')]);
    assert.equal(download.suggestedFilename(), 'MeuDeck.crt');
  });
});

describe('sem o certificado instalado, uma semana depois', { concurrency: false }, () => {
  it('reconecta com um toque quando a confirmação do Chrome vence no meio do uso', async () => {
    const pc = await Pc.start();
    const profile = fs.mkdtempSync(path.join(os.tmpdir(), 'meudeck-perfil-'));
    const open = async () => {
      const context = await chromium.launchPersistentContext(profile, { ...PHONE, channel: 'chromium', args: ['--no-proxy-server'] });
      const [page] = context.pages();
      await page.goto(pc.url).catch(() => {});
      return { context, page };
    };
    let phone = await open();
    try {
      await acceptWarning(phone.page);
      await phone.page.waitForSelector('.pin');
      await pair(phone.page, pc);
      await phone.page.tap('.notice [aria-label="Agora não"]');
      await phone.context.close();

      // O Chrome anota até quando a confirmação vale. Em vez de esperar 7 dias, o teste adianta essa data.
      const file = path.join(profile, 'Default', 'Preferences');
      const preferences = JSON.parse(fs.readFileSync(file, 'utf8'));
      const [decision] = Object.values(preferences.profile.content_settings.exceptions.ssl_cert_decisions);
      const [now, sinceYear1601] = [Date.now(), 11644473600000n];
      const left = Number(BigInt(decision.setting.decision_expiration_time) / 1000n - sinceYear1601) - now;
      assert.equal(Math.round(left / 86_400_000), 7, 'o guia e o painel dizem que é uma vez por semana');
      decision.setting.decision_expiration_time = String((BigInt(now + 4000) + sinceYear1601) * 1000n);
      fs.writeFileSync(file, JSON.stringify(preferences));

      phone = await open();
      const { context, page } = phone;
      await lights(page, 'on');
      await page.waitForTimeout(4500);
      assert.equal(await status(page), 'PC-SALA', 'quem já está conectado continua');
      await context.setOffline(true);
      await lights(page, 'off');
      await context.setOffline(false);

      await page.tap('.help:has-text("Reconectar")');
      await page.tap('.sheet .button:text-is("Recarregar")');
      await acceptWarning(page);
      await lights(page, 'on');
      await page.waitForSelector('.notice:has-text("Para o Chrome não esquecer de novo")');
    } finally {
      await phone.context.close();
      fs.rmSync(profile, { recursive: true, force: true });
      await pc.exit();
    }
  });
});

describe('com o certificado instalado', { concurrency: false }, () => {
  it('abre mesmo com o PC desligado e conecta sozinho quando ele liga', async () => {
    const pc = await Pc.start();
    const browser = await launchTrusting(pc);
    try {
      const { page } = await openPhone(browser, pc, { trusted: true });
      await pair(page, pc);
      await page.evaluate(() => navigator.serviceWorker.ready);
      await until(() => page.evaluate(() => navigator.serviceWorker.controller !== null), 'o painel ficar guardado');
      await pc.stopServer();
      await page.reload();
      await lights(page, 'off');
      assert.equal(await page.locator('.grid .key').count(), 4, 'as últimas teclas conhecidas aparecem apagadas');
      assert.equal(await page.isVisible('.notice'), false, 'quem já instalou o certificado não recebe o convite');
      await pc.startServer();
      await lights(page, 'on', 8000);
    } finally {
      await browser.close();
      await pc.exit();
    }
  });
});
