const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { after, afterEach, before, beforeEach, describe, it } = require('node:test');
const { MIN_CONTRAST, assertKeysReadable, measureGrounds } = require('./contrast.cjs');
const { CAN_FREEZE, Pc, lights, launch, openPhone, pair, until } = require('./phone.cjs');

describe('tema que a pessoa monta', { concurrency: false }, () => {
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

  const saved = () => JSON.parse(fs.readFileSync(path.join(pc.folder, 'panel.json'), 'utf8'));
  const photoFile = () => path.join(pc.folder, 'theme-photo');
  const lookOf = (target) => target.$eval('.deck', ({ dataset: { theme, tone, shape } }) => `${theme} ${tone} ${shape}`);
  const wears = (look, ...phones) => until(async () => (await Promise.all(phones.map(({ page: target }) => lookOf(target)))).every((found) => found === look), `o tema ${look}`);
  const swatch = (name) => `.swatch:has([aria-label="${name}"])`;
  const shape = (name) => `.shape:has-text("${name}")`;
  const choosePhoto = (buffer, name = 'foto.jpg') => page.setInputFiles('.photo-button input', { name, mimeType: 'image/jpeg', buffer });
  const hasPhoto = (target) => target.evaluate(() => document.documentElement.style.getPropertyValue('--photo').startsWith('url('));

  async function openEditor() {
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('.row:has-text("Tema")');
    await page.tap('.theme:has(input[value="custom"])');
    await page.waitForSelector('.big-preview');
  }

  it('a cor e o formato mudam na hora em todos os celulares, e continuam guardados ao usar outro tema', async () => {
    const other = await openPhone(browser, pc);
    await pair(other.page, pc);
    await openEditor();
    await wears('custom dark rounded', phone, other);
    await page.tap(swatch('Rosa-claro'));
    await page.tap(shape('Redondo'));
    await wears('custom light round', phone, other);
    assert.ok(await page.isChecked(`${swatch('Rosa-claro')} input`));
    assert.ok(await page.isChecked(`${shape('Redondo')} input`));
    assert.equal(await page.getAttribute('meta[name="theme-color"]', 'content'), '#f6cdd8');
    assert.equal(await other.page.$eval('.grid .cap', (cap) => getComputedStyle(cap).borderRadius), '50%');
    await until(() => saved().customTheme?.shape === 'round', 'o PC guardar');
    assert.deepEqual(saved().customTheme, { color: '#f6cdd8', shape: 'round' });

    await page.tap('.sheet [aria-label="Voltar"]');
    await page.tap('.theme:has(input[value="black"])');
    await until(() => saved().theme === 'black', 'o Preto');
    await page.tap('.theme:has(input[value="custom"])');
    await wears('custom light round', phone, other);
    assert.ok(await page.isChecked(`${swatch('Rosa-claro')} input`));

    // A prévia de uma tecla também segue o formato.
    await other.page.tap('[aria-label="Ajustes"]');
    await other.page.tap('.row:has-text("Editar o painel")');
    await other.page.tap('.key[aria-label="Editar Testar conexão"]');
    await other.page.waitForSelector('.preview[data-tone="light"][data-shape="round"]');
    await other.context.close();
  });

  /** O PC grava no disco antes de responder. Até lá, o que ele ainda diz é de antes do último toque. */
  it('com o PC lento, toques seguidos não fazem o painel voltar atrás', { skip: !CAN_FREEZE }, async () => {
    await openEditor();
    await until(() => saved().theme === 'custom', 'o tema no PC');
    await page.evaluate(() => {
      const { documentElement: root } = document;
      window.seen = [];
      new MutationObserver(() => {
        const color = root.style.getPropertyValue('--custom');
        if (color !== window.seen.at(-1)) window.seen.push(color);
      }).observe(root, { attributes: true });
    });
    pc.freeze();
    for (const name of ['Uva', 'Menta', 'Vinho']) await page.tap(swatch(name));
    pc.unfreeze();
    await until(() => saved().customTheme.color === '#451527', 'o PC guardar a última');
    await page.waitForTimeout(300);
    assert.deepEqual(await page.evaluate(() => window.seen), ['#2c1548', '#c9e8d2', '#451527']);
  });

  it('uma cor de fora da lista também vale', async () => {
    await openEditor();
    await page.fill('.sheet input[type="color"]', '#123456');
    await until(() => saved().customTheme?.color === '#123456', 'a cor no PC');
    assert.equal(await page.locator('.swatch.custom[data-chosen]').count(), 1);
  });

  it('uma foto vira o fundo em pé, reduzida e sem os dados da câmera, em todos os celulares', async () => {
    const other = await openPhone(browser, pc);
    await pair(other.page, pc);
    await openEditor();
    await page.tap(shape('Quadrado'));
    await choosePhoto(addCameraData(await draw(page, 3000, 1500, ['#204060', '#406080']), 'Rua do Teste, 123'));
    await page.waitForSelector('.photo-button:has-text("Trocar a foto")');
    await wears('custom photo square', phone, other);
    await until(async () => await hasPhoto(page) && await hasPhoto(other.page), 'a foto chegar aos dois');

    const { photo, color } = saved().customTheme;
    const kept = fs.readFileSync(photoFile());
    assert.equal(kept.toString('latin1', 8, 12), 'WEBP');
    assert.doesNotMatch(kept.toString('latin1'), /Exif|Rua do Teste/i);
    assert.match(color, /^#[0-9a-f]{6}$/);
    const size = await other.page.evaluate(async (id) => {
      const image = new Image();
      image.src = `/api/images/${id}`;
      await image.decode();
      return [image.naturalWidth, image.naturalHeight];
    }, photo);
    assert.deepEqual(size, [1200, 2400]);
    assert.match(await other.page.$eval('.deck', (deck) => getComputedStyle(deck, '::before').backgroundImage), new RegExp(photo));
    await other.context.close();
  });

  it('escolher uma cor tira a foto, e dá para voltar a ela', async () => {
    await openEditor();
    const back = page.locator('.sheet button:has-text("Voltar à foto")');
    assert.ok(await back.isHidden());
    await choosePhoto(await draw(page, 300, 600, ['#802020']));
    await wears('custom photo rounded', phone);
    await page.tap(swatch('Menta'));
    await wears('custom light rounded', phone);
    await until(() => !fs.existsSync(photoFile()), 'a foto sair do disco');
    assert.equal(await hasPhoto(page), false);

    await back.tap();
    await wears('custom photo rounded', phone);
    await until(() => fs.existsSync(photoFile()), 'a foto voltar ao disco');
    await until(() => hasPhoto(page), 'a foto voltar à tela');
    assert.ok(await back.isHidden());
  });

  it('diz quando a foto não abre ou não chega, e o tema fica como estava', async () => {
    await openEditor();
    await choosePhoto(Buffer.from('isto não é uma foto'));
    await page.waitForSelector('.sheet .error:has-text("Não deu para abrir essa foto.")');

    await page.route('**/api/photo', (route) => route.abort());
    const photo = await draw(page, 300, 600, ['#802020']);
    await choosePhoto(photo);
    await page.waitForSelector('.sheet .error:has-text("A foto não chegou ao PC.")');
    assert.equal(await lookOf(page), 'custom dark rounded');

    // Com o campo vazio, o navegador avisa até se ela escolher a mesma foto.
    assert.equal(await page.inputValue('.photo-button input'), '');
    await page.unroute('**/api/photo');
    await choosePhoto(photo);
    await wears('custom photo rounded', phone);
    assert.equal(await page.textContent('.sheet .error'), '');
  });

  /** Escolher uma foto tira o painel da frente, e o Android pode derrubar a conexão. */
  it('se a conexão cair enquanto a pessoa escolhe, a foto espera ela voltar', async () => {
    await openEditor();
    await until(() => saved().theme === 'custom', 'o tema no PC');
    const photo = await draw(page, 300, 600, ['#802020']);
    await pc.stopServer();
    await page.waitForSelector('.deck[data-light="off"]', { state: 'attached' });
    await choosePhoto(photo);
    await page.waitForSelector('.photo-button[data-busy]:has-text("Enviando ao PC")');
    await pc.startServer();
    await wears('custom photo rounded', phone);
    await until(() => fs.existsSync(photoFile()), 'a foto no PC');
  });

  it('uma foto que não carregou é pedida de novo quando a conexão volta', async () => {
    await openEditor();
    await choosePhoto(await draw(page, 300, 600, ['#802020']));
    await until(() => hasPhoto(page), 'a foto');
    await page.route('**/api/images/*', (route) => route.abort());
    await page.clock.install();
    await page.reload();
    await lights(page, 'on');
    await page.clock.runFor(60_000); // o painel desiste de insistir
    assert.equal(await hasPhoto(page), false);

    await page.unroute('**/api/images/*');
    await page.clock.resume();
    await pc.stopServer();
    await lights(page, 'off');
    await pc.startServer();
    await until(() => hasPhoto(page), 'a foto de novo');
  });

  it('se o PC perder o tema, o celular esquece a foto antiga e dá para montar outro', async () => {
    await openEditor();
    await choosePhoto(await draw(page, 300, 600, ['#802020']));
    await until(() => saved().customTheme?.photo, 'a foto no PC');
    await pc.restart((folder) => {
      const { theme, customTheme, ...panel } = saved();
      fs.writeFileSync(path.join(folder, 'panel.json'), JSON.stringify(panel));
      fs.rmSync(path.join(folder, 'theme-photo'));
    });
    await until(async () => await page.getAttribute('html', 'data-theme') === 'black', 'o Preto', 15_000);
    await page.tap('.sheet [aria-label="Voltar"]');
    await page.tap('.theme:has(input[value="custom"])');
    await until(() => saved().theme === 'custom', 'o PC aceitar');
    assert.equal(saved().customTheme.photo, undefined);
  });

  it('a tela do PIN para de pedir a foto, e ela volta na hora com o PIN', async () => {
    await openEditor();
    await choosePhoto(await draw(page, 300, 600, ['#802020']));
    await until(() => hasPhoto(page), 'a foto');
    await pc.command('revoke', 'revoked');
    await page.waitForSelector('.pin');
    // Abre já com o tema. Se o navegador não tem mais a foto guardada, o PC a recusa a quem não tem a chave.
    let refusals = 0;
    await page.route('**/api/images/*', (route) => {
      refusals++;
      return route.abort(); // um 401 inventado faria o Chrome esquecer que o certificado foi aceito
    });
    await page.reload();
    await page.waitForSelector('.pin');
    assert.equal(await page.getAttribute('html', 'data-theme'), 'black');
    await page.waitForTimeout(1200);
    assert.equal(refusals, 1);
    await page.unroute('**/api/images/*');
    await pair(page, pc);
    await until(() => hasPhoto(page), 'a foto', 2000);
  });

  it('o nome da tecla se lê sobre qualquer fundo', async () => {
    const wear = (settings) => page.evaluate(async (custom) => (await import('/theme.js')).theme.set('custom', custom), settings);
    for (const color of ['#000000', '#0b3a41', '#e5383b', '#808080', '#f6cdd8']) {
      await wear({ color, shape: 'rounded' });
      await assertKeysReadable(page, 'custom', `fundo ${color}`);
    }
    for (const colors of [['#ffffff'], ['#ffffff', '#101010', '#ffd000', '#00b0ff']]) {
      const photo = await sendPhoto(page, await draw(page, 900, 900, colors));
      await wear({ color: '#202020', shape: 'rounded', photo });
      await until(() => hasPhoto(page), 'a foto');
      await assertKeysReadable(page, 'custom', `foto ${colors}`);
    }
  });

  it('os textos das folhas e do painel se leem com qualquer cor de fundo', async () => {
    const levels = ['00', '40', '80', 'c0', 'ff'];
    const grounds = levels.flatMap((r) => levels.flatMap((g) => levels.map((b) => `#${r}${g}${b}`)));
    const { ground, text, ratio } = (await measureGrounds(page, grounds)).reduce((worst, one) => (one.ratio < worst.ratio ? one : worst));
    assert.ok(ratio >= MIN_CONTRAST, `${text} com o fundo ${ground}: contraste ${ratio.toFixed(1)}`);
  });

  it('nas teclas redondas, o nome cabe no círculo', async () => {
    await page.evaluate(async () => (await import('/theme.js')).theme.set('custom', { color: '#0b3a41', shape: 'round' }));
    for (const width of [320, 360, 412, 800]) {
      await page.setViewportSize({ width, height: 860 });
      const excess = await page.evaluate(async () => {
        const { Key } = await import('/key.js');
        const grid = document.querySelector('.grid');
        const keys = ['Abrir o Chrome', 'Silenciar captura de jogo', 'Transmissão ao vivo', 'WWWWWWWWWWWWWWWW', 'Modo YouTube']
          .map((name) => new Key({ name, icon: 'mic', color: '#1db954' }, () => {}).element);
        grid.append(...keys);
        await document.fonts.ready;
        const distances = keys.flatMap((key) => {
          const box = key.getBoundingClientRect();
          const name = key.querySelector('.name');
          const clip = name.getBoundingClientRect();
          const range = document.createRange();
          range.selectNodeContents(name);
          return [...range.getClientRects()].filter(({ top }) => top < clip.bottom - 2).flatMap(({ left, right, bottom }) =>
            [Math.max(left, clip.left), Math.min(right, clip.right)].map((x) =>
              Math.hypot(x - box.left - box.width / 2, Math.min(bottom, clip.bottom) - box.top - box.height / 2) - box.width / 2));
        });
        for (const key of keys) key.remove();
        return Math.max(...distances);
      });
      assert.ok(excess <= 0, `com ${width} px de largura, um nome passa ${excess.toFixed(1)} px do círculo`);
    }
  });
});

/** Um JPEG em xadrez, com estas cores. */
const draw = async (page, width, height, colors) => Buffer.from(await page.evaluate(([w, h, paints]) => {
  const canvas = Object.assign(document.createElement('canvas'), { width: w, height: h });
  const context = canvas.getContext('2d');
  const size = 60;
  for (let x = 0; x < w; x += size) {
    for (let y = 0; y < h; y += size) {
      context.fillStyle = paints[(x / size + 3 * (y / size)) % paints.length];
      context.fillRect(x, y, size, size);
    }
  }
  return canvas.toDataURL('image/jpeg').split(',')[1];
}, [width, height, colors]), 'base64');

/** Deixa a foto como sai da câmera: guardada deitada, com a orientação e um texto nos dados. */
function addCameraData(jpeg, text) {
  const note = Buffer.from(`${text}\0`);
  const tiff = Buffer.alloc(38);
  tiff.write('II*\0', 'latin1');
  tiff.writeUInt32LE(8, 4);
  tiff.writeUInt16LE(2, 8); // dois campos: a descrição (0x010E) e a orientação (0x0112), girada um quarto de volta
  for (const [at, tag, type, count, value] of [[10, 0x010E, 2, note.length, tiff.length], [22, 0x0112, 3, 1, 6]]) {
    tiff.writeUInt16LE(tag, at);
    tiff.writeUInt16LE(type, at + 2);
    tiff.writeUInt32LE(count, at + 4);
    tiff.writeUInt32LE(value, at + 8);
  }
  const data = Buffer.concat([Buffer.from('Exif\0\0', 'latin1'), tiff, note]);
  const head = Buffer.from([0xFF, 0xE1, (data.length + 2) >> 8, (data.length + 2) & 0xFF]);
  return Buffer.concat([jpeg.subarray(0, 2), head, data, jpeg.subarray(2)]);
}

/** Manda uma foto ao PC sem passar pela tela. Devolve o identificador dela. */
const sendPhoto = (page, photo) => page.evaluate(async (base64) => {
  const response = await fetch('/api/photo', { method: 'POST', body: Uint8Array.from(atob(base64), (char) => char.charCodeAt(0)) });
  return (await response.json()).id;
}, photo.toString('base64'));
