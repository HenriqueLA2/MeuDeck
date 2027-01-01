// Toca em uma tecla e mostra a resposta do PC e quanto ela demorou.
// Uso: node press.cjs <endereço> <pin> <arquivo para guardar a chave> <nome da tecla>
const { PocketPhone, run } = require('./pocket-phone.cjs');

run(async () => {
  const [url, pin, keyFile, name] = process.argv.slice(2);
  const phone = await PocketPhone.connect(url, pin, keyFile);
  console.log(JSON.stringify(await phone.press(name)));
});
