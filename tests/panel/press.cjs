// Faz o papel do celular sem navegador: toca em uma tecla e mostra a resposta do PC e quanto ela demorou.
// Uso: node press.cjs <endereço> <pin> <arquivo para guardar a chave> <nome da tecla>
const fs = require('node:fs');

process.env.NODE_TLS_REJECT_UNAUTHORIZED = '0'; // o certificado é do próprio PC
process.removeAllListeners('warning');

async function main() {
  const [url, pin, keyFile, name] = process.argv.slice(2);
  if (!fs.existsSync(keyFile)) {
    const answer = await fetch(`${url}/api/pair`, {
      method: 'POST',
      headers: { 'content-type': 'application/json', origin: url },
      body: JSON.stringify({ pin, device: 'Celular do teste' }),
    });
    if (!answer.ok) throw new Error(`O PC recusou o PIN: ${answer.status}`);
    fs.writeFileSync(keyFile, answer.headers.get('set-cookie').split(';')[0]);
  }
  const socket = new WebSocket(`${url.replace('https', 'wss')}/ws`, { headers: { cookie: fs.readFileSync(keyFile, 'utf8'), origin: url } });
  const next = (type) => new Promise((resolve, reject) => {
    socket.addEventListener('close', ({ code }) => reject(new Error(`A conexão fechou: ${code}`)));
    socket.addEventListener('message', ({ data }) => {
      const message = JSON.parse(data);
      if (message.type === type) resolve(message);
    });
  });
  const { pages } = await next('layout');
  const button = pages.flatMap((page) => page.buttons).find((candidate) => candidate.name === name);
  if (!button) throw new Error(`Não há tecla "${name}".`);
  const result = next('result');
  const start = performance.now();
  socket.send(JSON.stringify({ type: 'press', button: button.id, seq: 1 }));
  const { ok, message } = await result;
  console.log(JSON.stringify({ ok, message, ms: Math.round(performance.now() - start) }));
}

main().then(() => process.exit(0), (error) => {
  console.error(error.message);
  process.exit(1);
});
