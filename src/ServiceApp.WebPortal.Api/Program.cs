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
builder.Services.AddHttpClient<PortalStripeCatalogService>();

var app = builder.Build();

app.UseCors("WebsiteAndPortal");

app.MapGet("/health/live", () => Results.Ok(new
{
    status = "live",
    service = "serviceapp-website-portal-api"
})).AllowAnonymous();

app.MapHealthChecks("/health/ready").AllowAnonymous();

// Public, read-only catalogue data only. Stripe credentials remain server-side.
app.MapGet("/billing/catalog", async (PortalStripeCatalogService catalog, CancellationToken ct) =>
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
}).AllowAnonymous();

app.MapPost("/billing/quote", async (PortalStripeQuoteRequest request, PortalStripeCatalogService catalog, CancellationToken ct) =>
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
}).AllowAnonymous();

app.Run();

public partial class Program { }
