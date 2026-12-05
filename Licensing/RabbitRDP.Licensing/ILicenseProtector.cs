namespace RabbitRDP.Licensing;

/// <summary>
/// Encrypts the persisted license blob at rest. The default implementation is
/// cross-platform AES-GCM; tests may substitute their own.
/// </summary>
public interface ILicenseProtector
{
    /// <summary>Encrypts the plaintext license JSON.</summary>
    byte[] Protect(byte[] plaintext);

    /// <summary>Decrypts a blob produced by <see cref="Protect"/>; null when it is not ours.</summary>
    byte[]? Unprotect(byte[] protectedData);
}
