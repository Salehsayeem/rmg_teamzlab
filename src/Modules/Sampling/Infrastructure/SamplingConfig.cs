using Microsoft.Extensions.DependencyInjection;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Sampling.Application;
using Rmg.Modules.Sampling.Contracts;

namespace Rmg.Modules.Sampling.Infrastructure;

// Sampling module wiring — the composition root Program.cs applies, mirroring CostingConfig.
public static class SamplingConfig
{
    public static IServiceCollection AddSamplingApi(this IServiceCollection services) =>
        services.AddScoped<ISamplingRepository, SamplingRepository>()
            .AddScoped<ISamplingApi, SamplingService>()
            .AddScoped<ISearchSource, SamplingSearch>();
}
