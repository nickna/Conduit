using System.Net;

namespace ConduitLLM.Providers.Http;

/// <summary>
/// Carries the transport outcome back to the enclosing credential and route attempts.
/// An accepted POST stays accepted even if a later poll or response read fails.
/// </summary>
internal sealed class ProviderPostAttempt : IDisposable
{
    private static readonly AsyncLocal<ProviderPostAttempt?> Current = new();
    private readonly ProviderPostAttempt? _parent = Current.Value;

    public ProviderPostAttempt() => Current.Value = this;

    public bool MayHaveBeenAccepted { get; private set; }

    public void Dispose() => Current.Value = _parent;

    private void MarkPossibleAcceptance()
    {
        for (var scope = this; scope is not null; scope = scope._parent)
        {
            scope.MayHaveBeenAccepted = true;
        }
    }

    internal sealed class Handler : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var attempt = Current.Value;
            if (attempt is null || request.Method != HttpMethod.Post)
            {
                return await base.SendAsync(request, cancellationToken);
            }

            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(request, cancellationToken);
            }
            catch (Exception ex) when (ex is not HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError })
            {
                // DNS failure precedes dispatch. A generic connection loss can follow a charge.
                attempt.MarkPossibleAcceptance();
                throw;
            }

            // Only explicit credential, balance and rate-limit rejections permit failover.
            if (response.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired
                or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
            {
                attempt.MarkPossibleAcceptance();
            }
            return response;
        }
    }
}
