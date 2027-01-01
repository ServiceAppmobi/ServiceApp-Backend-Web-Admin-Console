using ServiceApp.WebPortal.Api.Billing;
using ServiceApp.WebPortal.Api.Pricing;

var builder = WebApplication.CreateBuilder(args);

var allowedOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins")
    .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy("WebsiteAndPortal", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod();
        }
    });
});

builder.Services.AddHealthChecks();
builder.Services.AddSingleton<PortalCountryResolver>();
builder.Services.AddSingleton<PortalPricingCatalogService>();
builder.Services.AddHttpClient<PortalStripeCatalogService>(client =>
{
    client.BaseAddress = new Uri("https://api.stripe.com/");
});

var app = builder.Build();

app.UseCors("WebsiteAndPortal");

app.MapGet("/health/live", () => Results.Ok(new
{
    status = "live",
    service = "serviceapp-website-portal-api"
})).AllowAnonymous();

app.MapHealthChecks("/health/ready").AllowAnonymous();

app.MapGet("/pricing/country", (HttpContext context, PortalCountryResolver resolver) =>
    Results.Ok(resolver.Resolve(context))).AllowAnonymous();
app.MapGet("/api/pricing/country", (HttpContext context, PortalCountryResolver resolver) =>
    Results.Ok(resolver.Resolve(context))).AllowAnonymous();

Func<HttpContext, PortalCountryResolver, PortalPricingCatalogService, CancellationToken, Task<IResult>> localizedCatalogHandler =
    async (context, resolver, catalog, ct) =>
    {
        try
        {
            var country = resolver.Resolve(context);
            var published = await catalog.GetPublishedCatalogAsync(country.CountryCode, ct);
            if (published is null)
                return Results.NotFound(new
                {
                    error = "No approved local price catalog is published for this country.",
                    country.CountryCode,
                    country.CurrencyCode
                });
            return Results.Ok(published);
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("The central Portal price catalog is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (Npgsql.NpgsqlException)
        {
            return Results.Problem("The central Portal price catalog is temporarily unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    };
app.MapGet("/pricing/catalog", localizedCatalogHandler).AllowAnonymous();
app.MapGet("/api/pricing/catalog", localizedCatalogHandler).AllowAnonymous();

app.MapPost("/pricing/country", (PortalCountrySelectionRequest request, HttpContext context, PortalCountryResolver resolver) =>
{
    if (context.User.FindFirst("portal_country") is not null ||
        context.User.FindFirst("community_country") is not null)
        return Results.Conflict(new { error = "The community billing country is managed by the authenticated Portal account." });
    var country = PortalCountryResolver.NormalizeCountry(request.CountryCode);
    if (country is null)
        return Results.BadRequest(new { error = "A valid two-letter ISO country code is required." });
    context.Response.Cookies.Append(PortalCountryResolver.CountryCookieName, country, new CookieOptions
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax,
        IsEssential = true, Path = "/", MaxAge = TimeSpan.FromDays(365)
    });
    var resolved = resolver.Resolve(context);
    return Results.Ok(new PortalCountryResolution(country, resolved.CurrencyCode, "manual"));
}).AllowAnonymous();
app.MapPost("/api/pricing/country", (PortalCountrySelectionRequest request, HttpContext context, PortalCountryResolver resolver) =>
{
    if (context.User.FindFirst("portal_country") is not null ||
        context.User.FindFirst("community_country") is not null)
        return Results.Conflict(new { error = "The community billing country is managed by the authenticated Portal account." });
    var country = PortalCountryResolver.NormalizeCountry(request.CountryCode);
    if (country is null)
        return Results.BadRequest(new { error = "A valid two-letter ISO country code is required." });
    context.Response.Cookies.Append(PortalCountryResolver.CountryCookieName, country, new CookieOptions
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax,
        IsEssential = true, Path = "/", MaxAge = TimeSpan.FromDays(365)
    });
    var resolved = resolver.Resolve(context);
    return Results.Ok(new PortalCountryResolution(country, resolved.CurrencyCode, "manual"));
}).AllowAnonymous();


Func<PortalStripeCatalogService, CancellationToken, Task<IResult>> catalogHandler =
    async (catalog, ct) =>
    {
        try
        {
            return Results.Ok(new { source = "stripe_live", prices = await catalog.GetCatalogAsync(ct) });
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("Portal billing is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("The live Stripe catalogue is temporarily unavailable.", statusCode: StatusCodes.Status502BadGateway);
        }
    };

Func<PortalStripeQuoteRequest, PortalStripeCatalogService, CancellationToken, Task<IResult>> quoteHandler =
    async (request, catalog, ct) =>
    {
        try
        {
            return Results.Ok(await catalog.QuoteAsync(request, ct));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound(new { error = "No active Stripe price was found for this country and package." });
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("Portal billing is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("The live Stripe catalogue is temporarily unavailable.", statusCode: StatusCodes.Status502BadGateway);
        }
    };

// Read-only pricing data is safe to expose; Stripe credentials stay server-side.
// Both paths are mapped because the current CloudFront architecture forwards /api/*.
app.MapGet("/billing/catalog", catalogHandler).AllowAnonymous();
app.MapGet("/api/billing/catalog", catalogHandler).AllowAnonymous();
app.MapPost("/billing/quote", quoteHandler).AllowAnonymous();
app.MapPost("/api/billing/quote", quoteHandler).AllowAnonymous();

app.Run();

public sealed record PortalCountrySelectionRequest(string CountryCode);

public partial class Program { }
