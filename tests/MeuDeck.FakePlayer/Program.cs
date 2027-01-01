using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media;
using Windows.Storage.Streams;

namespace MeuDeck.FakePlayer;

/// <summary>
/// Player de mentira para o teste no Windows. Ele se registra na mídia do sistema como um app comum
/// e anota os comandos que recebe. O Windows identifica o player pelo nome do .exe, então uma cópia
/// chamada Spotify.exe se passa pelo Spotify. Uso: Nome.exe [arquivo de registro] [--calado]
/// <para>
/// Com "--calado", ele abre como o Spotify de verdade: sem se apresentar ao Windows até a primeira música, que só
/// começa quando a janela recebe o comando de tocar de um teclado.
/// </para>
/// <para>
/// Aberto sem argumentos, como pelo Menu Iniciar, ele os lê de um arquivo com o mesmo nome e final ".args", um por
/// linha. Um atalho com argumentos não serviria: o Windows daria ao player um código sem o nome do programa.
/// </para>
/// </summary>
internal sealed class PlayerForm : Form
{
    private const int AppCommand = 0x0319;
    private const int PlayPause = 14;

    private readonly string _log;
    private readonly bool _isQuiet;
    private SystemMediaTransportControls? _media;
    private int _song = 1;

    private PlayerForm(string log, bool isQuiet)
    {
        (_log, _isQuiet) = (log, isQuiet);
        Text = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
    }

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 0) args = File.ReadAllLines(Path.ChangeExtension(Environment.ProcessPath!, ".args"));
        ApplicationConfiguration.Initialize();
        Application.Run(new PlayerForm(args[0], args.Contains("--calado")));
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_isQuiet) await StartAsync();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == AppCommand && ((message.LParam.ToInt64() >> 16) & 0xFFF) == PlayPause)
        {
            File.AppendAllText(_log, "Teclado" + Environment.NewLine);
            message.Result = 1;
            if (_media is null) _ = StartAsync();
            return;
        }
        base.WndProc(ref message);
    }

    private async Task StartAsync()
    {
        _media = SystemMediaTransportControlsInterop.GetForWindow(Handle);
        _media.IsPlayEnabled = _media.IsPauseEnabled = _media.IsNextEnabled = _media.IsPreviousEnabled = true;
        _media.ButtonPressed += (_, press) => BeginInvoke(() => OnCommand(press.Button));
        _media.IsEnabled = true;
        await ShowSongAsync();
        _media.PlaybackStatus = MediaPlaybackStatus.Playing;
        // O Windows às vezes perde a primeira capa e fica só com o título: aconteceu em 7 de 80 aberturas.
        // Um novo anúncio sempre a recuperou; sem ele, o teste passaria ou falharia por sorte.
        await Task.Delay(1000);
        await ShowSongAsync();
    }

    private async void OnCommand(SystemMediaTransportControlsButton command)
    {
        File.AppendAllText(_log, command + Environment.NewLine);
        switch (command)
        {
            case SystemMediaTransportControlsButton.Play:
                _media!.PlaybackStatus = MediaPlaybackStatus.Playing;
                break;
            case SystemMediaTransportControlsButton.Pause:
                _media!.PlaybackStatus = MediaPlaybackStatus.Paused;
                break;
            case SystemMediaTransportControlsButton.Next:
                _song++;
                await ShowSongAsync();
                break;
            case SystemMediaTransportControlsButton.Previous:
                _song--;
                await ShowSongAsync();
                break;
        }
    }

    private async Task ShowSongAsync()
    {
        var display = _media!.DisplayUpdater;
        display.Type = MediaPlaybackType.Music;
        display.MusicProperties.Title = $"{Text}, música {_song}";
        display.MusicProperties.Artist = "Artista de teste";
        display.Thumbnail = RandomAccessStreamReference.CreateFromStream(await DrawFramedCoverAsync());
        display.Update();
    }

    /// <summary>Imita a imagem do Spotify: a capa menor, encostada no topo, com uma marca embaixo.</summary>
    private async Task<InMemoryRandomAccessStream> DrawFramedCoverAsync()
    {
        using var image = new Bitmap(300, 300);
        using (var canvas = Graphics.FromImage(image))
        {
            canvas.Clear(Color.White);
            var cover = new Rectangle(33, 0, 234, 234);
            using var paint = new LinearGradientBrush(cover, Color.FromArgb(40 * _song, 60, 160), Color.FromArgb(200, 40 * _song, 60), 45f);
            canvas.FillRectangle(paint, cover);
            canvas.FillEllipse(Brushes.Black, 120, 250, 60, 30);
        }
        using var png = new MemoryStream();
        image.Save(png, ImageFormat.Png);

        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.ToArray().AsBuffer());
        stream.Seek(0);
        return stream;
    }
}
