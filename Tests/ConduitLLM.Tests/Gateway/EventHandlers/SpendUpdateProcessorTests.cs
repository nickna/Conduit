using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Gateway.EventHandlers;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Tests.Messaging;

using AwesomeAssertions;
using Moq;

using Xunit.Abstractions;

namespace ConduitLLM.Tests.Http.EventHandlers
{
    [Trait("Category", "Unit")]
    [Trait("Component", "EventHandlers")]
    public class SpendUpdateProcessorTests : TestBase
    {
        private readonly Mock<IVirtualKeyRuntimeStore> _store = new(MockBehavior.Strict);
        private readonly Mock<IEventBus> _eventBusMock = new();
        private readonly Mock<IBatchSpendUpdateService> _reservations = new();
        private readonly SpendUpdateProcessor _processor;

        public SpendUpdateProcessorTests(ITestOutputHelper output) : base(output)
        {
            _processor = new SpendUpdateProcessor(_store.Object, _eventBusMock.Object,
                CreateLogger<SpendUpdateProcessor>().Object, _reservations.Object);
        }

        [Fact]
        public void GatewayAssembly_HasSingleSpendUpdateRequestedHandler()
        {
            // Keep spend processing on one registered, durable path. A second, unregistered
            // handler can drift from the production implementation and silently lose charges.
            var handlerType = typeof(IEventHandler<SpendUpdateRequested>);

            var handlers = typeof(SpendUpdateProcessor).Assembly
                .GetTypes()
                .Where(type => type is { IsClass: true, IsAbstract: false } &&
                               handlerType.IsAssignableFrom(type));

            handlers.Should().ContainSingle()
                .Which.Should().Be<SpendUpdateProcessor>();
        }

        [Theory]
        [InlineData(50, true, false)]
        [InlineData(100, true, true)]
        [InlineData(105, true, true)]
        [InlineData(105, false, false)]
        public async Task HandleAsync_DebitsWithOriginalIdentityAndOnlyReportsNewDepletion(
            int amount, bool applied, bool depleted)
        {
            SetupKey();
            var request = new SpendUpdateRequested
            {
                KeyId = 123, Amount = amount, RequestId = "runtime-spend", CorrelationId = "runtime-correlation",
                Timestamp = new DateTime(2026, 10, 7, 8, 45, 0, DateTimeKind.Utc)
            };
            _store.Setup(s => s.AdjustBalanceAsync(It.Is<VirtualKeyBalanceAdjustment>(a =>
                    a.GroupId == 1 && a.Amount == -amount && a.IdempotencyKey == "spend:runtime-spend" &&
                    a.ReferenceType == VirtualKeyBalanceReferenceType.VirtualKey && a.ReferenceId == "123" &&
                    a.Description == "API usage by virtual key #123" && a.InitiatedBy == "System" &&
                    a.BillingWindowStartUtc == new DateTime(2026, 10, 7, 8, 0, 0, DateTimeKind.Utc)),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new VirtualKeyBalanceAdjustmentResult(100m - amount, 100m + amount, applied));

            await _processor.HandleAsync(request, new TestEventContext());

            _store.VerifyAll();
            _reservations.Verify(s => s.ReleaseSpendReservationAsync(123, "runtime-spend"), Times.Once);
            _eventBusMock.Verify(b => b.PublishAsync(It.Is<SpendUpdated>(e =>
                e.KeyId == 123 && e.KeyHash == "runtime-hash" && e.Amount == amount &&
                e.NewTotalSpend == 100m + amount && e.RequestId == "runtime-spend" && e.CorrelationId == "runtime-correlation"),
                It.IsAny<CancellationToken>()), Times.Once);
            if (depleted)
            {
                _eventBusMock.Verify(b => b.PublishAsync(It.Is<SpendThresholdExceeded>(e =>
                    e.VirtualKeyId == 123 && e.VirtualKeyHash == "runtime-hash" && e.AmountOver == amount - 100m &&
                    e.CurrentSpend == 100m + amount && e.KeyName == "Runtime key"), It.IsAny<CancellationToken>()), Times.Once);
            }
            _eventBusMock.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task HandleAsync_WhenStoreFails_RetainsReservationAndThrowsForDurableRetry(bool failRead)
        {
            var error = new InvalidOperationException("Database unavailable");
            if (failRead)
                _store.Setup(s => s.GetByIdAsync(123, It.IsAny<CancellationToken>())).ThrowsAsync(error);
            else
            {
                SetupKey();
                _store.Setup(s => s.AdjustBalanceAsync(It.IsAny<VirtualKeyBalanceAdjustment>(), It.IsAny<CancellationToken>()))
                    .ThrowsAsync(error);
            }

            var act = () => _processor.HandleAsync(new SpendUpdateRequested
                { KeyId = 123, Amount = 5m, RequestId = "retry-spend" }, new TestEventContext());

            await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Database unavailable");
            _reservations.VerifyNoOtherCalls();
            _eventBusMock.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-10)]
        public async Task HandleAsync_WithNonPositiveAmount_SkipsProcessing(int amount)
        {
            await _processor.HandleAsync(new SpendUpdateRequested
                { KeyId = 123, Amount = amount, RequestId = "skip" }, new TestEventContext());

            _store.VerifyNoOtherCalls();
            _reservations.VerifyNoOtherCalls();
            _eventBusMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task HandleAsync_WithNonExistentVirtualKey_SkipsUpdate()
        {
            _store.Setup(s => s.GetByIdAsync(123, It.IsAny<CancellationToken>()))
                .ReturnsAsync((VirtualKeyRuntimeRecord?)null);

            await _processor.HandleAsync(new SpendUpdateRequested
                { KeyId = 123, Amount = 25m, RequestId = "missing" }, new TestEventContext());

            _store.Verify(s => s.GetByIdAsync(123, It.IsAny<CancellationToken>()), Times.Once);
            _store.VerifyNoOtherCalls();
            _reservations.VerifyNoOtherCalls();
            _eventBusMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task HandleAsync_WithoutRequestId_RejectsUnsafeDebit()
        {
            var act = () => _processor.HandleAsync(new SpendUpdateRequested
                { KeyId = 123, Amount = 50m, RequestId = string.Empty }, new TestEventContext());

            await act.Should().ThrowAsync<ArgumentException>().WithMessage("*non-empty RequestId*");
            _store.VerifyNoOtherCalls();
            _reservations.VerifyNoOtherCalls();
            _eventBusMock.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task HandleAsync_SequentialReplay_DebitsAndCrossesThresholdOnce()
        {
            SetupKey();
            _store.SetupSequence(s => s.AdjustBalanceAsync(It.Is<VirtualKeyBalanceAdjustment>(a =>
                    a.GroupId == 1 && a.Amount == -150m && a.IdempotencyKey == "spend:replay" &&
                    a.ReferenceType == VirtualKeyBalanceReferenceType.VirtualKey && a.ReferenceId == "123"),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(new VirtualKeyBalanceAdjustmentResult(-50m, 250m, true))
                .ReturnsAsync(new VirtualKeyBalanceAdjustmentResult(-50m, 250m, false))
                .ReturnsAsync(new VirtualKeyBalanceAdjustmentResult(-50m, 250m, false));
            var message = new SpendUpdateRequested
            {
                KeyId = 123, Amount = 150m, RequestId = "replay", Timestamp = DateTime.UtcNow
            };

            for (var attempt = 0; attempt < 3; attempt++)
                await _processor.HandleAsync(message, new TestEventContext());

            _store.Verify(s => s.AdjustBalanceAsync(It.IsAny<VirtualKeyBalanceAdjustment>(),
                It.IsAny<CancellationToken>()), Times.Exactly(3));
            _eventBusMock.Verify(p => p.PublishAsync(It.IsAny<SpendThresholdExceeded>(),
                It.IsAny<CancellationToken>()), Times.Once);
            _eventBusMock.Verify(p => p.PublishAsync(It.IsAny<SpendUpdated>(),
                It.IsAny<CancellationToken>()), Times.Exactly(3));
        }

        private void SetupKey() =>
            _store.Setup(s => s.GetByIdAsync(123, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new VirtualKeyRuntimeRecord
                {
                    Id = 123, KeyName = "Runtime key", KeyHash = "runtime-hash", VirtualKeyGroupId = 1,
                    Group = new VirtualKeyGroupRuntimeRecord { Id = 1, Balance = 100m, LifetimeSpent = 100m }
                });

        [Fact]
        public void Constructor_WithNullRuntimeStore_ThrowsArgumentNullException()
        {
            // Arrange
            var logger = CreateLogger<SpendUpdateProcessor>();
            
            // Act
            var act = () => new SpendUpdateProcessor(
                null,
                _eventBusMock.Object,
                logger.Object);

            // Assert
            act.Should().Throw<ArgumentNullException>()
                .WithParameterName("runtimeStore");
        }

        [Fact]
        public void Constructor_WithNullEventBus_ThrowsArgumentNullException()
        {
            // Arrange
            var logger = CreateLogger<SpendUpdateProcessor>();
            
            // Act
            var act = () => new SpendUpdateProcessor(
                _store.Object,
                null,
                logger.Object);

            // Assert
            act.Should().Throw<ArgumentNullException>()
                .WithParameterName("eventBus");
        }

        [Fact]
        public void Constructor_WithNullLogger_ThrowsArgumentNullException()
        {
            // Act
            var act = () => new SpendUpdateProcessor(
                _store.Object,
                _eventBusMock.Object,
                null);

            // Assert
            act.Should().Throw<ArgumentNullException>()
                .WithParameterName("logger");
        }
    }
}
