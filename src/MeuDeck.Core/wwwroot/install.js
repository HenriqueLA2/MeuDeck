/** O que se sabe sobre transformar o painel em app neste celular. */
export const installation = {
  /** O Android confia no certificado do PC? null enquanto não se sabe. */
  trusted: null,
  /** Convite de instalação oferecido pelo Chrome, quando existe. */
  prompt: null,
};

addEventListener('beforeinstallprompt', (event) => {
  event.preventDefault();
  installation.prompt = event;
});

/**
 * O navegador só aceita um service worker quando confia no certificado. Por isso o registro também
 * serve de teste: se for recusado, o painel está no modo rápido, com o aviso do Chrome aceito.
 */
export async function detectTrust() {
  try {
    await navigator.serviceWorker.register('/sw.js');
    installation.trusted = true;
  } catch {
    installation.trusted = false;
  }
}
