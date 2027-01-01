const WHITE = '#ffffff';
const DARK = '#0d0f12';

/** Os três canais, de 0 a 255. O que não é uma cor como "#1db954" vale como preto. */
const channelsOf = (color) => /^#([\da-f]{2})([\da-f]{2})([\da-f]{2})$/i.exec(color)?.slice(1).map((hex) => parseInt(hex, 16)) ?? [0, 0, 0];

export const toHex = (channels) => `#${channels.map((value) => Math.round(value).toString(16).padStart(2, '0')).join('')}`;

/** Quão clara é uma cor, de 0 a 1, para os olhos. */
export function luminanceOf(color) {
  const [r, g, b] = channelsOf(color).map((channel) => {
    const value = channel / 255;
    return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

/** Texto branco ou escuro: o que se ler melhor sobre a cor escolhida para a tecla. */
export const readableInk = (color) => (1.05 / (luminanceOf(color) + 0.05) >= 3.6 ? WHITE : DARK);

/** Dá a cor de uma tecla a um elemento, com a do texto que se lê sobre ela. */
export function tint(color, element) {
  element.style.setProperty('--color', color);
  element.style.setProperty('--ink', readableInk(color));
  return element;
}

/** O mesmo tom, escurecido até chegar a esta luz. */
export const deepen = (color, limit) => blend(color, 0, (luminance) => luminance <= limit);

/** O mesmo tom, clareado até chegar a esta luz. */
export const lighten = (color, limit) => blend(color, 255, (luminance) => luminance >= limit);

function blend(color, target, isEnough) {
  let channels = channelsOf(color);
  while (!isEnough(luminanceOf(toHex(channels)))) channels = channels.map((value) => value + (target - value) * .08);
  return toHex(channels);
}
