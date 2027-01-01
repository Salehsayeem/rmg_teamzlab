using Microsoft.Extensions.DependencyInjection;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Production.Application;
using Rmg.Modules.Production.Contracts;

namespace Rmg.Modules.Production.Infrastructure;

// Production module wiring — the composition root Program.cs applies, mirroring SamplingConfig.
public static class ProductionConfig
{
    public static IServiceCollection AddProductionApi(this IServiceCollection services) =>
        services.AddScoped<IProductionRepository, ProductionRepository>()
            .AddScoped<IProductionApi, ProductionService>()
            .AddScoped<ISearchSource, ProductionSearch>();
}
