// Pareia um navegador com um MeuDeck já aberto e usa os botões. Uso: node smoke.cjs <pin> [endereço]
const assert = require('node:assert/strict');
const { TEST_KEY, launch, openPhone, pair } = require('./phone.cjs');

const PLAY_KEY = '.key[aria-label^="Tocar"]';

(async () => {
  const [pin, url = 'https://localhost:8443'] = process.argv.slice(2);
  const browser = await launch();
  try {
    const { page, errors } = await openPhone(browser, { url });
    await pair(page, { pin });
    await page.tap(TEST_KEY);
    await page.waitForSelector('.key[data-result="ok"]');
    console.log('ok  o botão de teste responde');

    await controlSpotify(page);
    assert.deepEqual(errors, []);
  } finally {
    await browser.close();
  }
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});

/** Conta com dois players de mentira abertos: Spotify.exe e, tocando por último, Navegador.exe. */
async function controlSpotify(page) {
  const song = (number) => page.waitForFunction(
    (title) => document.querySelector('.status strong')?.textContent === title, `Spotify, música ${number}`);
  const icon = (name) => page.waitForSelector(`${PLAY_KEY} [data-icon="${name}"]`);

  await song(1);
  await icon('pause');
  await page.waitForSelector(`${PLAY_KEY}[data-image]`);
  const size = await page.$eval(PLAY_KEY, async (key) => {
    const image = new Image();
    image.src = key.style.getPropertyValue('--image').slice(5, -2);
    await image.decode();
    return `${image.naturalWidth}x${image.naturalHeight}`;
  });
  assert.equal(size, '234x234');
  console.log('ok  a capa chega sem a moldura do Spotify');

  await page.tap('.key[aria-label="Próxima"]');
  await song(2);
  await page.tap(PLAY_KEY);
  await icon('play');
  await page.tap(PLAY_KEY);
  await icon('pause');
  await page.tap('.key[aria-label="Anterior"]');
  await song(1);
  console.log('ok  próxima, pausar, tocar e anterior funcionam');
}
