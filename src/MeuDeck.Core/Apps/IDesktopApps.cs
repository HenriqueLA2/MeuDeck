namespace MeuDeck.Core.Apps;

public enum AppOpening
{
    Opened,
    BroughtToFront,
    /// <summary>O sistema espera a pessoa confirmar algo no PC, como a permissão de administrador.</summary>
    NeedsConfirmation,
    /// <summary>O aplicativo está aberto, mas o sistema não deixou a janela passar para a frente.</summary>
    StuckBehind,
    NotFound,
    /// <summary>A pessoa recusou a pergunta que apareceu no PC.</summary>
    Cancelled,
    Failed,
}

/// <summary>Os aplicativos do sistema em que o MeuDeck está rodando.</summary>
public interface IDesktopApps
{
    /// <summary>Traz a janela do aplicativo para a frente ou, se ele não tiver uma, o abre.</summary>
    Task<AppOpening> OpenAsync(AllowedApp app, CancellationToken cancellation);

    /// <summary>Identificadores dos aplicativos que têm uma janela aberta.</summary>
    IReadOnlySet<string> FindOpen(IReadOnlyList<AllowedApp> apps);
}
