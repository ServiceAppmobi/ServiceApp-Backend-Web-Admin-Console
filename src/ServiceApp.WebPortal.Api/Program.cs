using ServiceApp.WebPortal.Api;
using ServiceApp.WebPortal.Api.Billing;
using ServiceApp.WebPortal.Api.Crm;
using ServiceApp.WebPortal.Api.Security;
using ServiceApp.WebPortal.Api.Reservations;
using ServiceApp.WebPortal.Api.Notifications;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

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


// Tenant access requires both an operator-verified Cognito-to-CRM identity
// link and a live manager/board relationship in Dynamics CRM.
builder.Services.AddSingleton<ICrmContactIdentityLinkResolver, PostgresCrmContactIdentityLinkResolver>();
builder.Services.AddSingleton<DynamicsCrmManagerMembershipQuery>();
builder.Services.AddSingleton<IDynamicsCrmManagerMembershipCheck>(sp =>
    sp.GetRequiredService<DynamicsCrmManagerMembershipQuery>());
builder.Services.AddSingleton<IDynamicsCrmManagerAccountDirectory>(sp =>
    sp.GetRequiredService<DynamicsCrmManagerMembershipQuery>());
builder.Services.AddSingleton<ITenantMembershipResolver, DynamicsCrmTenantMembershipResolver>();
builder.Services.AddSingleton<TenantContextResolver>();

// Cognito access-token validation is configured independently from the legacy
// same-origin Portal session. Missing/mismatched configuration fails closed:
// no JWT can authenticate until a real Portal User Pool and app client are set.
var cognitoRegion = builder.Configuration["Authentication:Cognito:Region"] ?? "eu-west-2";
var cognitoUserPoolId = builder.Configuration["Authentication:Cognito:UserPoolId"];
var cognitoAppClientId = builder.Configuration["Authentication:Cognito:AppClientId"];
var cognitoConfigured =
    !string.IsNullOrWhiteSpace(cognitoUserPoolId) &&
    !string.IsNullOrWhiteSpace(cognitoAppClientId) &&
    cognitoUserPoolId.StartsWith(cognitoRegion + "_", StringComparison.Ordinal);
var cognitoIssuer = cognitoConfigured
    ? $"https://cognito-idp.{cognitoRegion}.amazonaws.com/{cognitoUserPoolId}"
    : $"https://cognito-idp.{cognitoRegion}.amazonaws.com/UNCONFIGURED";

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = cognitoIssuer;
        options.RequireHttpsMetadata = true;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = cognitoIssuer,
            ValidateAudience = false, // Cognito access tokens use client_id, not aud.
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ClockSkew = TimeSpan.FromMinutes(2)
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                if (!cognitoConfigured ||
                    !CognitoAccessTokenClaims.IsValid(context.Principal, cognitoAppClientId))
                {
                    context.Fail("A valid Cognito access token for this Portal app client is required.");
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("PortalCognitoUser", policy =>
        policy.RequireAuthenticatedUser()
              .RequireAssertion(context =>
                  CognitoAccessTokenClaims.IsValid(context.User, cognitoAppClientId)));
});

builder.Services.AddHttpClient<PortalStripeCatalogService>(client =>
{
    client.BaseAddress = new Uri("https://api.stripe.com/");
});
builder.Services.AddSingleton<CountryPackageEntitlementService>();
builder.Services.AddScoped<PortalReservationStore>();
builder.Services.AddScoped<PortalReservationOutboxStore>();
builder.Services.AddHttpClient<TwilioSmsSender>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
});
builder.Services.AddHttpClient<ExchangeOnlineEmailSender>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
});

var app = builder.Build();

app.UseCors("WebsiteAndPortal");
app.UseAuthentication();
app.UseAuthorization();
app.MapReservationEndpoints();

app.MapGet("/health/live", () => Results.Ok(new
{
    status = "live",
    service = "serviceapp-website-portal-api"
})).AllowAnonymous();

app.MapGet("/health/ready", (IConfiguration configuration) =>
{
    var missing = PortalReadiness.GetMissingConfiguration(configuration);
    return missing.Count == 0
        ? Results.Ok(new { status = "ready", service = "serviceapp-website-portal-api" })
        : Results.Json(
            new { status = "not_ready", service = "serviceapp-website-portal-api", missingConfiguration = missing },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

// Returns only the authenticated manager's CRM account IDs. The Cognito
// subject is mapped server-side; no account IDs are accepted from the client.
app.MapGet("/api/v1/memberships", async (
    System.Security.Claims.ClaimsPrincipal principal,
    ICrmContactIdentityLinkResolver identityLinks,
    IDynamicsCrmManagerAccountDirectory accountDirectory,
    CancellationToken ct) =>
{
    var subject = principal.FindFirst("sub")?.Value;
    if (string.IsNullOrWhiteSpace(subject))
        return Results.Forbid();

    try
    {
        var contactId = await identityLinks.ResolveActiveCrmContactIdAsync(subject, ct);
        if (contactId is null || contactId == Guid.Empty)
            return Results.Forbid();

        var accountIds = await accountDirectory.GetManagerAccountIdsAsync(contactId.Value, ct);
        return Results.Ok(new
        {
            source = "dynamics_crm_manager_memberships",
            memberships = accountIds.Select(id => new { tenantId = id })
        });
    }
    catch (InvalidOperationException)
    {
        return Results.Problem(
            "Portal identity or Dynamics CRM membership integration is not configured.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        // Do not leak Dataverse/Npgsql exception details or connection metadata.
        return Results.Problem(
            "The manager membership service is temporarily unavailable.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization("PortalCognitoUser");

// Resolve a browser-selected tenant only after rechecking the signed-in
// manager's active relationship in Dynamics CRM on this request.
app.MapGet("/api/v1/tenants/{tenantId:guid}/context", async (
    Guid tenantId,
    System.Security.Claims.ClaimsPrincipal principal,
    TenantContextResolver tenantContext,
    CancellationToken ct) =>
{
    try
    {
        var context = await tenantContext.ResolveAsync(principal, tenantId, ct);
        return context is null
            ? Results.Forbid()
            : Results.Ok(new
            {
                tenantId = context.TenantId,
                membershipStatus = "active",
                source = "dynamics_crm_manager_memberships"
            });
    }
    catch (InvalidOperationException)
    {
        return Results.Problem(
            "Portal identity or Dynamics CRM membership integration is not configured.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        // Keep upstream CRM/database errors generic at the HTTP boundary.
        return Results.Problem(
            "The tenant membership service is temporarily unavailable.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}).RequireAuthorization("PortalCognitoUser");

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

// Business endpoints must use .RequireAuthorization("PortalCognitoUser") and
// resolve tenant membership through a trusted CRM identity bridge before access.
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
