using ConduitLLM.Persistence.Funding;

namespace ConduitLLM.Persistence.Interfaces;

/// <summary>Current group and funding lease for a new paid request. No value means an unbound group.</summary>
public sealed record FundingAdmission(int GroupId, decimal Balance, bool IsCurrent,
    string? Environment = null, FundingBinding? Binding = null);

public interface IFundingAdmissionReader
{
    /// <summary>
    /// Resolve the current key membership and lease together, never from the authentication cache.
    /// A missing key or group fails the read, as it cannot establish that the account is unbound.
    /// </summary>
    Task<FundingAdmission?> ReadForKeyAsync(int virtualKeyId, CancellationToken cancellationToken);
}
