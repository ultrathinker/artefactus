using System.Security.Cryptography;
using System.Text;

namespace Artefactus.Core;

/// <summary>
/// The LAN bearer token in secrets/lan-token.bin, protected with DPAPI for the current user. The token is 32 random bytes
/// written as base64url. A missing or unreadable file makes a new token.
/// </summary>
public sealed class DpapiLanTokenStore : ILanTokenStore
{
    static readonly byte[] Entropy = "Artefactus LAN token v1"u8.ToArray();

    readonly string _path;
    readonly object _gate = new();
    string? _token;

    public DpapiLanTokenStore(ArtefactusPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.Secrets, "lan-token.bin");
    }

    public string GetOrCreate()
    {
        lock (_gate)
        {
            if (_token is not null) return _token;
            _token = TryRead() ?? CreateAndSave();
            return _token;
        }
    }

    public string Regenerate()
    {
        lock (_gate)
        {
            _token = CreateAndSave();
            return _token;
        }
    }

    string? TryRead()
    {
        if (!File.Exists(_path)) return null;
        try
        {
            var plain = Unprotect(File.ReadAllBytes(_path));
            try
            {
                var token = Encoding.UTF8.GetString(plain);
                return Base64Url.TryDecode(token) is { Length: 32 } ? token : null;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"The LAN token could not be read ({error.Message}); a new one is made.");
            return null;
        }
    }

    string CreateAndSave()
    {
        var token = Base64Url.Encode(RandomNumberGenerator.GetBytes(32));
        var plain = Encoding.UTF8.GetBytes(token);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, Protect(plain));
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }

        return token;
    }

    static byte[] Protect(byte[] plain)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The LAN token is sealed with Windows DPAPI.");
        return ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
    }

    static byte[] Unprotect(byte[] sealedBytes)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The LAN token is sealed with Windows DPAPI.");
        return ProtectedData.Unprotect(sealedBytes, Entropy, DataProtectionScope.CurrentUser);
    }
}
