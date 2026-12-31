// As teclas de música e vídeo no Windows de verdade.
// Uso: node media.cjs <endereço> <pin> <arquivo para guardar a chave> <video | abrir>
const assert = require('node:assert/strict');
const { PocketPhone, run } = require('./pocket-phone.cjs');

const RED = '#e5383b';
const titleIs = (title) => ({ live }) => live.nowPlaying?.title === title;

const STEPS = {
  /** Conta com o Spotify de mentira aberto e, no Edge, com uma página que oferece ao Windows só o que o YouTube oferece. */
  async video(phone) {
    await phone.press('Modo');
    await phone.waitFor(titleIs('Vídeo 1'), 'o vídeo do Edge aparecer');
    assert.deepEqual([phone.see('Modo').name, phone.see('Próxima').color, phone.see('Tocar').icon], ['Modo YouTube', RED, 'pause']);
    assert.deepEqual([phone.see('Próxima').available, phone.see('Anterior').available], [true, true]);
    console.log('ok  no modo YouTube, as teclas passam a cuidar do navegador');

    assert.equal((await phone.press('Próxima')).ok, true);
    await phone.waitFor(titleIs('Vídeo 2'), 'o site passar para o vídeo seguinte');
    console.log('ok  próxima leva ao vídeo seguinte, mesmo em um site que não oferece isso ao Windows');

    assert.equal((await phone.press('Anterior')).ok, true);
    await phone.waitFor(({ live }) => live.nowPlaying?.artist === 'voltou ao começo', 'o vídeo voltar ao começo');
    await phone.press('Tocar');
    await phone.waitFor(() => phone.see('Tocar').icon === 'play', 'o vídeo pausar');
    await phone.press('Próxima'); // pausado, ele não pode ficar parado no último segundo
    await phone.waitFor(titleIs('Vídeo 3'), 'o vídeo pausado também passar');
    console.log('ok  anterior volta ao começo, e pausar funciona');

    await phone.press('Modo');
    await phone.waitFor(({ live }) => live.nowPlaying?.title.startsWith('Spotify, '), 'o Spotify voltar');
    assert.deepEqual([phone.see('Modo').name, phone.see('Próxima').color], ['Modo Spotify', undefined]);
    console.log('ok  de volta ao modo Spotify, as teclas cuidam dele');
  },

  /** Conta com o Spotify de mentira fechado, mas no Menu Iniciar. */
  async abrir(phone) {
    assert.deepEqual([phone.see('Tocar').available, phone.see('Tocar').open], [true, false]);
    const { ok, message, ms } = await phone.press('Tocar');
    assert.deepEqual([ok, message], [true, 'Abrindo o Spotify.']);
    await phone.waitFor(titleIs('Spotify, música 1'), 'o Spotify abrir e se apresentar', 30);
    await phone.waitFor(() => phone.see('Tocar').icon === 'pause', 'a música começar');
    console.log(`ok  com o Spotify fechado, tocar abre e dá o play (resposta em ${ms} ms)`);
  },
};

run(async () => {
  const [url, pin, keyFile, step] = process.argv.slice(2);
  await STEPS[step](await PocketPhone.connect(url, pin, keyFile));
});
