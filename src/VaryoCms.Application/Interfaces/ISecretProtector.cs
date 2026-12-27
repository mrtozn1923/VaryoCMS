namespace VaryoCms.Application.Interfaces;

// Reversible encryption for secrets the application must read back (e.g. SMTP passwords).
public interface ISecretProtector
{
    string Protect(string plaintext);

    // Values stored before encryption was introduced (no marker) are returned unchanged.
    string Unprotect(string stored);
}
