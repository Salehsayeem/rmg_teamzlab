using Microsoft.Extensions.DependencyInjection;
using Rmg.Modules.Costing.Application;
using Rmg.Modules.Costing.Contracts;

namespace Rmg.Modules.Costing.Infrastructure;

// Costing module wiring — the composition root Program.cs applies, mirroring PdmConfig.
public static class CostingConfig
{
    public static IServiceCollection AddCostingApi(this IServiceCollection services) =>
        services.AddScoped<ICostingRepository, CostingRepository>()
            .AddScoped<ICostingApi, CostingService>();
}
