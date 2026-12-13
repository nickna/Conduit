using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.EventHandlers
{
    /// <summary>Debits one spend request and publishes its outcome, including retries.</summary>
    public class SpendUpdateProcessor : IEventHandler<SpendUpdateRequested>
    {
        private readonly IVirtualKeyRuntimeStore _runtimeStore;
        private readonly IEventBus _eventBus;
        private readonly ILogger<SpendUpdateProcessor> _logger;
        private readonly IBatchSpendUpdateService? _batchSpendService;

        public SpendUpdateProcessor(
            IVirtualKeyRuntimeStore runtimeStore,
            IEventBus eventBus,
            ILogger<SpendUpdateProcessor> logger,
            IBatchSpendUpdateService? batchSpendService = null)
        {
            _runtimeStore = runtimeStore ?? throw new ArgumentNullException(nameof(runtimeStore));
            _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _batchSpendService = batchSpendService;
        }

        /// <inheritdoc />
        public async Task HandleAsync(SpendUpdateRequested request, IEventContext context)
        {
            if (string.IsNullOrWhiteSpace(request.RequestId))
            {
                throw new ArgumentException(
                    "Spend update requests require a non-empty RequestId for idempotent processing.",
                    nameof(request));
            }

            if (request.Amount <= 0)
            {
                _logger.LogDebug("Spend update request for key {KeyId} has zero or negative amount {Amount} - skipping",
                    request.KeyId, request.Amount);
                return;
            }

            var virtualKey = await _runtimeStore.GetByIdAsync(request.KeyId);
            _logger.LogDebug("Processing spend update request for key {KeyId}: amount {Amount}, requestId {RequestId}",
                request.KeyId, request.Amount, request.RequestId);

            // Get current virtual key state
            if (virtualKey == null)
            {
                _logger.LogWarning("Spend update request for non-existent virtual key {KeyId} - ignoring", request.KeyId);
                return;
            }

            var group = virtualKey.Group;
            var previousBalance = group.Balance;
            var description = $"API usage by virtual key #{request.KeyId}";

            // Debit the group exactly once per RequestId (#927): the idempotency key
            // rides the ledger row inside the same atomic save as the balance change,
            // so an at-least-once redelivery cannot double-charge.
            var billingWindow = ConduitLLM.Configuration.Utilities.BillingTimeUtilities.GetBillingWindowStartUtc(
                request.BilledAtUtc ?? request.Timestamp);
            var result = await _runtimeStore.AdjustBalanceAsync(new VirtualKeyBalanceAdjustment(
                group.Id, -request.Amount, description, "System",
                VirtualKeyBalanceReferenceType.VirtualKey, request.KeyId.ToString(),
                SpendIdempotency.KeyFor(request.RequestId), billingWindow));

            var newBalance = result.NewBalance;
            var newSpend = result.LifetimeSpent;

            // Keep the reservation in place until the durable database debit has
            // completed. Releasing by RequestId is idempotent for event retries.
            if (_batchSpendService != null)
            {
                await _batchSpendService.ReleaseSpendReservationAsync(request.KeyId, request.RequestId);
            }

            if (!result.Applied)
            {
                _logger.LogWarning(
                    "Spend update for key {KeyId} with requestId {RequestId} was already applied - republishing notification only",
                    request.KeyId, request.RequestId);
            }

            // Publish SpendUpdated for cache invalidation and audit. Also republished on
            // a duplicate delivery, in case the first attempt crashed after the debit
            // committed but before this notification went out.
            await _eventBus.PublishAsync(new SpendUpdated
            {
                KeyId = request.KeyId,
                KeyHash = virtualKey.KeyHash,
                Amount = request.Amount,
                NewTotalSpend = newSpend,
                RequestId = request.RequestId,
                CorrelationId = request.CorrelationId
            });

            _logger.LogInformation(
                "Spend updated for virtual key {KeyId} in group {GroupId}: +{Amount} = {NewSpend}, new balance: {NewBalance} (requestId: {RequestId}, applied: {Applied})",
                request.KeyId, group.Id, request.Amount, newSpend, newBalance, request.RequestId, result.Applied);

            // Check if this debit depleted the group balance (skipped on duplicate:
            // the crossing was already reported when the debit first applied)
            if (result.Applied && newBalance <= 0 && previousBalance > 0)
            {
                await _eventBus.PublishAsync(new SpendThresholdExceeded
                {
                    VirtualKeyId = virtualKey.Id,
                    VirtualKeyHash = virtualKey.KeyHash,
                    KeyName = virtualKey.KeyName,
                    CurrentSpend = newSpend,
                    MaxBudget = previousBalance, // The balance that was available
                    AmountOver = -newBalance, // How much we're over
                    BudgetDuration = null, // No longer applicable in bank account model
                    ExceededAt = DateTime.UtcNow,
                    KeyDisabled = false, // We don't auto-disable in this handler
                    CorrelationId = request.CorrelationId
                });

                _logger.LogWarning(
                    "Virtual key group {GroupId} for key {KeyId} ({KeyName}) has depleted balance: {NewBalance:C}",
                    group.Id, virtualKey.Id, virtualKey.KeyName, newBalance);
            }
        }
    }
}
