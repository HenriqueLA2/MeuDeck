// Pareia um navegador com um MeuDeck já aberto e usa os botões.
// Uso: node smoke.cjs <pin> <endereço> <senha do OBS>
const assert = require('node:assert/strict');
const { spawn } = require('node:child_process');
const path = require('node:path');
const { ObsClient } = require('./obs-client.cjs');
const { Finger, TEST_KEY, arrive, launch, openPhone, pair, until } = require('./phone.cjs');

const PLAY_KEY = '.key[aria-label^="Tocar"]';

(async () => {
  const [pin, url, obsPassword] = process.argv.slice(2);
  const browser = await launch();
  try {
    const { page, errors } = await openPhone(browser, { url });
    await pair(page, { pin });
    await page.tap('.notice [aria-label="Agora não"]'); // fica por cima das últimas teclas
    await page.tap(TEST_KEY);
    await page.waitForSelector('.key[data-result="ok"]');
    console.log('ok  o botão de teste responde');

    await controlSpotify(page);
    const obs = await ObsClient.connect(obsPassword);
    try {
      await controlObs(page, obs);
      await controlLive(page, obs);
      await controlSounds(page, obs);
    } finally {
      obs.close(); // aberta, ela não deixaria o teste terminar depois de uma falha
    }
    await editDeck(page);
    await chooseTheme(page);
    assert.deepEqual(errors, []);
  } finally {
    await browser.close();
  }
})().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});

async function chooseTheme(page) {
  const photo = await page.screenshot();
  await page.tap('[aria-label="Ajustes"]');
  await page.tap('.row:has-text("Tema")');
  await page.tap('.theme:has-text("Fogueira")');
  await page.waitForSelector('.deck[data-theme="bonfire"]', { state: 'attached' });
  console.log('ok  o tema escolhido no celular muda o painel na hora');

  await page.tap('.theme:has-text("Personalizado")');
  await page.tap('.shape:has-text("Redondo")');
  await page.setInputFiles('.photo-button input', { name: 'foto.png', mimeType: 'image/png', buffer: photo });
  await page.waitForSelector('.photo-button:has-text("Trocar a foto")');
  await page.waitForSelector('.deck[data-tone="photo"][data-shape="round"]', { state: 'attached' });
  await page.waitForFunction(() => document.documentElement.style.getPropertyValue('--photo').startsWith('url('));
  await page.tap('.sheet [aria-label="Voltar"]');
  await page.tap('.sheet [aria-label="Voltar"]');
  await page.waitForSelector('.row:has-text("Tema"):has-text("Personalizado")');
  await page.tap('.sheet [aria-label="Fechar"]');
  console.log('ok  a pessoa monta o próprio tema, com uma foto do celular');
}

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
async function controlObs(page, obs) {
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

  await obs.request('SetCurrentSceneTransition', { transitionName: 'Fade' });
  await obs.request('SetCurrentSceneTransitionDuration', { transitionDuration: 4000 });
  const start = Date.now();
  await page.tap('.key[aria-label="Início"]');
  await highlighted('Início');
  assert.ok(Date.now() - start < 3000, 'o destaque não pode esperar a transição de 4 segundos terminar');
  await obs.request('SetCurrentSceneTransitionDuration', { transitionDuration: 300 });
  console.log(`ok  o destaque acompanha o começo de uma transição longa (${Date.now() - start} ms)`);

  await obs.request('SetSceneName', { sceneName: 'Câmera', newSceneName: 'Câmera 2' });
  await page.waitForSelector('.key[aria-label="Câmera 2"]');
  await obs.request('CreateScene', { sceneName: 'Extra' });
  await page.waitForSelector('.key[aria-label="Extra"]');
  assert.equal(await page.locator('.key[aria-pressed]').count(), 5);
  console.log('ok  cena renomeada e cena nova chegam ao painel');

  await obs.request('RemoveScene', { sceneName: 'Extra' });
  await page.waitForSelector('.key[aria-label="Extra"]', { state: 'detached' });
  assert.equal(await page.locator('.key[aria-pressed]').count(), 4);
  console.log('ok  cena apagada no OBS sai do painel');

  await obs.request('CreateSceneCollection', { sceneCollectionName: 'Outra' });
  const { scenes: [{ sceneName: onlyHere }] } = await obs.request('GetSceneList');
  await highlighted(onlyHere);
  await page.waitForTimeout(4000); // tempo de sobra para o MeuDeck tirar as outras, se errasse
  assert.equal(await page.locator('.key[aria-label="Jogo"][data-idle]').count(), 1);
  await obs.request('SetCurrentSceneCollection', { sceneCollectionName: 'Teste' });
  await highlighted(await onAir());
  await page.waitForTimeout(4000);
  assert.equal(await page.locator('.key[aria-pressed]').count(), 4);
  assert.equal(await page.locator(`.key[aria-label="${onlyHere}"][data-idle]`).count(), 1);
  console.log('ok  trocar de coleção de cenas não tira nenhuma tecla');
}

/** Live, gravação e microfone. A live vai para um servidor deste próprio PC, que joga tudo fora. */
async function controlLive(page, obs) {
  const site = spawn(process.execPath, [path.join(__dirname, 'rtmp-sink.cjs')], { stdio: 'ignore' });
  const key = (name, state = '') => `.key[aria-label^="${name}"]${state}`;
  const tapTwice = async (name) => {
    await page.tap(key(name));
    await page.waitForSelector(key(name, '[data-armed]'));
    await page.waitForTimeout(500);
    await page.tap(key(name));
  };
  try {
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('text=Editar o painel');
    for (const label of ['Começar ou encerrar a live', 'Começar ou encerrar a gravação', 'Silenciar Mic/Aux']) {
      await page.tap('.grid .add');
      await page.tap(`.offer:has-text("${label}")`);
      await page.tap('text=Criar tecla');
      await page.waitForSelector('.sheet', { state: 'detached' });
    }
    await page.tap('text=Concluir');

    await page.tap(key('Microfone'));
    await page.waitForSelector(key('Microfone', '[data-open="false"]'));
    assert.equal((await obs.request('GetInputMute', { inputName: 'Mic/Aux' })).inputMuted, true);
    await obs.request('SetInputMute', { inputName: 'Mic/Aux', inputMuted: false });
    await page.waitForSelector(key('Microfone', '[data-open="true"]'));
    console.log('ok  a tecla do microfone silencia no OBS e acompanha o que muda lá');

    await page.tap(key('Gravar'));
    await page.waitForSelector(key('Gravar', '[aria-pressed="true"]'));
    assert.equal((await obs.request('GetRecordStatus')).outputActive, true);
    await tapTwice('Live');
    await page.waitForSelector(key('Live', '[aria-pressed="true"]'));
    assert.equal((await obs.request('GetStreamStatus')).outputActive, true);
    await until(async () => /^0:0[1-9]$/.test(await page.textContent('.sign[data-kind="live"]')), 'o tempo da live andar na barra');
    console.log('ok  a live e a gravação começam no OBS, com o tempo no celular');

    await tapTwice('Gravar');
    await tapTwice('Live');
    for (const name of ['Gravar', 'Live']) await page.waitForSelector(key(name, '[aria-pressed="false"]:not([data-busy])'), { timeout: 60000 });
    assert.deepEqual(
      [(await obs.request('GetStreamStatus')).outputActive, (await obs.request('GetRecordStatus')).outputActive], [false, false]);
    console.log('ok  as duas encerram só com o segundo toque');
  } finally {
    site.kill();
  }
}

/** Fontes que o OBS aceita silenciar mesmo sem som nenhum. Só com as de verdade dá para saber o que ele responde. */
async function controlSounds(page, obs) {
  const sources = { 'Captura de jogo': 'game_capture', 'Captura de janela': 'window_capture', Alertas: 'browser_source', Webcam: 'dshow_input' };
  const { currentProgramSceneName: sceneName } = await obs.request('GetCurrentProgramScene');
  const isMuted = async (inputName) => (await obs.request('GetInputMute', { inputName })).inputMuted;
  const set = (inputName, inputSettings) => obs.request('SetInputSettings', { inputName, inputSettings });
  const key = (name, state = '') => `.key[aria-label^="${name}"]${state}`;
  const offer = (name) => `.offer:has-text("Silenciar ${name}")`;
  const openListWith = (name) => until(async () => {
    await page.tap('.grid .add');
    await page.waitForSelector('.offer');
    if (await page.locator(offer(name)).count()) return true;
    await page.tap('.sheet [aria-label="Fechar"]');
    return false;
  }, `a lista oferecer "${name}"`);
  const create = async (name) => {
    await page.tap(offer(name));
    await page.tap('text=Criar tecla');
    await page.waitForSelector('.sheet', { state: 'detached' });
  };

  for (const [inputName, inputKind] of Object.entries(sources)) await obs.request('CreateInput', { sceneName, inputName, inputKind });
  for (const name of Object.keys(sources)) assert.equal(await isMuted(name), false, `o OBS aceita silenciar "${name}"`);
  await page.tap('[aria-label="Ajustes"]');
  await page.tap('text=Editar o painel');
  await openListWith('Webcam');
  for (const name of ['Captura de jogo', 'Captura de janela', 'Alertas']) assert.equal(await page.locator(offer(name)).count(), 0, name);
  assert.match(await page.textContent('.hint:has-text("Falta alguma fonte?")'), /Captura de áudio ou Controlar áudio via OBS/);
  await create('Webcam');
  console.log('ok  o que não tem som no OBS não é oferecido, e a lista diz o que marcar lá');

  for (const name of ['Captura de jogo', 'Captura de janela']) await set(name, { capture_audio: true });
  await set('Alertas', { reroute_audio: true });
  for (const name of ['Captura de jogo', 'Alertas', 'Captura de janela']) {
    await openListWith(name);
    if (name !== 'Captura de janela') await page.tap('.sheet [aria-label="Fechar"]');
  }
  await create('Captura de janela');
  await page.tap('text=Concluir');
  await page.tap(key('Captura de janela', '[data-open="true"]'));
  await page.waitForSelector(key('Captura de janela', '[data-open="false"]'));
  assert.equal(await isMuted('Captura de janela'), true);
  await page.waitForSelector('.toast[data-visible]:has-text("Áudio do desktop")');
  await set('Captura de janela', { capture_audio: false });
  await page.tap(key('Captura de janela', '[data-idle]'));
  await page.waitForSelector('.toast[data-visible][data-kind="error"]:has-text("marque Captura de áudio")');
  console.log('ok  marcada a opção no OBS, a tecla aparece e silencia; desmarcada, ela apaga e explica');

  await page.tap(key('Webcam'));
  await page.waitForSelector('.toast[data-visible]:has-text("não manda som para o OBS")');
  console.log('ok  uma webcam sem microfone é percebida');
  for (const inputName of Object.keys(sources)) await obs.request('RemoveInput', { inputName });
}

/** Organiza o painel como uma pessoa faria, com o dedo. O resultado é conferido no arquivo, no PC. */
async function editDeck(page) {
  const finger = await Finger.on(page);
  const editing = (name) => `.key[aria-label="Editar ${name}"]`;
  await finger.press('.key[aria-label="Jogo"]');
  await page.waitForSelector('.deck[data-editing][data-dragging]');
  await finger.moveTo(editing('Início'));
  await finger.release();

  await page.tap('[aria-label="Nova página"]');
  await page.fill('.sheet input', 'Transmissão');
  await page.tap('text=Criar página');
  await arrive(page, 'Transmissão');
  await page.tap('.grid[aria-label="Transmissão"] .add');
  await page.tap('text=Trazer teclas de outra página');
  for (const name of ['Jogo', 'Início']) await page.tap(`.offer:has-text("${name}") input`);
  await page.tap('text=Trazer 2 teclas');
  await page.tap(editing('Jogo'));
  await page.fill('.workbench input', 'Partida');
  await page.tap('.swatch input[aria-label="Vermelho"]');
  await page.tap('text=Salvar');
  await finger.drag(editing('Partida'), '.trash');
  await page.tap('text=Desfazer');
  await page.waitForSelector(editing('Partida'));
  await page.tap('text=Concluir');
  await page.waitForSelector('.key[aria-label="Partida"]');
  console.log('ok  o painel é organizado pelo celular, com o dedo');
}
