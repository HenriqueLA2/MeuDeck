import { deepen, toHex } from './color.js';

/** O lado maior da tela de quase todo celular, para a foto não ficar borrada. */
const MAX_SIDE = 2400;
const MAX_BYTES = 900_000;
const QUALITIES = [.82, .7, .55, .4];
/** As folhas do painel usam o tom da foto como fundo, com texto claro. */
const MAX_LUMINANCE = .035;

/**
 * Prepara uma foto do celular para ser o fundo do painel: reduz, comprime e descobre o tom dela. Redesenhar a imagem
 * também joga fora os dados da câmera, como o lugar onde a foto foi tirada.
 * @returns {{ blob: Blob, color: string }}
 */
export async function preparePhoto(file) {
  const bitmap = await createImageBitmap(file);
  const scale = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height));
  const canvas = draw(bitmap, bitmap.width * scale, bitmap.height * scale);
  const color = deepen(averageOf(draw(canvas, 24, 24)), MAX_LUMINANCE);
  bitmap.close();
  return { blob: await compress(canvas), color };
}

function draw(source, width, height) {
  const canvas = Object.assign(document.createElement('canvas'), { width: Math.max(1, Math.round(width)), height: Math.max(1, Math.round(height)) });
  const context = canvas.getContext('2d', { willReadFrequently: width < 100 });
  context.imageSmoothingQuality = 'high';
  context.drawImage(source, 0, 0, canvas.width, canvas.height);
  return canvas;
}

async function compress(canvas) {
  let blob;
  for (const quality of QUALITIES) {
    blob = await encode(canvas, 'image/webp', quality);
    // Um navegador que não sabe gravar WebP devolve PNG, que ficaria enorme.
    if (blob.type !== 'image/webp') blob = await encode(canvas, 'image/jpeg', quality);
    if (blob.size <= MAX_BYTES) break;
  }
  return blob;
}

const encode = (canvas, type, quality) => new Promise((resolve) => { canvas.toBlob(resolve, type, quality); });

function averageOf(canvas) {
  const { data } = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height);
  const sums = [0, 0, 0];
  for (let i = 0; i < data.length; i += 4) for (const channel of [0, 1, 2]) sums[channel] += data[i + channel];
  return toHex(sums.map((sum) => sum / (data.length / 4)));
}
