const assert = require('node:assert/strict');
const { after, afterEach, before, beforeEach, describe, it } = require('node:test');
const { Pc, launch, openPhone, pair, until } = require('./phone.cjs');

const key = (name) => `.key[aria-label^="${name}"]`;
const button = (id, name, icon, action, color = '#1db954') => ({ id, name, icon, color, action });
const PANEL = {
  version: 5,
  pages: [{ id: 'main', name: 'Principal', buttons: [
    button('play', 'Tocar', 'play', { type: 'spotify', command: 'playPause' }),
    button('next', 'Próxima', 'next', { type: 'spotify', command: 'next' }),
    button('louder', 'Volume +', 'volume-up', { type: 'mediaVolume', louder: true }),
    button('mode', 'Modo', 'music', { type: 'mediaMode' }),
    button('live', 'Live', 'signal', { type: 'obsOutput', output: 'stream' }, '#e8eaed'),
    button('recording', 'Gravar', 'record', { type: 'obsOutput', output: 'recording' }, '#f26b21'),
    button('microphone', 'Microfone', 'mic', { type: 'obsMute', input: 'Mic/Aux' }, '#1c9cf0'),
  ] }],
};

describe('música, live e microfone no celular', { concurrency: false }, () => {
  let browser, pc, phone, page;

  before(async () => { browser = await launch(); });
  after(() => browser.close());

  beforeEach(async () => {
    pc = await Pc.start({ panel: PANEL });
    phone = await openPhone(browser, pc);
    page = phone.page;
    await pair(page, pc);
    await page.tap('.notice [aria-label="Agora não"]');
  });

  afterEach(async () => {
    await phone.context.close();
    await pc.exit();
    assert.deepEqual(phone.errors, [], 'erros de JavaScript no painel');
  });

  const nameOf = (name) => page.textContent(`${key(name)} .name`);
  const colorOf = (name) => page.$eval(key(name), (element) => element.style.getPropertyValue('--color'));
  const toast = () => page.textContent('.toast[data-visible]').catch(() => null);

  async function openObs() {
    await pc.command('obs-open', 'obs');
    await page.waitForSelector(`${key('Live')}[aria-pressed="false"]`);
  }

  it('troca de modo com uma tecla: as outras mudam de cor e passam a cuidar do navegador', async () => {
    await pc.command('spotify-open', 'spotify');
    await pc.command('video-open', 'video');
    await page.waitForSelector(`${key('Modo: Modo Spotify')}`);
    assert.equal(await nameOf('Tocar'), 'Águas de março');
    assert.equal(await colorOf('Próxima'), '#1db954');

    await page.tap(key('Modo'));
    await page.waitForSelector(`${key('Modo: Modo YouTube')} [data-icon="tv-play"]`);
    assert.deepEqual([await colorOf('Próxima'), await colorOf('Volume'), await colorOf('Modo')], ['#e5383b', '#e5383b', '#e5383b']);
    assert.equal(await page.textContent('.status strong'), 'Como afinar um violão');
    await page.tap(key('Próxima'));
    await page.waitForFunction(() => document.querySelector('.status strong')?.textContent === 'Receita de pão caseiro');

    await page.tap(key('Modo'));
    await page.waitForFunction(() => document.querySelector('.status strong')?.textContent === 'Águas de março');
    assert.equal(await colorOf('Próxima'), '#1db954');
  });

  it('mostra o volume na tecla e com o Spotify fechado abre ele já tocando', async () => {
    assert.equal(await page.getAttribute(key('Tocar'), 'data-open'), 'false');
    await page.tap(key('Tocar'));
    await page.waitForSelector(`${key('Tocar: Abrindo o Spotify')}[data-busy]`);
    await page.waitForSelector(`${key('Tocar: Águas de março')} [data-icon="pause"]`);
    assert.equal(await nameOf('Volume'), '60%');
    await page.tap(key('Volume'));
    await page.waitForSelector(key('Volume +: 70%'));
  });

  it('só entra no ar com um segundo toque, e um toque duplo sem querer não vale', async () => {
    await openObs();
    await page.tap(key('Live'));
    await page.waitForSelector(`${key('Live: Toque de novo')}[data-armed]`);
    assert.equal(await toast(), 'Toque de novo para começar a live.');
    await page.tap(key('Live')); // rápido demais para ser de propósito
    await page.waitForTimeout(500);
    assert.equal(await page.getAttribute(key('Live'), 'aria-pressed'), 'false');

    await page.tap(key('Live'));
    await page.waitForSelector(`${key('Live')}[aria-pressed="true"]`);
    // Obedecer a um "Toque de novo" atrasado encerraria a live que acabou de começar.
    await page.waitForSelector('.toast[data-visible]:has-text("Você está no ar.")');
    await until(async () => /^0:0\d$/.test(await nameOf('Live')), 'o tempo aparecer na tecla');
    const [first, sign] = [await nameOf('Live'), await page.textContent('.sign[data-kind="live"]')];
    assert.equal(sign, first);
    await until(async () => await nameOf('Live') !== first && await page.textContent('.sign[data-kind="live"]') !== sign, 'o tempo andar');
  });

  it('desiste do segundo toque depois de um tempo ou se outra tecla for tocada', async () => {
    await openObs();
    await page.tap(key('Live'));
    await page.waitForSelector(`${key('Live')}[data-armed]`);
    await page.tap(key('Microfone'));
    await page.waitForSelector(`${key('Live')}:not([data-armed])`, { timeout: 1500 }); // antes de o tempo dela acabar
    assert.equal(await nameOf('Live'), 'Live');
    assert.equal(await page.isVisible('.toast[data-visible]'), false, 'o pedido de tocar de novo não vale mais');

    await page.tap(key('Live'));
    await page.waitForSelector(`${key('Live')}[data-armed]`);
    await page.waitForSelector(`${key('Live')}:not([data-armed])`, { timeout: 5000 });
    assert.equal(await page.isVisible('.toast[data-visible]'), false);
    await page.tap(key('Live')); // volta a ser o primeiro toque
    await page.waitForSelector(`${key('Live')}[data-armed]`);
    assert.equal(await page.getAttribute(key('Live'), 'aria-pressed'), 'false');
  });

  it('grava com um toque, encerra com dois e avisa se a live não começou', async () => {
    await openObs();
    await page.tap(key('Gravar'));
    await page.waitForSelector(`${key('Gravar')}[aria-pressed="true"]`);
    assert.equal(await page.isVisible('.sign[data-kind="recording"]'), true);
    await page.tap(key('Gravar'));
    await page.waitForSelector(`${key('Gravar')}[data-armed]`);
    await page.waitForTimeout(400);
    await page.tap(key('Gravar'));
    await page.waitForSelector(`${key('Gravar')}[aria-pressed="false"]:not([data-busy])`);
    assert.equal(await page.isVisible('.sign'), false);

    await pc.command('obs-fail', 'obs-failing');
    await page.tap(key('Live'));
    await page.waitForSelector(`${key('Live')}[data-armed]`);
    await page.waitForTimeout(400);
    await page.tap(key('Live'));
    await page.waitForSelector('.toast[data-visible][data-kind="error"]:has-text("O OBS não conseguiu começar a live.")');
    assert.equal(await page.getAttribute(key('Live'), 'aria-pressed'), 'false');

    await pc.command('obs-full-disk', 'obs-full');
    await page.tap(key('Gravar'));
    await page.waitForSelector('.toast[data-visible][data-kind="error"]:has-text("O OBS ainda não começou a gravação.")');
  });

  it('diz que o microfone está mudo e que a live caiu, mesmo que tenha sido no PC', async () => {
    await openObs();
    assert.equal(await page.getAttribute(key('Microfone'), 'data-open'), 'true');
    // O que a luz diz aos olhos, a descrição diz ao leitor de tela.
    assert.equal(await page.getAttribute(key('Microfone'), 'aria-description'), 'ativo');
    assert.equal(await page.getAttribute(key('Live'), 'aria-description'), null);
    await pc.command('obs-mute', 'obs-muted');
    await page.waitForSelector(`${key('Microfone: Microfone (mudo)')}[data-open="false"][aria-description="inativo"] [data-icon="mic-off"]`);
    await page.tap(key('Microfone'));
    await page.waitForSelector(`${key('Microfone')}[data-open="true"] [data-icon="mic"]`);

    await pc.command('obs-live', 'obs-live');
    await page.waitForSelector('.sign[data-kind="live"]:visible');
    await pc.command('obs-drop', 'obs-dropped');
    await page.waitForSelector(`${key('Live: Reconectando')}[aria-pressed="true"]`);
    assert.equal(await page.textContent('.sign[data-kind="live"][data-trouble]'), 'caiu');
    // Sem o PC, ninguém sabe se ainda está no ar.
    await pc.stopServer();
    await page.waitForSelector('.deck[data-light="off"]');
    assert.equal(await page.isVisible('.sign'), false);
  });

  it('só oferece silenciar o que tem som no OBS, e diz o que falta marcar', async () => {
    await openObs();
    const game = '.offer:has-text("Silenciar Captura de jogo")';
    const hint = '.group .hint:has-text("Falta alguma fonte?")';
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('text=Editar o painel');
    await page.tap('.grid .add');
    await page.waitForSelector('.offer:has-text("Silenciar Mic/Aux")');
    assert.equal(await page.locator(game).count(), 0);
    assert.match(await page.textContent(hint), /marque Captura de áudio ou Controlar áudio via OBS\.$/);
    await page.tap('.sheet [aria-label="Fechar"]');

    await pc.command('obs-separate', 'obs-separated');
    await page.tap('.grid .add');
    await page.tap(game);
    await page.waitForSelector('.sheet .hint:has-text("também sai por")');
    await page.tap('text=Criar tecla');
    await page.tap('text=Concluir');
    await page.waitForSelector(`${key('Captura de jogo')}[data-open="true"]`);
    await page.tap(key('Captura de jogo'));
    await page.waitForSelector('.toast[data-visible][data-kind="info"]:has-text("ainda traz o do PC inteiro")');
    await page.waitForTimeout(4500); // um aviso comum já teria saído, e este ainda está sendo lido
    assert.match(await toast(), /ainda traz/);

    await pc.command('obs-join', 'obs-joined');
    await page.waitForSelector(`${key('Captura de jogo')}[data-idle]`);
    await page.tap(key('Captura de jogo'));
    await page.waitForSelector('.toast[data-visible][data-kind="error"]:has-text("marque Captura de áudio")');
  });
});
