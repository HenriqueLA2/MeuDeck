/** Sem toque por este tempo, o cenário escurece. */
const REST_AFTER = 5 * 60_000;

/**
 * O painel passa o dia aceso, e um desenho claro parado por horas pode marcar uma tela OLED. Depois de um tempo sem toque,
 * só as teclas continuam acesas. Qualquer toque traz o cenário de volta, sem deixar de valer na tecla.
 */
export function letRest(element) {
  let timer = null;
  const wake = () => {
    clearTimeout(timer);
    element.removeAttribute('data-resting');
    timer = setTimeout(() => element.toggleAttribute('data-resting', true), REST_AFTER);
  };
  addEventListener('pointerdown', wake);
  document.addEventListener('visibilitychange', wake);
  wake();
}
