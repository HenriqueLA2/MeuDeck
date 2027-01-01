// Antes de tudo, para o painel não piscar preto ao abrir com um tema claro. O resto fica em theme.js.
try {
  const { documentElement: root } = document;
  root.dataset.theme = JSON.parse(localStorage.getItem('theme')) ?? 'black';
  const custom = JSON.parse(localStorage.getItem('custom-theme'));
  if (custom) {
    root.dataset.tone = custom.tone;
    root.style.setProperty('--custom', custom.color);
  }
} catch { /* sem armazenamento, começa no Preto */ }
