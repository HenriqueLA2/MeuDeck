namespace MeuDeck.App;

/// <summary>
/// Abre uma janela de configuração. O menu da bandeja continua funcionando com ela aberta, então um
/// segundo pedido só a traz para a frente.
/// </summary>
internal static class SingleDialog
{
    public static void Show<T>(Func<T> create) where T : Form
    {
        if (Application.OpenForms.OfType<T>().FirstOrDefault() is { } open)
        {
            open.Activate();
            return;
        }
        using var form = create();
        form.ShowDialog();
    }
}
