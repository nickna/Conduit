using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.EventHandlers;
using ConduitLLM.Messaging.Wolverine;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.Runtime.Handlers;

using CredentialEvents = ConduitLLM.Configuration.Events;
using Topology = ConduitLLM.Core.Messaging.ConduitMessagingTopology;

namespace ConduitLLM.Tests;

public sealed partial class HostCompositionTests
{
    [Theory]
    [InlineData(true, "InMemory")]
    [InlineData(true, "Postgresql")]
    [InlineData(false, "InMemory")]
    [InlineData(false, "Postgresql")]
    public void Messaging_HandlersBridgesAndGeneratedRegistryMatchHostRoutes(bool gateway, string transport)
    {
        using var variables = new CompositionEnvironment(gateway ? "127.0.0.1:6379,abortConnect=false" : null, transport);
        var builder = ConfigureHost(gateway, "Production");
        Assert.Equal(transport, builder.Configuration[WolverineMessagingExtensions.TransportKey]);

        CheckScoped<IEventBus, WolverineEventBus>();
        CheckScoped<IMediaTaskTerminalWriter, MediaTaskTerminalWriter>();
        CheckScoped<IMediaTaskReconciliationStore, MediaTaskReconciliationStore>();
        CheckScoped<IWebhookRecovery, WebhookDeliveryStore>();
        CheckScoped<IWebhookDeliveryStore, WebhookDeliveryStore>(gateway);
        CheckScoped<IMediaTaskSubmission, MediaTaskSubmission>(gateway);
        CheckScoped<IMediaTaskRecovery, MediaTaskRecovery>(gateway);
        CheckScoped<IModelCostChangeOutbox, ModelCatalogOutbox>(!gateway && transport == "Postgresql");
        CheckScoped<IModelCatalogOutbox, ModelCatalogOutbox>(!gateway && transport == "Postgresql");

        // Shared events fan out once per service. No host should consume an event on two queues.
        Assert.Equal(26, Topology.GatewayCacheInvalidationEvents.Count);
        Assert.Equal(4, Topology.SharedEvents.Count);
        var hostOnly = gateway
            ? Topology.WebhookDeliveryEvents.Concat(Topology.SpendUpdateEvents)
                .Concat(Topology.VideoGenerationEvents).Concat(Topology.ImageGenerationEvents)
                .Concat(Topology.GatewayEvents)
            : Topology.AdminHeartbeatEvents;
        var routes = hostOnly.Concat(Topology.SharedEvents).OrderBy(type => type.FullName).ToArray();
        Assert.Equal(gateway ? 46 : 5, routes.Length);
        Assert.Distinct(routes);

        // Check the actual service collection, including duplicate registrations and handler order.
        var handlers = Registrations(typeof(IEventHandler<>))
            .ToLookup(service => service.ServiceType.GenericTypeArguments.Single(), service => service.ImplementationType);
        Assert.Equal(routes, handlers.Select(group => group.Key).OrderBy(type => type.FullName));
        Assert.Equal(routes.Length + (gateway ? 5 : 0), handlers.Sum(group => group.Count()));
        if (gateway)
        {
            Assert.Equal([typeof(MediaRequestCostRequestedHandler)], handlers[typeof(MediaRequestCostRequested)]);
            Assert.Equal([typeof(VirtualKeyCacheInvalidationHandler), typeof(SpendUpdatedHandler)], handlers[typeof(SpendUpdated)]);
            Assert.Equal([typeof(ProviderEventHandler), typeof(ProviderCacheInvalidationHandler)], handlers[typeof(ProviderUpdated)]);
            Assert.Equal([typeof(ProviderEventHandler), typeof(ProviderCacheInvalidationHandler)], handlers[typeof(ProviderDeleted)]);
            Type[] credentialHandlers = [typeof(ProviderKeyCredentialCacheInvalidationHandler), typeof(ProviderKeyStatusNotificationHandler)];
            Assert.Equal(credentialHandlers, handlers[typeof(CredentialEvents.ProviderKeyDisabledEvent)]);
            Assert.Equal(credentialHandlers, handlers[typeof(CredentialEvents.ProviderKeyReenabledEvent)]);
        }

        var bridges = Registrations(typeof(WolverineHandlerBridge<>)).Select(service => service.ServiceType);
        Assert.Equal(routes, bridges.Select(type => type.GenericTypeArguments.Single()).OrderBy(type => type.FullName));

        // JasperFx generates a registry with the same full name in each host assembly.
        var assembly = gateway ? typeof(global::Program).Assembly : typeof(ConduitLLM.Admin.Program).Assembly;
        var registryType = assembly.GetType("Internal.Generated.WolverineHandlers.GeneratedHandlerRegistry", throwOnError: true)!;
        var registry = Assert.IsAssignableFrom<HandlerRegistry>(Activator.CreateInstance(registryType));
        Assert.Equal(bridges.OrderBy(type => type.FullName), registry.HandlerTypes().OrderBy(type => type.FullName));

        void CheckScoped<TContract, TImplementation>(bool expected = true) where TImplementation : TContract
        {
            var registrations = builder.Services.Where(service => service.ServiceType == typeof(TContract));
            if (!expected)
            {
                Assert.Empty(registrations);
                return;
            }

            var registration = Assert.Single(registrations);
            Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
            Assert.Equal(typeof(TImplementation), registration.ImplementationType);
        }

        ServiceDescriptor[] Registrations(Type contract)
        {
            var descriptors = builder.Services.Where(service => service.ServiceType.IsGenericType &&
                service.ServiceType.GetGenericTypeDefinition() == contract).ToArray();
            Assert.All(descriptors, descriptor => Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime));
            return descriptors;
        }
    }
}
