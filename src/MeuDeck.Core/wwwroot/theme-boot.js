// Antes de tudo, para o painel não piscar preto ao abrir com um tema claro. O resto fica em theme.js.
try {
  document.documentElement.dataset.theme = JSON.parse(localStorage.getItem('theme')) ?? 'black';
} catch { /* sem armazenamento, começa no Preto */ }
