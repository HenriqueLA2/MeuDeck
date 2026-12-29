namespace MeuDeck.Core.Security;

/// <summary>Criptografa segredos antes de irem para o disco. No Windows, usa a DPAPI do usuário.</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] data);

    byte[] Unprotect(byte[] data);
}
