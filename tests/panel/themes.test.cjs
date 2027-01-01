const assert = require('node:assert/strict');
const { after, afterEach, before, beforeEach, describe, it } = require('node:test');
const { Pc, TEST_KEY, launch, openPhone, pair, until } = require('./phone.cjs');

const THEMES = ['black', 'white', 'sunset', 'bonfire', 'blocks', 'future'];
const COLORS = ['#e5383b', '#f26b21', '#f5b301', '#1db954', '#12a594', '#1c9cf0', '#2f6bff', '#7048e8', '#d6409f', '#48515e', '#e8eaed'];
const STATES = [{}, { active: true }, { active: false }, { open: true }, { open: false }];
/** O do Preto, no pior caso. Nenhum tema pode ser mais difícil de ler que ele. */
const MIN_CONTRAST = 3.8;

describe('temas do painel', { concurrency: false }, () => {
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
    assert.equal(await page.locator('.theme .stage').count(), THEMES.length);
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
    await page.setViewportSize({ width: 1400, height: 760 });
    for (const theme of THEMES) {
      const ratios = await measureContrast(page, theme);
      const worst = Math.min(...ratios);
      const at = ratios.indexOf(worst);
      const where = `${COLORS[at % COLORS.length]} ${JSON.stringify(STATES[Math.floor(at / COLORS.length)])}`;
      assert.ok(worst >= MIN_CONTRAST, `${theme}: contraste ${worst.toFixed(1)} em ${where}`);
    }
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

/**
 * Uma tecla de cada cor em cada estado, no tema pedido. Compara a cor do nome com os pontos da tela que ficam atrás dele,
 * porque a luz da tecla não é uma cor só. Devolve o contraste de cada uma, sem contar os 10% piores pontos.
 */
async function measureContrast(page, theme) {
  await page.evaluate(async ([id, colors, states]) => {
    const { Key } = await import('/key.js');
    document.querySelector('#sample')?.remove();
    const stage = Object.assign(document.createElement('div'), { id: 'sample', className: 'stage' });
    Object.assign(stage.dataset, { theme: id, light: 'on' });
    Object.assign(stage.style, { position: 'fixed', inset: 0, zIndex: 9, display: 'grid', gap: '12px', padding: '20px', gridTemplateColumns: `repeat(${colors.length}, 112px)`, gridAutoRows: '112px' });
    stage.style.setProperty('--key', '112px');
    for (const live of states) {
      for (const color of colors) {
        const key = new Key({ name: 'Testar agora', icon: 'mic', color }, () => {});
        key.setLive(live);
        stage.append(key.element);
      }
    }
    document.body.append(stage);
    await document.fonts.load(`700 16px ${getComputedStyle(stage).fontFamily}`);
  }, [theme, COLORS, STATES]);
  await page.waitForTimeout(900); // as teclas acendem uma a uma
  const names = await page.$$eval('#sample .name', (all) => all.map((element) => {
    const range = document.createRange();
    range.selectNodeContents(element);
    const { x, y, width, height } = range.getBoundingClientRect();
    return { x, y, width, height, color: getComputedStyle(element).color };
  }));
  await page.$$eval('#sample .cap > span', (all) => all.forEach((element) => { element.style.visibility = 'hidden'; }));
  const shot = (await page.screenshot()).toString('base64');
  return page.evaluate(async ([source, labels]) => {
    const image = new Image();
    image.src = `data:image/png;base64,${source}`;
    await image.decode();
    const canvas = Object.assign(document.createElement('canvas'), { width: image.width, height: image.height });
    const context = canvas.getContext('2d', { willReadFrequently: true });
    context.drawImage(image, 0, 0);
    const scale = image.width / innerWidth;
    const linear = (value) => (value / 255 <= .04045 ? value / 255 / 12.92 : ((value / 255 + .055) / 1.055) ** 2.4);
    const luminance = ([r, g, b]) => .2126 * linear(r) + .7152 * linear(g) + .0722 * linear(b);
    const pen = Object.assign(document.createElement('canvas'), { width: 1, height: 1 }).getContext('2d', { willReadFrequently: true });
    const paint = (...colors) => {
      for (const color of colors) {
        pen.fillStyle = color;
        pen.fillRect(0, 0, 1, 1);
      }
      return luminance(pen.getImageData(0, 0, 1, 1).data);
    };
    return labels.map(({ x, y, width, height, color }) => {
      const { data } = context.getImageData(x * scale, y * scale, width * scale, height * scale);
      const ratios = [];
      for (let i = 0; i < data.length; i += 28) { // um ponto a cada sete
        const behind = [data[i], data[i + 1], data[i + 2]];
        const pair = [paint(`rgb(${behind})`, color), luminance(behind)].sort((a, b) => b - a);
        ratios.push((pair[0] + .05) / (pair[1] + .05));
      }
      return ratios.sort((a, b) => a - b)[Math.floor(ratios.length * .1)];
    });
  }, [shot, names]);
}
