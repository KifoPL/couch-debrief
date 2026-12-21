using System;
using System.Security.Cryptography;
using System.Text;

namespace CouchDebrief.App;

/// <summary>Encrypts the AI key for the current Windows user, so settings.json never holds it in plain text.</summary>
static class ApiKeyProtector
{
    public static string? Protect(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Key storage is Windows-only for now.");
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
    }

    public static string? Unprotect(string? protectedKey)
    {
        if (string.IsNullOrEmpty(protectedKey) || !OperatingSystem.IsWindows()) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedKey), null, DataProtectionScope.CurrentUser)); }
        catch (CryptographicException) { return null; } // key was saved by another Windows user or machine: ask again
        catch (FormatException) { return null; } // not base64: a hand-edited or damaged settings file reads as no key, not a crash
    }
}
