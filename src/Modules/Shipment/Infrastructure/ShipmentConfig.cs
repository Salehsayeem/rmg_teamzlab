using Microsoft.Extensions.DependencyInjection;
using Rmg.BuildingBlocks.Common;
using Rmg.Modules.Shipment.Application;
using Rmg.Modules.Shipment.Contracts;

namespace Rmg.Modules.Shipment.Infrastructure;

// Shipment module wiring — the composition root Program.cs applies, mirroring ProductionConfig.
public static class ShipmentConfig
{
    public static IServiceCollection AddShipmentApi(this IServiceCollection services) =>
        services.AddScoped<IShipmentRepository, ShipmentRepository>()
            .AddScoped<IShipmentApi, ShipmentService>()
            .AddScoped<ISearchSource, ShipmentSearch>();
}
