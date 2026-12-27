namespace VaryoCms.Application.Interfaces;

// Hashing for API key secrets. The secret is 256 random bits, so a fast digest is as safe at rest as a
// slow password hash — and it is verified on every public API request, where BCrypt (~0.2–0.7 s of CPU)
// was both a latency cost and an anonymous CPU-exhaustion vector.
public interface IApiKeyHasher
{
    string Hash(string secret);

    // Accepts the current format and the legacy BCrypt hashes created before v1.7.0.
    bool Verify(string secret, string storedHash);

    // True for legacy hashes: the caller re-hashes them after a successful verification.
    bool NeedsUpgrade(string storedHash);
}
