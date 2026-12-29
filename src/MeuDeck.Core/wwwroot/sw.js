// Guarda o painel no celular, para ele abrir mesmo com o PC desligado e conectar sozinho depois.
// Só funciona com o certificado instalado: no modo rápido, o navegador recusa service workers.
const CACHE = 'meudeck-{{version}}';
const FILES = '{{files}}'.split(' ');
const NETWORK_LIMIT = 1500;

self.addEventListener('install', (event) => {
  event.waitUntil(caches.open(CACHE).then((cache) => cache.addAll(FILES)).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (event) => {
  event.waitUntil(caches.keys()
    .then((names) => Promise.all(names.filter((name) => name !== CACHE).map((name) => caches.delete(name))))
    .then(() => self.clients.claim()));
});

self.addEventListener('fetch', (event) => {
  const { pathname } = new URL(event.request.url);
  if (event.request.method === 'GET' && FILES.includes(pathname)) event.respondWith(serve(event.request));
});

/** Prefere o PC, para o painel estar sempre atualizado; sem resposta rápida, usa a cópia. */
async function serve(request) {
  try {
    return await fetch(request, { signal: AbortSignal.timeout(NETWORK_LIMIT) });
  } catch {
    return (await caches.match(request, { cacheName: CACHE })) ?? Response.error();
  }
}
