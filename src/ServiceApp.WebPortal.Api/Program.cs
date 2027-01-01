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
builder.Services.AddHttpClient<PortalStripeCatalogService>(client =>
{
    client.BaseAddress = new Uri("https://api.stripe.com/");
});
builder.Services.AddHttpClient("TwilioPricing", client =>
{
    client.Timeout = TimeSpan.FromMinutes(2);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("ServiceApp-PricingSync/1.0");
});
builder.Services.AddHttpClient("FxRates", client =>
{
    client.BaseAddress = new Uri("https://api.frankfurter.dev/");
    client.Timeout = TimeSpan.FromSeconds(30);
});
builder.Services.AddSingleton<PortalCostPricingPolicy>();
builder.Services.AddSingleton<TwilioSmsPricingSyncService>();
builder.Services.AddSingleton<PortalPricingCatalogService>();
builder.Services.AddHostedService<TwilioSmsPricingDailyWorker>();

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
    return Results.Ok(resolver.ResolveSelectedCountry(country));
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
    return Results.Ok(resolver.ResolveSelectedCountry(country));
}).AllowAnonymous();


Func<HttpContext, PortalCountryResolver, PortalStripeCatalogService, CancellationToken, Task<IResult>> catalogHandler =
    async (context, resolver, catalog, ct) =>
    {
        try
        {
            var country = resolver.Resolve(context, context.Request.Query["countryCode"].FirstOrDefault());
            if (country.CountryCode == "ZZ")
                return Results.BadRequest(new { error = "Country could not be detected. Select a country to view local prices." });
            return Results.Ok(await catalog.GetWebsiteCatalogAsync(country.CountryCode, ct));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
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

Func<PortalStripeQuoteRequest, HttpContext, PortalCountryResolver, PortalStripeCatalogService, CancellationToken, Task<IResult>> quoteHandler =
    async (request, context, resolver, catalog, ct) =>
    {
        try
        {
            var country = resolver.Resolve(context, request.CountryCode);
            if (country.CountryCode == "ZZ")
                return Results.BadRequest(new { error = "Country could not be detected. Select a country to calculate local prices." });
            return Results.Ok(await catalog.QuoteAsync(request with { CountryCode = country.CountryCode }, ct));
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

Func<HttpContext, PortalCountryResolver, PortalPricingCatalogService, CancellationToken, Task<IResult>> pricingCatalogHandler =
    async (context, resolver, catalog, ct) =>
    {
        try
        {
            var country = resolver.Resolve(context, context.Request.Query["countryCode"].FirstOrDefault());
            if (country.CountryCode == "ZZ")
                return Results.BadRequest(new { error = "Country could not be detected. Select a country to view local prices." });
            return Results.Ok(new
            {
                country.CountryCode,
                country.CurrencyCode,
                prices = await catalog.GetPublishedCatalogAsync(country.CountryCode, ct)
            });
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("Portal pricing catalogue is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (Npgsql.NpgsqlException)
        {
            return Results.Problem("Portal pricing catalogue is temporarily unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    };

Func<PortalPricingQuoteRequest, HttpContext, PortalCountryResolver, PortalPricingCatalogService, CancellationToken, Task<IResult>> pricingQuoteHandler =
    async (request, context, resolver, catalog, ct) =>
    {
        try
        {
            var country = resolver.Resolve(context, request.CountryCode);
            if (country.CountryCode == "ZZ")
                return Results.BadRequest(new { error = "Country could not be detected. Select a country to calculate local prices." });
            return Results.Ok(await catalog.QuoteAsync(request, country.CountryCode, ct));
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (KeyNotFoundException)
        {
            return Results.NotFound(new { error = "No approved and published tariff exists for this country and service." });
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("Portal pricing catalogue is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (Npgsql.NpgsqlException)
        {
            return Results.Problem("Portal pricing catalogue is temporarily unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    };

app.MapGet("/pricing/catalog", pricingCatalogHandler).AllowAnonymous();
app.MapGet("/api/pricing/catalog", pricingCatalogHandler).AllowAnonymous();
app.MapPost("/pricing/quote", pricingQuoteHandler).AllowAnonymous();
app.MapPost("/api/pricing/quote", pricingQuoteHandler).AllowAnonymous();

app.Run();

public sealed record PortalCountrySelectionRequest(string CountryCode);

public partial class Program { }
