using System.Security.Cryptography;

namespace SixSeven.Core.Sessions;

/// <summary>
/// Keeps the steps of a project with a password from those who do not know it. The people in the session seal them, and the
/// process that keeps them cannot read them. Apps can use it for what they keep beside such a project.
/// </summary>
public sealed class SessionSeal(string password, string salt) : IDisposable
{
    private const int Rounds = 200_000, NonceSize = 12, TagSize = 16;

    private readonly AesGcm _key = new(Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), Rounds, HashAlgorithmName.SHA256, 32), TagSize);

    /// <summary>What the key is made with, besides the password. It is no secret.</summary>
    public string Salt => salt;

    public static string NewSalt() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

    /// <summary>The seal for a project: none when it has no password.</summary>
    public static SessionSeal? For(string? password, string? salt) => password != null && salt != null ? new(password, salt) : null;

    public byte[] Close(ReadOnlySpan<byte> clear)
    {
        var all = new byte[NonceSize + TagSize + clear.Length];
        var nonce = all.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        _key.Encrypt(nonce, clear, all.AsSpan(NonceSize + TagSize), all.AsSpan(NonceSize, TagSize));
        return all;
    }

    /// <exception cref="InvalidDataException">It was sealed with another password, or is damaged.</exception>
    public byte[] Open(ReadOnlySpan<byte> all)
    {
        if (all.Length < NonceSize + TagSize) throw new InvalidDataException("An encrypted step is too short.");
        var clear = new byte[all.Length - NonceSize - TagSize];
        try { _key.Decrypt(all[..NonceSize], all[(NonceSize + TagSize)..], all.Slice(NonceSize, TagSize), clear); }
        catch (CryptographicException e) { throw new InvalidDataException("A step of the session cannot be decrypted with the project password.", e); }
        return clear;
    }

    public void Dispose() => _key.Dispose();
}
