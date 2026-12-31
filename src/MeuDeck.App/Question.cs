namespace MeuDeck.App;

/// <summary>Uma pergunta antes de algo que a pessoa pode ter pedido sem querer.</summary>
internal static class Question
{
    /// <param name="action">O que o botão faz, em uma palavra. O outro botão é sempre Cancelar.</param>
    public static bool Confirm(IWin32Window owner, string title, string text, string action)
    {
        var confirm = new TaskDialogButton(action);
        var page = new TaskDialogPage
        {
            AllowCancel = true,
            Buttons = { confirm, TaskDialogButton.Cancel },
            Caption = "MeuDeck",
            DefaultButton = TaskDialogButton.Cancel,
            Heading = title,
            SizeToContent = true,
            Text = text,
        };
        return TaskDialog.ShowDialog(owner, page) == confirm;
    }
}
