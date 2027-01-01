using System.Security.Cryptography;
using System.Text;

namespace ClipNote.Core;

/// <summary>Passphrase-encrypted export format:
/// "CNEXP1" | salt(16) | nonce(12) | tag(16) | AES-256-GCM ciphertext.
/// Key derived with PBKDF2-HMAC-SHA256, 200,000 iterations.</summary>
public static class ExportCrypto
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("CNEXP1");
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Iterations = 200_000;

    public static byte[] Encrypt(byte[] plain, string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase))
            throw new ArgumentException("パスフレーズが必要です", nameof(passphrase));
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var key = DeriveKey(passphrase, salt);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag, Magic);
        CryptographicOperations.ZeroMemory(key);
        var output = new byte[Magic.Length + SaltSize + NonceSize + TagSize + cipher.Length];
        var offset = 0;
        foreach (var part in new[] { Magic, salt, nonce, tag, cipher })
        {
            Buffer.BlockCopy(part, 0, output, offset, part.Length);
            offset += part.Length;
        }
        return output;
    }

    public static byte[] Decrypt(byte[] data, string passphrase)
    {
        if (string.IsNullOrEmpty(passphrase))
            throw new ArgumentException("パスフレーズが必要です", nameof(passphrase));
        var header = Magic.Length + SaltSize + NonceSize + TagSize;
        if (data.Length < header || !data.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("ClipNoteのエクスポートファイルではありません");
        var salt = data.AsSpan(Magic.Length, SaltSize).ToArray();
        var nonce = data.AsSpan(Magic.Length + SaltSize, NonceSize).ToArray();
        var tag = data.AsSpan(Magic.Length + SaltSize + NonceSize, TagSize).ToArray();
        var cipher = data.AsSpan(header).ToArray();
        var key = DeriveKey(passphrase, salt);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, Magic);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("パスフレーズが違うか、ファイルが壊れています", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
        return plain;
    }

    private static byte[] DeriveKey(string passphrase, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase), salt, Iterations,
            HashAlgorithmName.SHA256, 32);
}
