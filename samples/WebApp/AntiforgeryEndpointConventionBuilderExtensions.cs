using Microsoft.AspNetCore.Antiforgery;

namespace RazorSlices.Samples.WebApp;

public static class AntiforgeryEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Requires antiforgery validation for unsafe requests to the endpoint, including endpoints that don't bind form
    /// data and so aren't protected automatically: token validation on .NET 10, or browser-header CSRF checks on .NET 11.
    /// </summary>
    public static TBuilder RequireAntiforgery<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(new RequireAntiforgeryTokenAttribute());
    }
}
