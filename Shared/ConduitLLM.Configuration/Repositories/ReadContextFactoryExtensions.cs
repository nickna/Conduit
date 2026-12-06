using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace ConduitLLM.Configuration.Repositories;

/// <summary>Each managed host opts in only the detached reads that can reuse a context.</summary>
public static class ReadContextFactoryExtensions
{
    public static void AddFactoryWithPooledSettingReads(
        this IServiceCollection services, Action<IServiceProvider, DbContextOptionsBuilder> configure) =>
        AddFactory(services, configure, settings: true);

    public static void AddFactoryWithPooledSpendReads(
        this IServiceCollection services, Action<IServiceProvider, DbContextOptionsBuilder> configure) =>
        AddFactory(services, configure, settings: false);

#if !CONDUIT_NATIVE_AOT
    // An embedding host can register its own unkeyed pool for a different database.
    private static readonly object ReadPoolKey = new();

    private sealed class FactoryRegistration
    {
        public IDbContextFactory<ConduitDbContext>? Original { get; set; }
    }

    private static IDbContextFactory<ConduitDbContext> Select(
        IServiceProvider provider, IDbContextFactory<ConduitDbContext> ordinary) =>
        ReferenceEquals(ordinary, provider.GetRequiredService<FactoryRegistration>().Original)
            ? provider.GetRequiredKeyedService<PooledDbContextFactory<ConduitDbContext>>(ReadPoolKey)
            : ordinary;
#endif

    private static void AddFactory(
        IServiceCollection services,
        Action<IServiceProvider, DbContextOptionsBuilder> configure,
        bool settings)
    {
#if CONDUIT_NATIVE_AOT
        services.AddDbContextFactory<ConduitDbContext>(configure);
#else
        var contract = typeof(IDbContextFactory<ConduitDbContext>);
        var hasCustomFactory = services.Any(s => s.ServiceType == contract);
        services.AddDbContextFactory<ConduitDbContext>(configure);
        if (hasCustomFactory)
            return;

        var original = services.Single(s => s.ServiceType == contract);
        if (original.Lifetime != ServiceLifetime.Singleton || original.ImplementationType is not { } implementation)
            return;

        // Record the instance only if the original registration is activated. A
        // replacement can have the same CLR type, use another database or remove
        // the original options entirely. Keep the identity local to each provider.
        services.Remove(original);
        services.AddSingleton<FactoryRegistration>();
        services.AddSingleton<IDbContextFactory<ConduitDbContext>>(sp =>
        {
            var factory = (IDbContextFactory<ConduitDbContext>)ActivatorUtilities.CreateInstance(sp, implementation);
            sp.GetRequiredService<FactoryRegistration>().Original = factory;
            return factory;
        });

        // Bound idle contexts only. Every read still executes fresh SQL and disposes
        // its own lease, returning the connection to the host-owned data source.
        services.AddKeyedSingleton(ReadPoolKey, (sp, _) => new PooledDbContextFactory<ConduitDbContext>(
            sp.GetRequiredService<DbContextOptions<ConduitDbContext>>(), poolSize: 8));
        if (settings)
            services.AddSingleton<SelectGlobalSettingReadFactory>(sp => ordinary => Select(sp, ordinary));
        else
            services.AddSingleton<SelectSpendReadFactory>(sp => ordinary => Select(sp, ordinary));
#endif
    }
}
