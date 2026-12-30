const assert = require('node:assert/strict');
const { after, afterEach, before, beforeEach, describe, it } = require('node:test');
const { TEST_KEY, Pc, launch, launchTrusting, lights, openPhone, pair, typePin, until } = require('./phone.cjs');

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

  it('percebe uma queda silenciosa, em que ninguém avisa que a rede morreu', async () => {
    await pair(page, pc);
    pc.freeze();
    await lights(page, 'off', 15000);
    pc.unfreeze();
    await lights(page, 'on', 8000);
  });

  it('confere a conexão assim que a tela volta, sem esperar o próximo pulso', async () => {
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
    await play.tap();
    await page.waitForSelector('.key[data-result="error"]');
    assert.match(await page.textContent('.toast'), /Abra o app/);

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
    await page.waitForSelector('.key[data-idle][aria-label="Tocar"]:not([data-image])');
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
    await page.waitForFunction(() => !document.querySelector('.key[data-open]'));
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
      await pc.startServer();
      await lights(page, 'on', 8000);
    } finally {
      await browser.close();
      await pc.exit();
    }
  });
});
