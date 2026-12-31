using System.Diagnostics;
using System.Runtime.InteropServices;
using MeuDeck.Core.Media;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.System.Com;

namespace MeuDeck.App.Platform;

/// <summary>Volume de um só programa, no misturador do Windows. O dos outros e o do PC ficam como estão.</summary>
internal static unsafe class AppVolume
{
    /// <param name="app">Código com que o programa se apresenta como player.</param>
    /// <returns>De 0 a 100, ou nulo se ele não está fazendo som.</returns>
    public static int? Read(string app)
    {
        var volume = default(int?);
        Visit(app, session =>
        {
            BOOL isMuted;
            session.GetMasterVolume(out var level);
            session.GetMute(&isMuted);
            volume ??= isMuted ? 0 : (int)Math.Round(level * 100);
        });
        return volume;
    }

    /// <summary>Um navegador pode ter várias sessões de som: muda todas.</summary>
    /// <returns>Falso se o programa não está fazendo som.</returns>
    public static bool Set(string app, int volume)
    {
        var wasFound = false;
        Visit(app, session =>
        {
            session.SetMasterVolume(volume / 100f, null);
            if (volume > 0) session.SetMute(false, null);
            wasFound = true;
        });
        return wasFound;
    }

    /// <summary>Percorre as sessões de som do programa em todos os alto-falantes e fones ligados.</summary>
    private static void Visit(string app, Action<ISimpleAudioVolume> visit)
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        devices.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE.DEVICE_STATE_ACTIVE, out var endpoints);
        endpoints.GetCount(out var total);
        for (var i = 0u; i < total; i++)
        {
            endpoints.Item(i, out var device);
            var wanted = typeof(IAudioSessionManager2).GUID;
            device.Activate(&wanted, CLSCTX.CLSCTX_ALL, null, out var manager);
            var sessions = ((IAudioSessionManager2)manager).GetSessionEnumerator();
            sessions.GetCount(out var count);
            for (var j = 0; j < count; j++)
            {
                sessions.GetSession(j, out var session);
                if (IsFrom(app, (IAudioSessionControl2)session)) visit((ISimpleAudioVolume)session);
                Marshal.ReleaseComObject(session); // isto roda a cada poucos segundos: não espera pela limpeza do .NET
            }
            Marshal.ReleaseComObject(sessions);
            Marshal.ReleaseComObject(manager);
            Marshal.ReleaseComObject(device);
        }
        Marshal.ReleaseComObject(endpoints);
        Marshal.ReleaseComObject(devices);
    }

    private static bool IsFrom(string app, IAudioSessionControl2 session)
    {
        AudioSessionState state;
        session.GetState(&state);
        if (state == AudioSessionState.AudioSessionStateExpired) return false;
        session.GetProcessId(out var id);
        if (id == 0) return false; // os sons do próprio Windows
        try
        {
            using var process = Process.GetProcessById((int)id);
            return MediaSessions.BelongsTo(app, process.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false; // o programa fechou neste instante
        }
    }
}
