import { LIBRARY } from './icon-library.js';

// Desenhos que só os botões do próprio painel usam. Também são do Lucide.
const INTERFACE = {
  'enter-fullscreen': '<path d="M8 3H5a2 2 0 0 0-2 2v3"/><path d="M21 8V5a2 2 0 0 0-2-2h-3"/><path d="M3 16v3a2 2 0 0 0 2 2h3"/><path d="M16 21h3a2 2 0 0 0 2-2v-3"/>',
  'exit-fullscreen': '<path d="M8 3v3a2 2 0 0 1-2 2H3"/><path d="M21 8h-3a2 2 0 0 1-2-2V3"/><path d="M3 16h3a2 2 0 0 1 2 2v3"/><path d="M16 21v-3a2 2 0 0 1 2-2h3"/>',
  'settings': '<path d="M10 5H3"/><path d="M12 19H3"/><path d="M14 3v4"/><path d="M16 17v4"/><path d="M21 12h-9"/><path d="M21 19h-5"/><path d="M21 5h-7"/><path d="M8 10v4"/><path d="M8 12H3"/>',
  'backspace': '<path d="M10 5a2 2 0 0 0-1.344.519l-6.328 5.74a1 1 0 0 0 0 1.481l6.328 5.741A2 2 0 0 0 10 19h10a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2z"/><path d="m12 9 6 6"/><path d="m18 9-6 6"/>',
  'close': '<path d="M18 6 6 18"/><path d="m6 6 12 12"/>',
  'back': '<path d="m12 19-7-7 7-7"/><path d="M19 12H5"/>',
  'forward': '<path d="m9 18 6-6-6-6"/>',
  'help': '<circle cx="12" cy="12" r="10"/><path d="M9.09 9a3 3 0 0 1 5.83 1c0 2-3 3-3 3"/><path d="M12 17h.01"/>',
  'default': '<rect width="18" height="18" x="3" y="3" rx="2"/>',
};

const SHAPES = new Map([
  ...Object.entries(INTERFACE),
  ...LIBRARY.flatMap(([, icons]) => icons.map(([name, , , shape]) => [name, shape])),
]);

/** O nome apenas escolhe um desenho desta lista; ele nunca vira HTML. */
export function icon(name) {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('data-icon', name);
  svg.innerHTML = SHAPES.get(name) ?? SHAPES.get('default');
  return svg;
}
