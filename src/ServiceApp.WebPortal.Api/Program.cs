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

// Read-only pricing data is safe to expose; Stripe credentials stay server-side.
// Both paths are mapped because the current CloudFront architecture forwards /api/*.
app.MapGet("/billing/catalog", catalogHandler).AllowAnonymous();
app.MapGet("/api/billing/catalog", catalogHandler).AllowAnonymous();
app.MapPost("/billing/quote", quoteHandler).AllowAnonymous();
app.MapPost("/api/billing/quote", quoteHandler).AllowAnonymous();

app.Run();

public partial class Program { }
