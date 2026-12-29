namespace MeuDeck.Core.Security;

/// <summary>
/// Quanto tempo esperar depois de PINs errados seguidos.
/// <para>
/// São 1 milhão de PINs possíveis. Com espera máxima de 15 minutos, um atacante consegue 96
/// tentativas por dia e levaria em média 14 anos para acertar.
/// </para>
/// </summary>
public static class PinLockoutPolicy
{
    /// <summary>Erros permitidos antes da primeira espera, para perdoar erros de digitação.</summary>
    public const int FreeAttempts = 4;

    private static readonly TimeSpan[] Waits =
    [
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
    ];

    public static TimeSpan GetWait(int consecutiveFailures) =>
        consecutiveFailures <= FreeAttempts
            ? TimeSpan.Zero
            : Waits[Math.Min(consecutiveFailures - FreeAttempts, Waits.Length) - 1];
}
