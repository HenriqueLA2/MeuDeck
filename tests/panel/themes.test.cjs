const assert = require('node:assert/strict');
const { after, afterEach, before, beforeEach, describe, it } = require('node:test');
const { assertKeysReadable } = require('./contrast.cjs');
const { Pc, TEST_KEY, launch, openPhone, pair, until } = require('./phone.cjs');

const READY = ['black', 'white', 'sunset', 'bonfire', 'blocks', 'future'];

describe('temas prontos', { concurrency: false }, () => {
  let browser, pc, phone, page;

  before(async () => { browser = await launch(); });
  after(() => browser.close());

  beforeEach(async () => {
    pc = await Pc.start();
    phone = await openPhone(browser, pc);
    page = phone.page;
    await pair(page, pc);
    await page.tap('.notice [aria-label="Agora não"]');
  });

  afterEach(async () => {
    await phone.context.close();
    await pc.exit();
    assert.deepEqual(phone.errors, [], 'erros de JavaScript no painel');
  });

  const themeOf = (target) => target.getAttribute('html', 'data-theme');
  const card = (theme) => `.theme:has(input[value="${theme}"])`;

  async function openGallery() {
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('.row:has-text("Tema")');
    await page.waitForSelector(card('black'));
  }

  it('um toque na galeria muda o painel na hora, em todos os celulares, e continua depois de recarregar', async () => {
    const other = await openPhone(browser, pc);
    await pair(other.page, pc);
    await openGallery();
    assert.equal(await page.locator('.theme .stage').count(), READY.length + 1, 'os prontos e o que a pessoa monta');
    assert.ok(await page.isChecked(`${card('black')} input`));

    await page.tap(card('bonfire'));
    await until(async () => await themeOf(page) === 'bonfire' && await themeOf(other.page) === 'bonfire', 'o tema chegar aos dois');
    assert.ok(await page.isChecked(`${card('bonfire')} input`));
    assert.equal(await page.getAttribute('meta[name="theme-color"]', 'content'), '#0b0908');
    assert.match(await page.$eval('.deck', (deck) => getComputedStyle(deck, '::before').backgroundImage), /bonfire\.webp/);
    await page.tap('.sheet [aria-label="Voltar"]');
    await page.waitForSelector('.row:has-text("Tema"):has-text("Fogueira")');

    // Antes mesmo de falar com o PC, ele já abre com o tema.
    await pc.stopServer();
    await other.page.waitForSelector('.deck[data-light="off"]');
    assert.equal(await other.page.evaluate(() => JSON.parse(localStorage.getItem('theme'))), 'bonfire');
    await pc.startServer();
    await page.reload();
    await page.waitForSelector('.deck[data-theme="bonfire"][data-light="on"]');
    await other.context.close();
  });

  it('se o PC não guardar o tema, o painel volta ao que era e diz por quê', async () => {
    await openGallery();
    await pc.stopServer();
    await page.waitForSelector('.deck[data-light="off"]', { state: 'attached' });
    await page.tap(card('white'));
    await page.waitForSelector('.sheet .error:has-text("Sem conexão com o PC.")');
    assert.equal(await themeOf(page), 'black');
    assert.ok(await page.isChecked(`${card('black')} input`));
  });

  it('a tela do PIN não tem tema, e o de uma versão mais nova aparece como o Preto', async () => {
    await pc.command('theme-set', 'theme');
    await until(async () => await themeOf(page) === 'white', 'o tema do PC');
    await pc.command('revoke', 'revoked');
    await page.waitForSelector('.pin');
    assert.equal(await themeOf(page), 'black');

    await page.evaluate(async () => (await import('/theme.js')).theme.set('tema-do-futuro'));
    assert.equal(await themeOf(page), 'black');
  });

  it('o nome da tecla se lê em todos os temas, com qualquer cor e em qualquer estado', async () => {
    for (const theme of READY) await assertKeysReadable(page, theme);
  });
});

describe('descanso do cenário', () => {
  it('escurece depois de cinco minutos sem toque, e o primeiro toque já vale na tecla', async () => {
    const [browser, pc] = await Promise.all([launch(), Pc.start()]);
    try {
      const phone = await openPhone(browser, pc);
      const { page } = phone;
      await pair(page, pc);
      await page.tap('.notice [aria-label="Agora não"]');
      await page.clock.install();
      await page.reload();
      await page.waitForSelector('.deck[data-light="on"]');
      await page.clock.fastForward(4 * 60_000);
      assert.equal(await page.locator('.deck[data-resting]').count(), 0);
      await page.clock.fastForward(2 * 60_000);
      await page.waitForSelector('.deck[data-resting]');

      // Para o painel, passaram minutos sem notícia do PC: ele reconecta antes de responder.
      await page.clock.resume();
      await page.waitForSelector('.deck[data-light="on"]');
      await page.tap(TEST_KEY);
      await page.waitForSelector(`${TEST_KEY}[data-result="ok"]`);
      assert.equal(await page.locator('.deck[data-resting]').count(), 0);
      assert.deepEqual(phone.errors, []);
    } finally {
      await browser.close();
      await pc.exit();
    }
  });
});
