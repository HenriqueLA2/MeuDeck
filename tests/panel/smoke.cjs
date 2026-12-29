// Pareia um navegador com um MeuDeck já aberto e usa os botões.
// Uso: node smoke.cjs <pin> <endereço> <senha do OBS>
const assert = require('node:assert/strict');
const { ObsClient } = require('./obs-client.cjs');
const { TEST_KEY, launch, openPhone, pair } = require('./phone.cjs');

const PLAY_KEY = '.key[aria-label^="Tocar"]';

(async () => {
  const [pin, url, obsPassword] = process.argv.slice(2);
  const browser = await launch();
  try {
    const { page, errors } = await openPhone(browser, { url });
    await pair(page, { pin });
    await page.tap(TEST_KEY);
    await page.waitForSelector('.key[data-result="ok"]');
    console.log('ok  o botão de teste responde');

    await controlSpotify(page);
    await controlObs(page, obsPassword);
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

/** Conta com um OBS de verdade aberto. O que o painel mostra é conferido dentro do próprio OBS. */
async function controlObs(page, password) {
  const obs = await ObsClient.connect(password);
  const onAir = async () => (await obs.request('GetCurrentProgramScene')).currentProgramSceneName;
  const highlighted = (scene) => page.waitForSelector(`.key[aria-label="${scene}"][aria-pressed="true"]`);

  await highlighted(await onAir());
  const keys = await page.$$eval('.key[aria-pressed]', (all) => all.map((key) => key.getAttribute('aria-label')));
  assert.deepEqual(keys, ['Início', 'Jogo', 'Câmera', 'Intervalo']);
  console.log('ok  as cenas aparecem na ordem do OBS, com a que está no ar destacada');

  for (const scene of ['Câmera', 'Início', 'Intervalo']) {
    await page.tap(`.key[aria-label="${scene}"]`);
    await highlighted(scene);
    assert.equal(await onAir(), scene);
  }
  console.log('ok  tocar no painel troca a cena dentro do OBS');

  await obs.request('SetCurrentProgramScene', { sceneName: 'Jogo' });
  await highlighted('Jogo');
  assert.equal(await page.locator('.key[aria-pressed="true"]').count(), 1);
  console.log('ok  trocar no OBS move o destaque no painel');

  await obs.request('SetSceneName', { sceneName: 'Câmera', newSceneName: 'Câmera 2' });
  await page.waitForSelector('.key[aria-label="Câmera 2"]');
  await obs.request('CreateScene', { sceneName: 'Extra' });
  await page.waitForSelector('.key[aria-label="Extra"]');
  assert.equal(await page.locator('.key[aria-pressed]').count(), 5);
  console.log('ok  cena renomeada e cena nova chegam ao painel');
  obs.close();
}
