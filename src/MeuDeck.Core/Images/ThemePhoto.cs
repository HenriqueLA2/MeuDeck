using MeuDeck.Core.Config;
using Microsoft.Extensions.Logging;

namespace MeuDeck.Core.Images;

/// <summary>
/// A foto de fundo do tema Personalizado. O celular já a manda reduzida e sem os dados da câmera; o PC só guarda e
/// devolve os bytes, sem abrir a imagem. No disco, existe uma por vez.
/// </summary>
public sealed class ThemePhoto(string folder, ILogger<ThemePhoto> logger)
{
    /// <summary>Com folga para a pior foto possível, já reduzida pelo celular.</summary>
    public const int MaxBytes = 3 * 1024 * 1024;

    private readonly string _path = Path.Combine(folder, "theme-photo");
    private volatile PanelImage? _kept;
    private volatile PanelImage? _spare;

    /// <summary>A que o tema usa. Se o arquivo estiver em uso, como ao ligar o PC, o próximo pedido tenta de novo.</summary>
    private PanelImage? Kept => _kept ??= Read();

    /// <summary>Nulo se ela não está neste PC.</summary>
    public PanelImage? Find(string id)
    {
        if (_spare is { } spare && spare.Id == id) return spare;
        return Kept is { } kept && kept.Id == id ? kept : null;
    }

    /// <summary>
    /// Recebe uma foto do celular. Ela fica só na memória até um tema a usar: se o celular sumir antes de pedir isso,
    /// nada sobra no disco.
    /// </summary>
    /// <returns>Nulo se não é uma imagem ou se é grande demais, como a de uma cópia mexida por fora.</returns>
    public PanelImage? Receive(byte[] content) =>
        content.Length <= MaxBytes && PanelImage.TryCreate(content) is { } image ? _spare = image : null;

    /// <summary>Guarda no disco a foto que o tema vai usar, no lugar da anterior.</summary>
    /// <returns>Falso se ela não está neste PC.</returns>
    /// <exception cref="IOException">O disco não aceitou.</exception>
    public bool Keep(string id)
    {
        if (Find(id) is not { } image) return false;
        if (image == _kept) return true;
        SafeFile.Write(_path, image.Content);
        (_kept, _spare) = (image, null);
        return true;
    }

    /// <summary>O tema ficou só com a cor: a foto sai do disco. Até o programa fechar, ainda dá para voltar a ela.</summary>
    public void Forget()
    {
        if (Kept is { } kept) (_spare, _kept) = (kept, null);
        try
        {
            File.Delete(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "A foto do tema não pôde ser apagada.");
        }
    }

    private PanelImage? Read()
    {
        try
        {
            return File.Exists(_path) ? PanelImage.TryCreate(File.ReadAllBytes(_path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "A foto do tema não pôde ser lida.");
            return null;
        }
    }
}
