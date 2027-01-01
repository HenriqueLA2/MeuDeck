// Desenha os cenários dos temas do painel. Tudo aqui é desenho próprio, feito por código, sem arte de ninguém.
// Uso: node tools/draw-themes.cjs (precisa do Playwright, como os testes do painel)
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('playwright');

const OUT = path.join(__dirname, '../src/MeuDeck.Core/wwwroot/themes');
const { cos, sin, hypot, PI } = Math;
const round = (value) => Math.round(value * 10) / 10;

/** Sorteio que sai sempre igual, para o desenho não mudar a cada vez. */
function dice(seed) {
  const next = () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 2 ** 32;
  };
  const between = (a, b) => a + (b - a) * next();
  return { next, between, pick: (items) => items[Math.floor(next() * items.length)], bell: (spread) => (next() + next() + next() - 1.5) * spread };
}

// ---------- Pôr do sol: praia, hotéis e palmeiras, em vetor ----------

function palm({ x, y, height, lean, size, seed, color }) {
  const { between } = dice(seed);
  const [tx, ty] = [x + lean, y - height];
  const trunk = `<path d="M${round(x - 5 * size)} ${y}Q${round(x + lean * .15)} ${round(y - height * .55)} ${round(tx - 2 * size)} ${ty}h${round(4 * size)}`
    + `Q${round(x + lean * .15 + 7 * size)} ${round(y - height * .5)} ${round(x + 6 * size)} ${y}Z" fill="${color}"/>`;
  let ribs = '';
  let leaflets = '';
  for (const degrees of [-178, -155, -128, -100, -74, -46, -20, 4, 28, 160, 184]) {
    const angle = ((degrees + between(-6, 6)) * PI) / 180;
    const length = size * between(62, 80);
    const droop = .42 + .25 * Math.abs(cos(angle));
    const [cx, cy] = [tx + cos(angle) * length * .55, ty + sin(angle) * length * .55 - length * .16];
    const [ex, ey] = [tx + cos(angle) * length, ty + sin(angle) * length * .8 + droop * length * .55];
    ribs += `M${round(tx)} ${round(ty)}Q${round(cx)} ${round(cy)} ${round(ex)} ${round(ey)}`;
    for (let i = 3; i < 20; i++) {
      const t = i / 19;
      const [px, py] = [tx, ty].map((from, axis) => (1 - t) ** 2 * from + 2 * (1 - t) * t * [cx, cy][axis] + t * t * [ex, ey][axis]);
      const [gx, gy] = [2 * (1 - t) * (cx - tx) + 2 * t * (ex - cx), 2 * (1 - t) * (cy - ty) + 2 * t * (ey - cy)];
      const g = hypot(gx, gy) || 1;
      const leaf = length * .3 * sin(PI * Math.min(1, t * .82 + .12)) * (1 - .25 * t);
      for (const side of [-1, 1]) {
        const dx = (-gy / g) * side * leaf * .62 + (gx / g) * leaf * .62;
        const dy = (gx / g) * side * leaf * .5 + (gy / g) * leaf * .5 + leaf * .42;
        leaflets += `M${round(px)} ${round(py)}l${round(dx)} ${round(dy)}`;
      }
    }
  }
  const stroke = (d, width) => `<path d="${d}" stroke="${color}" stroke-width="${round(width * size)}" fill="none" stroke-linecap="round"/>`;
  return trunk + stroke(ribs, 2.2) + stroke(leaflets, 1.7);
}

function hotel({ x, width, height, base, color, seed }) {
  const { next, between } = dice(seed);
  let shape = `<path d="M${x} ${base}v${-height}h${width * .3}v-14h${width * .14}v-16h${width * .12}v16h${width * .14}v14h${width * .3}v${height}Z" fill="${color}"/>`;
  for (let row = 0; row < Math.floor(height / 12) - 1; row++) {
    for (let column = 0; column < Math.floor(width / 9); column++) {
      if (next() < .42) shape += `<path d="M${x + 4 + column * 9} ${base - height + 7 + row * 12}h4v5h-4z" fill="#ffd98a" opacity="${round(between(.45, .95))}"/>`;
    }
  }
  return shape;
}

function drawSunset() {
  const [width, height, horizon] = [400, 860, 652];
  const { between } = dice(5);
  const clouds = [[90, 330, 150, 7, '#ff6fa3', .35], [300, 372, 170, 8, '#ff8f8a', .4], [60, 430, 140, 9, '#ffa27e', .45],
    [330, 470, 150, 9, '#ffc08a', .5], [150, 512, 190, 7, '#ffd29a', .5], [360, 548, 130, 6, '#ffe0a8', .55]]
    .map(([x, y, rx, ry, color, opacity]) => `<ellipse cx="${x}" cy="${y}" rx="${rx}" ry="${ry}" fill="${color}" opacity="${opacity}"/>`).join('');
  let glints = '';
  for (let i = 0; i < 68; i++) {
    const spread = 14 + i * 1.5;
    const w = between(8, 34);
    glints += `<rect x="${round(205 + between(-spread, spread) - w / 2)}" y="${horizon + 6 + i * 3}" width="${round(w)}" height="2" rx="1" opacity="${round(Math.max(.1, .8 - i * .011))}"/>`;
  }
  const hotels = [[0, 46, 58, '#5a1a63'], [50, 34, 84, '#4c1559'], [90, 40, 44, '#651d68'], [286, 38, 52, '#651d68'], [328, 30, 96, '#4c1559'], [362, 44, 66, '#5a1a63']]
    .map(([x, w, h, color], i) => hotel({ x, width: w, height: h, base: horizon, color, seed: i + 1 })).join('');
  const stops = (list) => list.map(([offset, color, opacity = 1]) => `<stop offset="${offset}" stop-color="${color}" stop-opacity="${opacity}"/>`).join('');
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${width} ${height}"><defs>`
    + `<linearGradient id="sky" x2="0" y2="1">${stops([[0, '#170b3b'], [.28, '#3b1466'], [.58, '#8d1f7f'], [.79, '#e03a86'], [.93, '#ff7560'], [1, '#ffb066']])}</linearGradient>`
    + `<linearGradient id="sea" x2="0" y2="1">${stops([[0, '#e0487f'], [.35, '#7d1f74'], [1, '#1c0d3f']])}</linearGradient>`
    + `<radialGradient id="glow">${stops([[0, '#fff0b8'], [.42, '#ffd27a'], [.7, '#ff8a5c', .55], [1, '#ff6a7a', 0]])}</radialGradient></defs>`
    + `<rect width="${width}" height="${horizon + 1}" fill="url(#sky)"/>${clouds}<circle cx="205" cy="612" r="190" fill="url(#glow)" opacity=".75"/>`
    + `<circle cx="205" cy="612" r="62" fill="#ffe6a0"/>${hotels}<rect y="${horizon}" width="${width}" height="${height - horizon}" fill="url(#sea)"/><g fill="#ffd08a">${glints}</g>`
    + palm({ x: 18, y: 870, height: 330, lean: 40, size: 1.25, seed: 7, color: '#1a0a33' })
    + palm({ x: 392, y: 870, height: 250, lean: -34, size: 1.05, seed: 11, color: '#1a0a33' })
    + palm({ x: 70, y: 870, height: 190, lean: -22, size: .8, seed: 13, color: '#210d3d' })
    + '</svg>';
}

// ---------- Fogueira: uma espada fincada em cinzas, com fundo transparente ----------

// O monte de cinzas tem a altura da barra do painel: o texto dela fica sobre o escuro, e não sobre o fogo.

function drawBonfire() {
  const random = dice(12);
  const tongue = (x, w, h, sway, fill, opacity) => `<path d="M${round(x - w / 2)} 516C${round(x - w * .78)} ${round(516 - h * .34)} ${round(x - w * .05 + sway * .4)} ${round(516 - h * .5)} `
    + `${round(x + sway)} ${round(516 - h)}C${round(x + w * .16 + sway * .9)} ${round(516 - h * .62)} ${round(x + w * .82)} ${round(516 - h * .36)} ${round(x + w / 2)} 516Z" fill="url(#${fill})" opacity="${round(opacity)}"/>`;
  /** Uma camada de línguas de fogo, mais altas no meio. */
  const layer = (count, spread, [w1, w2], [h1, h2], fill, opacity) => Array.from({ length: count }, (_, i) => {
    const side = ((i + .5) / count) * 2 - 1;
    return tongue(180 + side * spread + random.between(-6, 6), random.between(w1, w2), random.between(h1, h2) * (1 - .62 * Math.abs(side) ** 1.4),
      random.between(-16, 16), fill, opacity * random.between(.8, 1));
  }).join('');
  const fire = [layer(11, 66, [34, 56], [120, 190], 'outer', .85), layer(9, 46, [22, 38], [70, 128], 'middle', .95), layer(6, 26, [14, 24], [38, 74], 'core', .95)];
  const embers = Array.from({ length: 80 }, () => {
    const y = random.between(8, 470);
    return `<circle cx="${round(180 + random.bell(70 + (500 - y) * .3))}" cy="${round(y)}" r="${round(random.between(.6, 2))}" fill="${random.pick(['#ffb35a', '#ff8a3a', '#ffd28a'])}" opacity="${round(random.between(.3, 1) * (.3 + y / 700))}"/>`;
  }).join('');
  const bones = [[112, 512, 30, -7, 4], [224, 506, 28, 8, 4], [146, 528, 40, 4, 5], [206, 532, -24, -10, 3.5], [90, 534, 22, 6, 3.5], [248, 530, 24, -5, 4]]
    .map(([x, y, dx, dy, w]) => `<path d="M${x} ${y}l${dx} ${dy}" stroke="#5f5648" stroke-width="${w}" stroke-linecap="round" opacity=".75"/>`).join('');
  const gradient = (id, list) => `<linearGradient id="${id}" x1="0" y1="1" x2="0" y2="0">${list.map(([o, c, a = 1]) => `<stop offset="${o}" stop-color="${c}" stop-opacity="${a}"/>`).join('')}</linearGradient>`;
  return `<svg xmlns="http://www.w3.org/2000/svg" width="360" height="586" viewBox="0 0 360 586"><defs>`
    + gradient('outer', [[0, '#ffb04a'], [.3, '#ff6f1c'], [.68, '#d23c0a', .75], [1, '#8f1c04', 0]])
    + gradient('middle', [[0, '#fff0b0'], [.35, '#ffc04a'], [.72, '#ff8420', .8], [1, '#ff6a1a', 0]])
    + gradient('core', [[0, '#fffbe6'], [.5, '#ffe28a', .95], [1, '#ffc04a', 0]])
    + gradient('blade', [[0, '#ffd28a'], [.5, '#c79a63'], [1, '#8f8271']])
    + '<filter id="far" x="-.5" y="-.5" width="2" height="2"><feGaussianBlur stdDeviation="3.2"/></filter>'
    + '<filter id="near" x="-.5" y="-.5" width="2" height="2"><feGaussianBlur stdDeviation="1.1"/></filter></defs>'
    + `<g filter="url(#far)">${fire[0]}</g>`
    + '<path d="M175.4 354h9.2L183.4 512h-6.8Z" fill="url(#blade)"/><path d="M179.5 360h1V506h-1Z" fill="#3b2a1a" opacity=".7"/>'
    + '<path d="M152 351Q166 343 180 346Q194 343 208 351L205 359Q192 353 180 355Q168 353 155 359Z" fill="#a08c70"/>'
    + '<rect x="176.8" y="302" width="6.4" height="45" rx="2" fill="#6e5f4c"/><path d="M176.8 311h6.4M176.8 320h6.4M176.8 329h6.4M176.8 338h6.4" stroke="#2c241b" stroke-width="1.6"/>'
    + '<circle cx="180" cy="297" r="6.4" fill="#a08c70"/><circle cx="180" cy="297" r="2.4" fill="#4b3d2d"/>'
    + `<g filter="url(#near)">${fire[1]}${fire[2]}</g><path d="M30 586Q100 519 146 514Q180 506 216 514Q264 521 332 586Z" fill="#14100c"/>${bones}${embers}</svg>`;
}

// ---------- O que é feito de pontos: desenhado dentro do navegador ----------

/** Recebe um contexto de canvas e a função de sorteio. Cada uma devolve só os pontos. */
const PIXELS = {
  /** Pedra das teclas da Fogueira: grão fino, manchas largas e algumas rachaduras, para pôr por cima da luz. */
  stone: { width: 120, height: 120, type: 'image/webp', quality: .5, draw(context, { between, next, pick }) {
    const size = 120;
    const image = context.createImageData(size, size);
    const coarse = Array.from({ length: 100 }, () => between(-1, 1));
    const smooth = (x, y) => {
      const [gx, gy] = [(x / size) * 10, (y / size) * 10];
      const [x0, y0] = [Math.floor(gx), Math.floor(gy)];
      const ease = (t) => t * t * (3 - 2 * t);
      const [fx, fy] = [ease(gx - x0), ease(gy - y0)];
      const at = (i, j) => coarse[(i % 10) + (j % 10) * 10];
      return (at(x0, y0) * (1 - fx) + at(x0 + 1, y0) * fx) * (1 - fy) + (at(x0, y0 + 1) * (1 - fx) + at(x0 + 1, y0 + 1) * fx) * fy;
    };
    const put = (x, y, light, alpha) => image.data.set([...(light ? [255, 238, 208] : [0, 0, 0]), alpha], ((x % size) + (y % size) * size) * 4);
    for (let y = 0; y < size; y++) {
      for (let x = 0; x < size; x++) {
        const value = (next() + next() - 1) * 22 + smooth(x, y) * 13;
        put(x, y, value > 0, value > 0 ? Math.min(30, value * 1.1) : Math.min(58, -value * 1.8));
      }
    }
    for (let i = 0; i < 5; i++) {
      let [x, y] = [Math.floor(between(0, size)), Math.floor(between(0, size))];
      const side = pick([-1, 1]);
      for (let j = between(18, 46); j > 0; j--) {
        put(x, y, false, 92);
        put(x + 1, y, true, 26);
        y++;
        if (next() < .38) x = (x + side + size) % size;
      }
    }
    context.putImageData(image, 0, 0);
  } },
  /** Grão das teclas dos Blocos. */
  grain: { width: 16, height: 16, type: 'image/png', draw(context, { pick }) {
    for (let y = 0; y < 16; y++) {
      for (let x = 0; x < 16; x++) {
        const value = pick([-.12, -.07, 0, 0, 0, 0, .05, .09]);
        context.fillStyle = value > 0 ? `rgb(255 255 255 / ${value})` : `rgb(0 0 0 / ${-value})`;
        context.fillRect(x, y, 1, 1);
      }
    }
  } },
  /** Grama e terra. Repete para os lados. */
  ground: { width: 96, height: 40, type: 'image/png', draw(context, { pick }) {
    const grass = ['#68a83e', '#5c9834', '#76b84a', '#548e30'];
    const dirt = ['#6d4e37', '#604430', '#7a583c', '#543b28', '#664832'];
    for (let x = 0; x < 96; x++) {
      const edge = pick([3, 4, 4, 5, 6]);
      for (let y = 0; y < 40; y++) {
        context.fillStyle = pick(y < edge ? grass : dirt);
        context.fillRect(x, y, 1, 1);
      }
    }
  } },
  clouds: { width: 96, height: 150, type: 'image/png', draw(context) {
    const cloud = (center, top, widths) => widths.forEach((width, i) => {
      context.fillStyle = i < widths.length - 1 ? '#f6faff' : '#d6e4fa';
      context.fillRect(center - width / 2, top + i * 3, width, 3);
    });
    cloud(22, 14, [10, 22, 30, 26]);
    cloud(72, 46, [14, 26, 34, 30]);
    cloud(30, 88, [12, 20, 28, 22]);
    cloud(76, 122, [10, 18, 24]);
  } },
};

(async () => {
  fs.mkdirSync(OUT, { recursive: true });
  fs.writeFileSync(path.join(OUT, 'sunset.svg'), drawSunset());
  const browser = await chromium.launch();
  const page = await browser.newPage();
  const save = (name, type, url) => fs.writeFileSync(path.join(OUT, `${name}.${type.split('/')[1]}`), Buffer.from(url.split(',')[1], 'base64'));
  const scale = 2.4;
  save('bonfire', 'image/webp', await page.evaluate(async ([svg, k]) => {
    const image = new Image();
    image.src = `data:image/svg+xml,${encodeURIComponent(svg)}`;
    await image.decode();
    const canvas = Object.assign(document.createElement('canvas'), { width: image.width * k, height: image.height * k });
    canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
    return canvas.toDataURL('image/webp', .82);
  }, [drawBonfire(), scale]));
  for (const [name, { width, height, type, quality, draw }] of Object.entries(PIXELS)) {
    save(name, type, await page.evaluate(`(() => {
      ${dice}
      const canvas = Object.assign(document.createElement('canvas'), { width: ${width}, height: ${height} });
      ({ ${draw} }).draw(canvas.getContext('2d'), dice(${name.length * 7}));
      return canvas.toDataURL('${type}', ${quality ?? 1});
    })()`));
  }
  await browser.close();
  for (const file of fs.readdirSync(OUT)) console.log(file, fs.statSync(path.join(OUT, file)).size);
})();
