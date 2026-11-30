using System.Security.Cryptography;
using System.Text;

namespace Ricochet.Core.Infrastructure;

/// <summary>Seals a password to this Windows user with DPAPI.</summary>
public static class Secrets
{
    public static string Seal(string plain) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), null, DataProtectionScope.CurrentUser));

    public static string? Open(string? sealedValue)
    {
        if (string.IsNullOrEmpty(sealedValue)) return null;
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(sealedValue), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception error) when (error is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
