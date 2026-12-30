using ServiceApp.WebPortal.Api.Billing;
using ServiceApp.WebPortal.Api.Crm;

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
builder.Services.AddSingleton<CountryPackageEntitlementService>();

var app = builder.Build();

app.UseCors("WebsiteAndPortal");

app.MapGet("/health/live", () => Results.Ok(new
{
    status = "live",
    service = "serviceapp-website-portal-api"
})).AllowAnonymous();

app.MapHealthChecks("/health/ready").AllowAnonymous();

Func<PortalStripeCatalogService, CountryPackageEntitlementService, CancellationToken, Task<IResult>> catalogHandler =
    async (catalog, entitlements, ct) =>
    {
        try
        {
            var prices = await catalog.GetCatalogAsync(ct);
            var availability = await entitlements.GetAllAsync(ct);
            var result = prices.Select(price =>
            {
                var country = availability.GetValueOrDefault(price.CountryCode);
                var enabled = country?.IsEnabled(price.PackageCode) ?? false;
                return new
                {
                    price.CountryCode, CountryName = country?.CountryName is { Length: > 0 } crmName ? crmName : price.CountryName, price.CountryFlag, price.CurrencyCode,
                    price.PackageCode, price.CatalogVersion, price.MinimumPriceId,
                    price.MinimumAmountMinor, price.UnitPriceId, price.UnitAmountMinor,
                    price.TaxBehavior, price.Interval,
                    isAvailable = enabled,
                    availabilitySource = "dynamics_crm_country"
                };
            });
            return Results.Ok(new { source = "stripe_live+dynamics_crm", prices = result });
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("Portal billing or Dynamics CRM entitlement integration is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("The live Stripe catalogue is temporarily unavailable.", statusCode: StatusCodes.Status502BadGateway);
        }
    };

Func<string, CountryPackageEntitlementService, CancellationToken, Task<IResult>> availabilityHandler =
    async (countryCode, entitlements, ct) =>
    {
        try
        {
            var availability = await entitlements.GetCountryAsync(countryCode, ct);
            return availability is null
                ? Results.NotFound(new { error = "Country is not configured in Dynamics CRM." })
                : Results.Ok(new
                {
                    countryCode = availability.CountryCode,
                    countryName = availability.CountryName,
                    source = "dynamics_crm_country",
                    packages = new
                    {
                        basic = availability.Basic,
                        pro = availability.Pro,
                        enterprise = availability.Enterprise
                    }
                });
        }
        catch (InvalidOperationException)
        {
            return Results.Problem("Dynamics CRM entitlement integration is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    };

Func<PortalStripeQuoteRequest, PortalStripeCatalogService, CountryPackageEntitlementService, CancellationToken, Task<IResult>> quoteHandler =
    async (request, catalog, entitlements, ct) =>
    {
        try
        {
            var availability = await entitlements.GetCountryAsync(request.CountryCode, ct);
            if (availability is null)
                return Results.NotFound(new { error = "Country is not configured in Dynamics CRM." });
            if (!availability.IsEnabled(request.PackageCode))
                return Results.Conflict(new { error = "This subscription package is not enabled for this country in Dynamics CRM." });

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
            return Results.Problem("Portal billing or Dynamics CRM entitlement integration is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("The live Stripe catalogue is temporarily unavailable.", statusCode: StatusCodes.Status502BadGateway);
        }
    };

// Read-only Stripe prices are annotated with CRM package availability.
// Quotes are rejected server-side unless the matching Country field is Yes/true.
app.MapGet("/billing/catalog", catalogHandler).AllowAnonymous();
app.MapGet("/api/billing/catalog", catalogHandler).AllowAnonymous();
app.MapGet("/billing/availability/{countryCode}", availabilityHandler).AllowAnonymous();
app.MapGet("/api/billing/availability/{countryCode}", availabilityHandler).AllowAnonymous();
app.MapPost("/billing/quote", quoteHandler).AllowAnonymous();
app.MapPost("/api/billing/quote", quoteHandler).AllowAnonymous();

app.Run();

public partial class Program { }
