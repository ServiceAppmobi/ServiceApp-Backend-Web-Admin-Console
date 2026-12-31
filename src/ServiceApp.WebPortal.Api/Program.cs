using ServiceApp.WebPortal.Api.Billing;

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
builder.Services.AddHttpClient<PortalStripeCatalogService>(client =>
{
    client.BaseAddress = new Uri("https://api.stripe.com/");
});
builder.Services.AddHttpClient<PortalAddOnCatalogService>(client =>
{
    client.BaseAddress = new Uri("https://api.stripe.com/");
});
builder.Services.AddSingleton<PortalServiceAvailabilityPolicy>();
builder.Services.AddSingleton<PortalPlanEntitlementsPolicy>();
builder.Services.AddSingleton<PortalAddOnUsagePolicy>();

var app = builder.Build();

app.UseCors("WebsiteAndPortal");

app.MapGet("/health/live", () => Results.Ok(new
{
    status = "live",
    service = "serviceapp-website-portal-api"
})).AllowAnonymous();

app.MapHealthChecks("/health/ready").AllowAnonymous();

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

Func<string, string, PortalAddOnCatalogService, PortalServiceAvailabilityPolicy, CancellationToken, Task<IResult>> servicesHandler =
    async (country, currency, catalog, availability, ct) =>
    {
        try
        {
            if (string.IsNullOrWhiteSpace(country) || string.IsNullOrWhiteSpace(currency))
                return Results.BadRequest(new { error = "Country and currency are required." });

            var prices = await catalog.GetPricesAsync(country, currency, ct);
            return Results.Ok(new
            {
                countryCode = country.Trim().ToUpperInvariant(),
                currencyCode = currency.Trim().ToUpperInvariant(),
                services = availability.Evaluate(country, currency, prices),
                source = "stripe_live",
                checkoutEnabled = false,
                note = "A service is purchasable only after local prices, margin approval, tax and tenant authorization are verified."
            });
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

// Read-only catalogue endpoints; no customer, subscription, invoice or payment
// mutation is exposed here. Tenant authorization and CRM country flags are
// required before a checkout/usage endpoint can be enabled.
app.MapGet("/billing/catalog", catalogHandler).AllowAnonymous();
app.MapGet("/api/billing/catalog", catalogHandler).AllowAnonymous();
app.MapPost("/billing/quote", quoteHandler).AllowAnonymous();
app.MapPost("/api/billing/quote", quoteHandler).AllowAnonymous();
app.MapGet("/billing/services", servicesHandler).AllowAnonymous();
app.MapGet("/api/billing/services", servicesHandler).AllowAnonymous();

Func<string, PortalPlanEntitlementsPolicy, IResult> entitlementsHandler =
    (package, policy) =>
    {
        try { return Results.Ok(policy.Evaluate(package)); }
        catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
    };
app.MapGet("/billing/entitlements", entitlementsHandler).AllowAnonymous();
app.MapGet("/api/billing/entitlements", entitlementsHandler).AllowAnonymous();

app.Run();

public partial class Program { }
