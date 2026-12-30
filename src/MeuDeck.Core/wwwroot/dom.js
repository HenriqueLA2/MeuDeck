/** Cria um elemento. Textos entram sempre como texto, nunca como HTML. */
export function h(tag, props = {}, ...children) {
  const element = document.createElement(tag);
  for (const [name, value] of Object.entries(props)) {
    if (value == null || value === false) continue;
    if (name.startsWith('on')) element.addEventListener(name.slice(2), value);
    else element.setAttribute(name, value === true ? '' : value);
  }
  element.append(...children.flat().filter((child) => child != null && child !== false));
  return element;
}

const IMAGE_RETRIES = [0, 800, 3000, 10000, 30000];

/**
 * Carrega uma imagem do PC, insistindo: o Wi-Fi pode falhar bem na hora.
 * @param isWanted Diz se ela ainda interessa; a música pode ter mudado no meio do caminho.
 */
export async function loadImage(path, isWanted) {
  for (const delay of IMAGE_RETRIES) {
    if (delay) await new Promise((resolve) => setTimeout(resolve, delay));
    if (!isWanted()) return null;
    const image = h('img', { src: path, alt: '' });
    if (await image.decode().then(() => true, () => false)) return isWanted() ? image : null;
  }
  return null;
}

/** Preferências deste aparelho. O navegador pode estar com o armazenamento bloqueado. */
export const storage = {
  get(key, fallback = null) {
    try { return JSON.parse(localStorage.getItem(key)) ?? fallback; } catch { return fallback; }
  },
  set(key, value) {
    try { localStorage.setItem(key, JSON.stringify(value)); } catch { /* vale só até fechar */ }
  },
};

export const vibrate = (pattern) => navigator.vibrate?.(pattern);

/** Vibração de erro, diferente da de um toque comum. */
export const vibrateError = () => vibrate([40, 60, 40]);
