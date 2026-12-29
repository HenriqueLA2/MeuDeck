using System.Drawing.Drawing2D;
using QRCoder;

namespace MeuDeck.App;

/// <summary>Desenha o QR code com quadrados inteiros, nítido em qualquer escala de tela.</summary>
internal sealed class QrCodeView : Control
{
    private const int QuietZone = 4;

    private QRCodeData? _code;

    public QrCodeView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(90, 90, 90);
        TabStop = false;
    }

    /// <summary>Mostra o código do endereço ou, sem endereço, a explicação no lugar dele.</summary>
    public void Display(string? url, string placeholder)
    {
        if (AccessibleDescription == url && Text == placeholder) return;
        _code?.Dispose();
        _code = url is null ? null : QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
        AccessibleName = "QR code do painel";
        AccessibleDescription = url;
        Text = placeholder;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_code is null)
        {
            var area = Rectangle.Inflate(ClientRectangle, -LogicalToDeviceUnits(24), -LogicalToDeviceUnits(24));
            TextRenderer.DrawText(e.Graphics, Text, Font, area, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        // A biblioteca já inclui a margem branca de 4 módulos exigida pelo padrão.
        var modules = _code.ModuleMatrix;
        var size = Math.Max(1, Math.Min(ClientSize.Width, ClientSize.Height) / modules.Count);
        var left = (ClientSize.Width - size * modules.Count) / 2;
        var top = (ClientSize.Height - size * modules.Count) / 2;
        e.Graphics.SmoothingMode = SmoothingMode.None;
        for (var row = QuietZone; row < modules.Count - QuietZone; row++)
        {
            for (var column = QuietZone; column < modules.Count - QuietZone; column++)
            {
                if (modules[row][column])
                    e.Graphics.FillRectangle(Brushes.Black, left + column * size, top + row * size, size, size);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _code?.Dispose();
        base.Dispose(disposing);
    }
}
