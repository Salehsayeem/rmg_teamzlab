using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Rmg.BuildingBlocks.Common;

namespace Rmg.BuildingBlocks.Auth;

// R-2 login endpoint; credential verification is LoginService, mapped from the Api's auth block.
public static class AuthEndpointsMap
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/v1/auth/login",
                async (LoginRequest request, LoginService login, CancellationToken ct) =>
                {
                    var result = await login.LoginAsync(request, ct);
                    // Target-typed object: the two envelope branches have no common natural type.
                    object envelope = result is LoginAmbiguity ambiguity
                        ? Envelope<LoginAmbiguity>.Of(ambiguity)
                        : Envelope<LoginResult>.Of((LoginResult)result);
                    return envelope;
                });
        // Rate limiting is the global bucket (wave 3 item 3) — an endpoint policy would bypass
        // the global limiter, so login is covered by the anonymous per-IP partition instead.
}
