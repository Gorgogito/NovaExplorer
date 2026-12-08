using System.Security.Cryptography;
using System.Text;

namespace NovaExplorer.Core.Services;

/// <summary>Cifrado de los archivos de sincronización: PBKDF2-SHA256 (sal propia por archivo) + AES-256-GCM (autenticado).</summary>
public static class SyncCrypto
{
    private static readonly byte[] Magic = "NSYNC1"u8.ToArray();
    private const int SaltLen = 16, NonceLen = 12, TagLen = 16;
    public static int Iterations = 300_000;   // solo las pruebas lo bajan

    private static byte[] Derive(string pass, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pass), salt, Iterations, HashAlgorithmName.SHA256, 32);

    public static byte[] Encrypt(byte[] plain, string pass)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltLen);
        var nonce = RandomNumberGenerator.GetBytes(NonceLen);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagLen];
        using (var aes = new AesGcm(Derive(pass, salt), TagLen)) aes.Encrypt(nonce, plain, cipher, tag, Magic);
        return [.. Magic, .. salt, .. nonce, .. tag, .. cipher];
    }

    /// <summary>Lanza <see cref="CryptographicException"/> si la contraseña es incorrecta o el archivo está alterado o dañado.</summary>
    public static byte[] Decrypt(byte[] data, string pass)
    {
        var head = Magic.Length + SaltLen + NonceLen + TagLen;
        if (data.Length < head || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new CryptographicException("Archivo de sincronización no válido.");
        var salt = data.AsSpan(Magic.Length, SaltLen).ToArray();
        var nonce = data.AsSpan(Magic.Length + SaltLen, NonceLen).ToArray();
        var tag = data.AsSpan(Magic.Length + SaltLen + NonceLen, TagLen).ToArray();
        var cipher = data.AsSpan(head).ToArray();
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(Derive(pass, salt), TagLen);
        aes.Decrypt(nonce, cipher, tag, plain, Magic);
        return plain;
    }
}
