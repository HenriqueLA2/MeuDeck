// Mede se os textos do painel se leem.
const assert = require('node:assert/strict');

const COLORS = ['#e5383b', '#f26b21', '#f5b301', '#1db954', '#12a594', '#1c9cf0', '#2f6bff', '#7048e8', '#d6409f', '#48515e', '#e8eaed'];
const STATES = [{}, { active: true }, { active: false }, { open: true }, { open: false }];
/** O do Preto, no pior caso. Nenhum tema pode ser mais difícil de ler que ele. */
const MIN_CONTRAST = 3.8;

/** Confere se o nome da tecla se lê no tema, com qualquer cor e em qualquer estado. */
async function assertKeysReadable(page, theme, description = theme) {
  await page.setViewportSize({ width: 1400, height: 760 });
  const ratios = await measureKeys(page, theme);
  const worst = Math.min(...ratios);
  const at = ratios.indexOf(worst);
  const where = `${COLORS[at % COLORS.length]} ${JSON.stringify(STATES[Math.floor(at / COLORS.length)])}`;
  assert.ok(worst >= MIN_CONTRAST, `${description}: contraste ${worst.toFixed(1)} em ${where}`);
}

/**
 * Uma tecla de cada cor em cada estado, no tema pedido. Compara a cor do nome com os pontos da tela que ficam atrás dele,
 * porque a luz da tecla não é uma cor só. Devolve o contraste de cada uma, sem contar os 10% piores pontos.
 */
async function measureKeys(page, themeId) {
  await page.evaluate(async ([id, colors, states]) => {
    const [{ Key }, { theme }] = await Promise.all([import('/key.js'), import('/theme.js')]);
    document.querySelector('#sample')?.remove();
    const stage = Object.assign(document.createElement('div'), { id: 'sample', className: 'stage' });
    stage.dataset.light = 'on';
    theme.dress(stage, id);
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
  }, [themeId, COLORS, STATES]);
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

/**
 * O contraste dos textos das folhas e do painel com vários fundos do Personalizado, só pelas cores do tema.
 * @returns {Promise<{ ground: string, text: string, ratio: number }[]>}
 */
const measureGrounds = (page, grounds) => page.evaluate(async (colors) => {
  const { theme } = await import('/theme.js');
  const pen = Object.assign(document.createElement('canvas'), { width: 1, height: 1 }).getContext('2d', { willReadFrequently: true });
  const linear = (value) => (value / 255 <= .04045 ? value / 255 / 12.92 : ((value / 255 + .055) / 1.055) ** 2.4);
  const luminanceOf = (color) => {
    pen.fillStyle = color;
    pen.fillRect(0, 0, 1, 1);
    const [r, g, b] = pen.getImageData(0, 0, 1, 1).data;
    return .2126 * linear(r) + .7152 * linear(g) + .0722 * linear(b);
  };
  const probe = document.createElement('i');
  const solve = (parent, name) => {
    parent.append(probe);
    probe.style.color = `var(${name})`;
    return getComputedStyle(probe).color;
  };
  const pairs = [
    [document.body, '--text', '--page'], [document.body, '--muted', '--page'], [document.body, '--link', '--page'],
    [document.body, '--error', '--page'], [document.body, '--red', '--page'], [document.body, '--raised-text', '--raised'],
    [document.body, '--on-accent', '--accent'], [document.body, '--text', '--field'],
    [document.querySelector('.deck'), '--text', '--custom'], [document.querySelector('.deck'), '--muted', '--custom'],
  ];
  const results = [];
  for (const ground of colors) {
    theme.set('custom', { color: ground, shape: 'rounded' });
    for (const [parent, ink, paper] of pairs) {
      const [dark, light] = [ink, paper].map((name) => luminanceOf(solve(parent, name))).sort((a, b) => a - b);
      results.push({ ground, text: `${ink} sobre ${paper}`, ratio: (light + .05) / (dark + .05) });
    }
  }
  probe.remove();
  return results;
}, grounds);

module.exports = { MIN_CONTRAST, assertKeysReadable, measureGrounds };
