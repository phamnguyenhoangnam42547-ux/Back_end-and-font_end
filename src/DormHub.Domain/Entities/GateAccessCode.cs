using DormHub.Domain.Common;

namespace DormHub.Domain.Entities;

/// <summary>
/// Tracks the issued gate QR code for a contract so contract renewals update expiry
/// and contract terminations immediately revoke access.
/// </summary>
public class GateAccessCode
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ContractId { get; private set; }
    public Contract? Contract { get; private set; }
    public string Token { get; private set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; private set; }
    public bool IsRevoked { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }

    private GateAccessCode() { }

    public GateAccessCode(Guid contractId, string token, DateTime expiresAtUtc, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new BusinessRuleException("QR token is required.");

        ContractId = contractId;
        Token = token;
        ExpiresAtUtc = expiresAtUtc;
        CreatedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    /// <summary>Updates token and expiry when the contract is renewed.</summary>
    public void UpdateExpiry(string newToken, DateTime newExpiresAtUtc, DateTime utcNow)
    {
        if (IsRevoked)
            throw new BusinessRuleException("Cannot update a revoked QR access code.");
        if (string.IsNullOrWhiteSpace(newToken))
            throw new BusinessRuleException("QR token is required.");

        Token = newToken;
        ExpiresAtUtc = newExpiresAtUtc;
        UpdatedAtUtc = utcNow;
    }

    /// <summary>Revokes the QR code immediately (e.g., when the contract is terminated or expired).</summary>
    public void Revoke(DateTime utcNow)
    {
        if (IsRevoked) return;
        IsRevoked = true;
        RevokedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    public bool IsActiveAt(DateTime utcNow) => !IsRevoked && utcNow <= ExpiresAtUtc;
}
