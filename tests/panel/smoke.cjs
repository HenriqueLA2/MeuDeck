// Pareia um navegador com um MeuDeck já aberto e aciona o botão de teste. Uso: node smoke.cjs <pin> [endereço]
const { launch, openPhone, pair } = require('./phone.cjs');

(async () => {
  const [pin, url = 'https://localhost:8443'] = process.argv.slice(2);
  const browser = await launch();
  try {
    const { page, errors } = await openPhone(browser, { url });
    await pair(page, { pin });
    await page.tap('.grid .key');
    await page.waitForSelector('.key[data-result="ok"]');
    if (errors.length > 0) throw new Error(errors.join('\n'));
    console.log(`Painel conectado a ${await page.textContent('.status')}.`);
  } finally {
    await browser.close();
  }
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
