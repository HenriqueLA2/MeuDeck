const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { after, afterEach, before, beforeEach, describe, it } = require('node:test');
const { Finger, TEST_KEY, Pc, arrive, launch, lights, openPhone, pair, until } = require('./phone.cjs');

const key = (name) => `.key[aria-label="${name}"]`;
const editing = (name) => key(`Editar ${name}`);
const tab = (name) => `.tab[data-page]:has-text("${name}")`;
/** Um painel com várias páginas, com uma tecla em cada. */
const pagesNamed = (names) => ({
  version: 5,
  pages: names.map((name, i) => ({ id: `p${i}`, name, buttons: [{ id: `k${i}`, name: `Tecla ${i}`, icon: 'signal', color: '#2f6bff', action: { type: 'test' } }] })),
});

describe('edição do painel no celular', { concurrency: false }, () => {
  let browser, pc, phone, page, finger;

  before(async () => { browser = await launch(); });
  after(() => browser.close());

  beforeEach(async () => {
    pc = await Pc.start();
    phone = await openPhone(browser, pc);
    page = phone.page;
    finger = await Finger.on(page);
    await pair(page, pc);
  });

  afterEach(async () => {
    await phone.context.close();
    await pc.exit();
    assert.deepEqual(phone.errors, [], 'erros de JavaScript no painel');
  });

  /** O que está gravado no PC: o nome das teclas de cada página. */
  const saved = () => JSON.parse(fs.readFileSync(path.join(pc.folder, 'panel.json'), 'utf8')).pages;
  const savedNames = () => saved().map((one) => one.buttons.map((button) => button.name).join(', '));
  const shownNames = () => page.$$eval('.grid', (grids) =>
    grids.map((grid) => [...grid.querySelectorAll('.cap .name')].map((name) => name.textContent).join(', ')));
  /** O painel e o PC precisam concordar: o celular já mostra o resultado antes de o PC responder. */
  const settled = (...names) => until(async () => {
    const expected = JSON.stringify(names);
    return JSON.stringify(await shownNames()) === expected && JSON.stringify(savedNames()) === expected;
  }, `as páginas ficarem ${JSON.stringify(names)}`);

  async function startEditing() {
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('text=Editar o painel');
    await page.waitForSelector('.deck[data-editing]');
  }

  async function createPage(name) {
    await page.tap('[aria-label="Nova página"]');
    await page.fill('.sheet input', name);
    await page.tap('text=Criar página');
    await isAt(name);
  }

  const isAt = (name) => arrive(page, name);

  async function createKey(name) {
    await page.tap('[aria-label="Nova tecla"]');
    await page.tap('.offer:has-text("Mostrar um aviso de teste")');
    await page.fill('.workbench input', name);
    await page.tap('text=Criar tecla');
    await page.waitForSelector(editing(name));
  }

  /** Quantas vezes a tecla agiu no PC depois de ser segurada por este tempo. */
  async function hold(target, time) {
    const before = pc.count('notification');
    await finger.press(target);
    await page.waitForTimeout(time);
    await finger.release();
    await page.waitForTimeout(300);
    return pc.count('notification') - before;
  }

  it('faz a tecla agir uma vez em um toque demorado, com ou sem o clique do navegador', async () => {
    await page.tap('.notice [aria-label="Agora não"]');
    for (const time of [60, 420, 540]) assert.equal(await hold(TEST_KEY, time), 1, `${time} ms`);
    // O Android não manda o clique depois de um toque demorado.
    await page.evaluate(() => addEventListener('click', (event) => event.stopImmediatePropagation(), { capture: true }));
    assert.equal(await hold(TEST_KEY, 420), 1, 'sem o clique');
  });

  it('com a trava, segurar uma tecla não abre a edição e ela age ao soltar', async () => {
    await page.tap('.notice [aria-label="Agora não"]');
    await page.tap('[aria-label="Ajustes"]');
    await page.tap('.toggle:has-text("Segurar para editar") input');
    await page.tap('.sheet [aria-label="Fechar"]');
    assert.equal(await hold(TEST_KEY, 1200), 1);
    await finger.press([200, 700]);
    await page.waitForTimeout(800);
    await finger.release();
    assert.equal(await page.locator('.deck[data-editing]').count(), 0);

    await page.reload();
    await lights(page, 'on');
    assert.equal(await hold(TEST_KEY, 1200), 1, 'o celular lembra da escolha');
    await startEditing(); // pelos Ajustes, continua dando
  });

  it('oferece a trava a quem abriu a edição segurando e saiu sem mudar nada', async () => {
    await page.tap('.notice [aria-label="Agora não"]');
    assert.equal(await hold(TEST_KEY, 800), 0, 'a tecla não age quando a edição abre');
    await page.tap('.button.done');
    await page.waitForSelector('.toast[data-visible]:has-text("Segurar uma tecla abre a edição.")');
    await page.tap('.toast button:text-is("Desligar")');
    assert.equal(await hold(TEST_KEY, 800), 1);

    await page.evaluate(() => localStorage.setItem('hold-to-edit', 'true'));
    await finger.press(TEST_KEY);
    await page.waitForSelector('.deck[data-dragging]');
    await finger.moveTo(editing('Anterior'));
    await finger.release();
    await settled('Testar conexão, Anterior, Tocar, Próxima');
    await page.waitForTimeout(4000); // o aviso anterior já saiu
    await page.tap('.button.done');
    await page.waitForTimeout(200);
    assert.equal(await page.isVisible('.toast[data-visible]'), false, 'quem mudou algo queria a edição');
  });

  it('abre a edição ao segurar um lugar vazio, sem criar nada ao soltar', async () => {
    await page.tap('.notice [aria-label="Agora não"]');
    const { x, y, width } = await page.locator('span.slot').first().boundingBox();
    await finger.press([x + width / 2, y + width / 2]);
    await page.waitForSelector('.deck[data-editing]');
    await finger.release();
    await page.waitForTimeout(300);
    assert.equal(await page.locator('.sheet').count(), 0, 'soltar o dedo não vale como um toque no "+"');
    await createKey('Nova');
    await settled('Anterior, Tocar, Próxima, Testar conexão, Nova');
  });

  it('põe cada tecla nova no fim da página, uma depois da outra', async () => {
    await startEditing();
    for (const name of ['Primeira', 'Segunda', 'Terceira']) await createKey(name);
    await settled('Anterior, Tocar, Próxima, Testar conexão, Primeira, Segunda, Terceira');

    // Só olhar as opções de outra tecla também não pode mudar o lugar da próxima.
    await page.tap(editing('Primeira'));
    await page.tap('.sheet [aria-label="Fechar"]');
    await createKey('Quarta');
    await settled('Anterior, Tocar, Próxima, Testar conexão, Primeira, Segunda, Terceira, Quarta');
  });

  it('cria uma tecla escolhendo a ação, o nome, o ícone e a cor', async () => {
    await pc.command('apps-choose', 'apps');
    await startEditing();
    await page.tap('[aria-label="Nova tecla"]');
    await page.tap('.offer:has-text("Editor de vídeo")');
    assert.equal(await page.inputValue('.workbench input'), 'Editor de vídeo');
    await page.fill('.workbench input', 'Montagem');
    await page.tap('.choice:has-text("Ícone")');
    await page.fill('.search input', 'RECORTE edicao');
    assert.equal(await page.locator('.cell:visible').count(), 1, 'a busca ignora acentos e maiúsculas');
    await page.tap('.cell[aria-label="Tesoura"]');
    await page.tap('.swatch input[aria-label="Rosa"]');
    await page.tap('text=Criar tecla');
    await page.waitForSelector(editing('Montagem'));
    await page.tap('text=Concluir');

    await page.tap(key('Montagem'));
    assert.equal(await pc.waitFor('app-opened'), 'editor.exe');
    const created = saved()[0].buttons.at(-1);
    assert.deepEqual([created.name, created.icon, created.color, created.action.type], ['Montagem', 'scissors', '#d6409f', 'app']);
  });

  it('muda uma tecla e, ao trocar a ação, acompanha só o que a pessoa não escolheu', async () => {
    await pc.command('apps-choose', 'apps');
    await startEditing();
    await page.tap(editing('Próxima'));
    await page.fill('.workbench input', 'Meu atalho');
    await page.tap('text=O que ela faz');
    await page.tap('.offer:has-text("Navegador")');
    assert.equal(await page.inputValue('.workbench input'), 'Meu atalho');
    await page.waitForSelector('.preview .icon img');
    await page.tap('.choice:has-text("Ícone")');
    await page.waitForSelector('.cell[aria-label="Ícone do próprio aplicativo"][aria-pressed="true"]');
    await page.fill('.search input', 'foguete');
    assert.deepEqual(await page.$$eval('.cell', (cells) => cells.filter((cell) => cell.checkVisibility()).map((cell) => cell.ariaLabel)), ['Foguete']);
    await page.tap('[aria-label="Voltar"]');
    await page.tap('text=Salvar');
    await page.waitForSelector(`${editing('Meu atalho')} .icon img`);
    await settled('Anterior, Tocar, Meu atalho, Navegador, Bate-papo, Editor de vídeo, Testar conexão');

    await page.tap('text=Concluir');
    await page.tap(key('Meu atalho'));
    assert.equal(await pc.waitFor('app-opened'), 'navegador.exe');
    await page.reload();
    await lights(page, 'on');
    await page.waitForSelector(`${key('Meu atalho')}[data-open="true"]`);
  });

  it('muda o nome de uma cena mesmo com o OBS fechado', async () => {
    await pc.command('obs-open', 'obs');
    await page.waitForSelector(key('Jogo'));
    await pc.command('obs-close', 'obs');
    await page.waitForFunction(() => document.querySelectorAll('.key[aria-pressed]').length === 0);
    await startEditing();
    await page.tap(editing('Jogo'));
    await page.waitForSelector('text=Cenas do OBS: Jogo');
    await page.fill('.workbench input', 'Partida');
    await page.tap('text=O que ela faz');
    await page.waitForSelector('text=Abra o OBS no PC para escolher uma cena.');
    await page.tap('[aria-label="Voltar"]');
    await page.tap('text=Salvar');
    await page.waitForSelector(editing('Partida'));
    const { action } = saved()[0].buttons.find((button) => button.name === 'Partida');
    assert.deepEqual([action.type, action.scene], ['obsScene', 'Jogo']);
  });

  it('avisa que a capa esconde a aparência e oferece a tecla sem ela', async () => {
    await pc.command('spotify-open', 'spotify');
    await page.waitForSelector('.key[data-image]');
    await startEditing();
    assert.equal(await page.locator('.key[data-image]').count(), 0, 'na edição, a tecla mostra a aparência cadastrada');
    await page.tap(editing('Tocar'));
    await page.waitForSelector('text=a tecla mostra a capa e o nome');
    await page.tap('text=O que ela faz');
    await page.tap('.offer:has-text("sem a capa")');
    await page.fill('.workbench input', 'Som');
    await page.tap('text=Salvar');
    await page.waitForSelector(editing('Som'));
    await page.tap('text=Concluir');
    await page.waitForSelector(`${key('Som')} [data-icon="pause"]`);
    assert.equal(await page.locator('.key[data-image]').count(), 0);
  });

  it('segurar uma tecla abre a edição já com ela na mão, e tocar continua agindo no PC', async () => {
    await page.tap(TEST_KEY);
    await pc.waitFor('notification');
    assert.equal(await page.locator('.deck[data-editing]').count(), 0);

    await finger.press(TEST_KEY);
    await page.waitForSelector('.deck[data-editing][data-dragging]');
    await finger.moveTo(editing('Anterior'));
    await finger.release();
    await settled('Testar conexão, Anterior, Tocar, Próxima');
    await page.tap('text=Concluir');
    await page.waitForSelector(key('Anterior'));
    assert.equal(pc.count('notification'), 1, 'arrastar não aciona a tecla');
  });

  it('arrasta teclas para a frente e para trás, e a ordem fica guardada no PC', async () => {
    await startEditing();
    await finger.drag(editing('Anterior'), editing('Próxima'));
    await settled('Tocar, Próxima, Anterior, Testar conexão');
    await finger.drag(editing('Testar conexão'), editing('Próxima'));
    await settled('Tocar, Testar conexão, Próxima, Anterior');
    await page.waitForSelector('.ghost', { state: 'detached' });

    // Com um mouse, soltar também gera um clique.
    await page.hover(editing('Tocar'));
    await page.mouse.down();
    await page.waitForSelector('.deck[data-dragging]');
    await page.hover(editing('Próxima'), { force: true });
    await page.mouse.up();
    await settled('Testar conexão, Próxima, Tocar, Anterior');
    await page.waitForTimeout(200);
    assert.equal(await page.locator('.sheet').count(), 0, 'soltar uma tecla não é tocar nela');
  });

  it('um toque demorado, sem tirar a tecla do lugar, também abre as opções dela', async () => {
    let requests = 0;
    page.on('websocket', (socket) => socket.on('framesent', ({ payload }) => { if (payload.includes('"catalog"')) requests++; }));
    await page.reload();
    await lights(page, 'on');
    await startEditing();
    const { x, y, width } = await page.locator(editing('Tocar')).boundingBox();
    await finger.lift([x + width / 2, y + width / 2]);
    await finger.moveTo([x + width / 2 + 5, y + width / 2 + 4], { steps: 2 }); // ninguém segura perfeitamente parado
    await finger.release();
    await page.waitForSelector('.workbench');
    await page.waitForTimeout(300);
    assert.equal(requests, 1, 'as opções abrem uma vez só');
    assert.equal(await page.locator('.ghost').count(), 0);
  });

  it('leva uma tecla para outra página pela borda da tela e pela aba', async () => {
    await startEditing();
    await createPage('Música');
    await page.tap(tab('Principal'));
    await isAt('Principal');

    await finger.lift(editing('Próxima'));
    await finger.moveTo([408, 300]);
    await isAt('Música');
    await finger.moveTo([200, 300]);
    await finger.release();
    await settled('Anterior, Tocar, Testar conexão', 'Próxima');

    await page.tap(tab('Principal'));
    await isAt('Principal');
    await finger.lift(editing('Anterior'));
    await finger.moveTo(tab('Música'));
    await isAt('Música');
    await finger.moveTo(editing('Próxima'));
    await finger.release();
    await settled('Tocar, Testar conexão', 'Anterior, Próxima');
  });

  it('exclui soltando na lixeira ou pela folha da tecla, e desfaz', async () => {
    await startEditing();
    await finger.drag(editing('Tocar'), '.trash');
    await settled('Anterior, Próxima, Testar conexão');
    await page.tap('text=Desfazer');
    await settled('Anterior, Tocar, Próxima, Testar conexão');

    await page.tap(editing('Próxima'));
    await page.tap('text=Excluir tecla');
    await settled('Anterior, Tocar, Testar conexão');
    await page.tap('text=Desfazer');
    await settled('Anterior, Tocar, Próxima, Testar conexão');
  });

  it('rola a página sozinha quando a tecla chega perto da borda de baixo', async () => {
    await pc.command('apps-choose', 'apps');
    await pc.command('obs-open', 'obs');
    await page.waitForSelector(key('Câmera'));
    await page.setViewportSize({ width: 330, height: 420 });
    await startEditing();
    const { y, height } = await page.locator('.strip').boundingBox();
    await finger.lift(editing('Anterior'));
    await finger.moveTo([165, y + height - 12]);
    await page.waitForFunction(() => {
      const grid = document.querySelector('.grid');
      return grid.scrollTop > 0 && grid.scrollHeight - grid.clientHeight - grid.scrollTop < 2;
    });
    await finger.release();
    await until(() => savedNames()[0].endsWith('Testar conexão, Anterior'), 'a tecla chegar ao fim');
  });

  it('cria, renomeia, muda de ordem e exclui páginas', async () => {
    assert.equal(await page.isVisible('.tabs'), false, 'com uma página só, não há o que escolher');
    await startEditing();
    await page.tap(`${tab('Principal')}[aria-current]`);
    assert.equal(await page.locator('text=Excluir página').count(), 0, 'a última página não pode sair');
    await page.tap('[aria-label="Fechar"]');

    await createPage('Jogos');
    await page.tap('text=Concluir');
    await page.tap('.grid[aria-label="Jogos"] .add'); // uma página vazia convida a criar, mesmo fora da edição
    await page.tap('text=Trazer teclas de outra página');
    for (const name of ['Próxima', 'Anterior']) await page.tap(`.offer:has-text("${name}") input`);
    await page.tap('text=Trazer 2 teclas');
    await settled('Tocar, Testar conexão', 'Próxima, Anterior');

    await page.tap(tab('Jogos'));
    await page.fill('.sheet input', 'Música');
    await page.selectOption('.sheet select', { label: '1 de 2' });
    await page.tap('text=Salvar');
    await isAt('Música');
    await settled('Próxima, Anterior', 'Tocar, Testar conexão');

    await page.tap(tab('Música'));
    await page.waitForSelector('text=as 2 teclas que estão nela também saem');
    await page.tap('text=Excluir página');
    await settled('Tocar, Testar conexão');
    await page.tap('text=Desfazer');
    await isAt('Música');
    await settled('Próxima, Anterior', 'Tocar, Testar conexão');
  });

  it('troca de página deslizando, sem acionar a tecla em que o dedo começou, e lembra dela', async () => {
    await startEditing();
    await createPage('Jogos');
    await page.tap('text=Concluir');
    await finger.swipe([80, 400], [360, 400]);
    await isAt('Principal');
    await finger.swipe(key('Próxima'), [40, 300]);
    await isAt('Jogos');
    assert.equal(await page.locator('.toast[data-visible]').count(), 0, 'a tecla responderia que o Spotify está fechado');

    await page.reload();
    await lights(page, 'on');
    await isAt('Jogos');
    await page.setViewportSize({ width: 860, height: 412 });
    await isAt('Jogos');
  });

  it('mostra na hora o que outro celular mudou, mas espera se houver uma tecla na mão', async () => {
    const other = await openPhone(browser, pc);
    await pair(other.page, pc);
    await startEditing();
    await finger.lift(editing('Anterior'));

    const otherFinger = await Finger.on(other.page);
    await otherFinger.press(TEST_KEY);
    await other.page.waitForSelector('.deck[data-dragging]');
    await otherFinger.moveTo('.trash');
    await otherFinger.release();
    await until(() => savedNames()[0] === 'Anterior, Tocar, Próxima', 'o outro celular excluir a tecla');
    await page.waitForTimeout(200);
    assert.equal(await page.locator(editing('Testar conexão')).count(), 1);
    await finger.release();
    await settled('Anterior, Tocar, Próxima');
    await other.context.close();
    assert.deepEqual(other.errors, []);
  });

  it('sem conexão, a mudança é recusada e o painel volta a ser como era', async () => {
    await startEditing();
    await pc.stopServer();
    await lights(page, 'off');
    await finger.drag(editing('Anterior'), editing('Próxima'));
    await page.waitForFunction(() => document.querySelector('.toast').textContent === 'Sem conexão com o PC.');
    assert.deepEqual(await shownNames(), ['Anterior, Tocar, Próxima, Testar conexão']);
    await page.tap('text=Concluir');
    await finger.press(TEST_KEY);
    await page.waitForTimeout(800);
    assert.equal(await page.locator('.deck[data-editing]').count(), 0, 'não dá para editar sem o PC');
    await finger.release();
    await pc.startServer();
    await lights(page, 'on', 6000);
  });

  it('tira do painel a cena apagada no OBS e a devolve se a pessoa desfizer', async () => {
    await pc.command('obs-open', 'obs');
    await page.waitForSelector(key('Jogo'));
    await pc.command('obs-delete', 'obs-deleted');
    await page.waitForSelector(key('Jogo'), { state: 'detached' });
    await pc.command('obs-undo', 'obs-undone');
    await page.waitForSelector(`${key('Jogo')}[aria-pressed="true"]`);
    await settled('Anterior, Tocar, Próxima, Início, Jogo, Câmera, Testar conexão');
  });
});

describe('muitas páginas em um celular estreito', () => {
  it('o "+" e a aba atual ficam à vista, e a borda se apaga do lado em que há mais', async () => {
    const [browser, pc] = await Promise.all([launch(), Pc.start({ panel: pagesNamed(['Principal', 'Live', 'Jogos', 'Trabalho', 'Música', 'Casa']) })]);
    try {
      const { page, errors } = await openPhone(browser, pc);
      await page.setViewportSize({ width: 360, height: 640 });
      await pair(page, pc);
      const [see, close] = await Promise.all(['.notice .button', '.notice .command'].map((selector) => page.locator(selector).boundingBox()));
      assert.ok(Math.abs(see.y + see.height / 2 - close.y - close.height / 2) < 2, 'os dois botões do convite ficam na mesma linha');
      await page.tap('.notice [aria-label="Agora não"]');

      const isInside = (selector) => page.$eval(selector, (element) => {
        const { left, right, top, bottom } = element.getBoundingClientRect();
        return left >= 0 && top >= 0 && right <= innerWidth && bottom <= innerHeight;
      });
      const edges = () => page.$eval('.tab-list', (list) => ['--before', '--after'].map((name) => parseFloat(getComputedStyle(list).getPropertyValue(name))));
      await page.tap('[aria-label="Ajustes"]');
      await page.tap('text=Editar o painel');
      assert.ok(await isInside('[aria-label="Nova página"]'));
      assert.deepEqual(await edges(), [0, 40]);

      await page.$eval(tab('Casa'), (element) => element.scrollIntoView());
      await until(async () => (await edges()).join() === '40,0', 'a borda da direita voltar');
      await page.tap(tab('Casa'));
      await arrive(page, 'Casa');
      await page.setViewportSize({ width: 640, height: 360 });
      await page.waitForTimeout(300);
      assert.ok(await isInside('[aria-label="Nova página"]'), 'deitado também');

      await page.setViewportSize({ width: 360, height: 640 });
      await page.tap('.done');
      await page.reload();
      await lights(page, 'on');
      assert.ok(await isInside('.tab[aria-current]'), 'ao abrir, a aba em que a pessoa estava aparece');
      assert.deepEqual(errors, []);
    } finally {
      await browser.close();
      await pc.exit();
    }
  });
});
