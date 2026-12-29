using System.Security.Cryptography;
using System.Text;

namespace VaultLock.Core;

/// <summary>
/// Provides cryptographic password hashing and constant-time verification
/// using PBKDF2-HMAC-SHA256 (NIST SP 800-132 compliant).
/// </summary>
public static class CryptoService
{
    public const int SaltSizeBytes = 16;
    public const int HashSizeBytes = 32;
    public const int DefaultIterations = 100_000;

    /// <summary>
    /// Generates a new 16-byte cryptographic random salt and computes the PBKDF2-SHA256 hash.
    /// </summary>
    public static (string HashBase64, string SaltBase64, int Iterations) HashPassword(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Password cannot be empty.", nameof(password));
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] hash = new byte[HashSizeBytes];

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(
                passwordBytes,
                salt,
                hash,
                DefaultIterations,
                HashAlgorithmName.SHA256);

            return (
                Convert.ToBase64String(hash),
                Convert.ToBase64String(salt),
                DefaultIterations
            );
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(hash);
            CryptographicOperations.ZeroMemory(salt);
        }
    }

    /// <summary>
    /// Verifies a plaintext password against a stored Base64 PBKDF2-SHA256 hash and salt
    /// in constant time to prevent timing side-channel attacks.
    /// </summary>
    public static bool VerifyPassword(
        string password,
        string? expectedHashBase64,
        string? saltBase64,
        int iterations = DefaultIterations)
    {
        if (string.IsNullOrEmpty(password) ||
            string.IsNullOrWhiteSpace(expectedHashBase64) ||
            string.IsNullOrWhiteSpace(saltBase64))
        {
            return false;
        }

        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(saltBase64);
            expectedHash = Convert.FromBase64String(expectedHashBase64);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length == 0 || expectedHash.Length == 0)
        {
            return false;
        }

        int effectiveIterations = iterations > 0 ? iterations : DefaultIterations;
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] actualHash = new byte[expectedHash.Length];

        try
        {
            Rfc2898DeriveBytes.Pbkdf2(
                passwordBytes,
                salt,
                actualHash,
                effectiveIterations,
                HashAlgorithmName.SHA256);

            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(actualHash);
            CryptographicOperations.ZeroMemory(salt);
            CryptographicOperations.ZeroMemory(expectedHash);
        }
    }
}
