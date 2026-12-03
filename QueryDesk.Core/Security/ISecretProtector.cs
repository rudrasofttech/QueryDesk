namespace QueryDesk.Core.Security;

/// <summary>
/// Encrypts secrets at rest. The Windows implementation uses DPAPI (CurrentUser scope),
/// so connections.json is only decryptable by the same Windows account on the same machine.
/// Kept as an interface so Core stays OS-neutral and tests can use a fake.
/// </summary>
public interface ISecretProtector
{
    string Protect(string plaintext);

    /// <exception cref="System.Security.Cryptography.CryptographicException">The value was protected by another user or machine.</exception>
    string Unprotect(string protectedValue);
}
