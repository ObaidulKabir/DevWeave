namespace DevWeave.Application.Abstractions;

/// <summary>Encrypts a secret that has to be read again later, such as the one GitHub signs its messages with.</summary>
public interface ISecretProtector
{
    string Protect(string secret);

    /// <summary>The secret, or null when it was encrypted with another key or is damaged.</summary>
    string? Unprotect(string protectedSecret);
}
