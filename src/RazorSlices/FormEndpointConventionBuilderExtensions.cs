using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace RazorSlices;

/// <summary>Antiforgery preparation and validation for result-returning form endpoints.</summary>
public static class FormEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Adds token-based antiforgery protection to the endpoint: prepares tokens before rendering so slices
    /// can emit them with <c>FormHelpers.AntiforgeryToken</c>, and validates the token on unsafe requests
    /// before invoking the handler. Apply before <c>WithTempData()</c> so invalid requests do not consume
    /// or save TempData.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Requires the ASP.NET Core antiforgery services, registered with <c>AddAntiforgery()</c>. They are
    /// not registered by default, including on .NET 11; requests to the endpoint throw if they are missing.
    /// Unsafe requests without a valid token receive HTTP 400.
    /// </para>
    /// <para>
    /// On .NET 11, <c>WebApplication</c> enables automatic browser-header (<c>Sec-Fetch-Site</c>/<c>Origin</c>)
    /// CSRF protection by default for endpoints that bind form data, without any opt-in. Tokens are then
    /// optional: use this method when the app must support browsers that do not send <c>Sec-Fetch-Site</c>,
    /// or wants tokens as an additional layer. This method does not add endpoint antiforgery metadata, so it
    /// does not change which endpoints the automatic protection applies to.
    /// </para>
    /// <para>
    /// Endpoint filters run after parameter binding, so this filter does not replace framework validation
    /// during form binding. On .NET 10, endpoints with <c>[FromForm]</c>, <c>IFormFile</c>, or
    /// <c>IFormFileCollection</c> parameters additionally require <c>app.UseAntiforgery()</c>.
    /// </para>
    /// </remarks>
    public static TBuilder WithAntiforgery<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilter(async (context, next) =>
        {
            var httpContext = context.HttpContext;
            if (httpContext.Response.HasStarted)
            {
                throw new InvalidOperationException("Antiforgery preparation must run before the response starts.");
            }
            var antiforgery = httpContext.RequestServices.GetRequiredService<IAntiforgery>();
            var method = httpContext.Request.Method;
            var safeMethod = HttpMethods.IsGet(method) || HttpMethods.IsHead(method)
                || HttpMethods.IsOptions(method) || HttpMethods.IsTrace(method);
            if (!safeMethod && !await antiforgery.IsRequestValidAsync(httpContext))
            {
                return TypedResults.BadRequest("Invalid antiforgery token.");
            }
            httpContext.Features.Set(antiforgery.GetAndStoreTokens(httpContext));
            return await next(context);
        });
    }
}
