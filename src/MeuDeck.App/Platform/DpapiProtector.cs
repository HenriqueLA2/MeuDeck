using System.Security.Cryptography;
using MeuDeck.Core.Security;

namespace MeuDeck.App.Platform;

/// <summary>Criptografa com a conta do Windows: outro usuário ou outro PC não consegue abrir.</summary>
internal sealed class DpapiProtector : ISecretProtector
{
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
}
