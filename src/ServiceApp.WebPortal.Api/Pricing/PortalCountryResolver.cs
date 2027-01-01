using System.Security.Claims;

namespace ServiceApp.WebPortal.Api.Pricing;

public sealed record PortalCountryResolution(string CountryCode, string CurrencyCode, string Source);

/// <summary>
/// Resolves display country without trusting browser-supplied tenant identifiers.
/// A verified tenant-country claim always wins; otherwise a deliberate country
/// cookie wins over CloudFront's country header for public website visitors.
/// </summary>
public sealed class PortalCountryResolver(IConfiguration configuration)
{
    public const string CountryCookieName = "serviceapp_country";
    private readonly string _defaultCountry = NormalizeCountry(configuration["Pricing:DefaultCountry"]) ?? "ZZ";

    public PortalCountryResolution Resolve(HttpContext context, string? explicitCountryCode = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        var tenantCountry = NormalizeCountry(
            context.User.FindFirstValue("portal_country") ??
            context.User.FindFirstValue("community_country"));

        if (tenantCountry is not null)
            return Build(tenantCountry, "tenant");

        if (context.Request.Cookies.TryGetValue(CountryCookieName, out var selected))
        {
            var manualCountry = NormalizeCountry(selected);
            if (manualCountry is not null)
                return Build(manualCountry, "manual");
        }

        var explicitCountry = NormalizeCountry(explicitCountryCode);
        if (explicitCountry is not null)
            return Build(explicitCountry, "explicit");

        // CloudFront must explicitly forward this managed viewer-country header.
        // Do not accept arbitrary X-Country / query-string values as geolocation.
        var geoCountry = NormalizeCountry(
            context.Request.Headers["CloudFront-Viewer-Country"].FirstOrDefault() ??
            context.Request.Headers["CF-IPCountry"].FirstOrDefault());

        return geoCountry is not null
            ? Build(geoCountry, "geoip")
            : Build(_defaultCountry, "default");
    }

    public PortalCountryResolution ResolveSelectedCountry(string countryCode)
    {
        var normalized = NormalizeCountry(countryCode);
        if (normalized is null)
            throw new ArgumentException("A valid two-letter ISO country code is required.", nameof(countryCode));
        return Build(normalized, "manual");
    }

    public string? CurrencyCodeForCountry(string countryCode)
    {
        var normalized = NormalizeCountry(countryCode);
        return normalized is null ? null : Build(normalized, "pricing-sync").CurrencyCode;
    }

    public static string? NormalizeCountry(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().ToUpperInvariant();
        return normalized.Length == 2 && normalized.All(c => c is >= 'A' and <= 'Z')
            ? normalized
            : null;
    }

    private PortalCountryResolution Build(string country, string source)
    {
        var configuredCurrency = configuration[$"Pricing:CountryCurrencies:{country}"];
        var currency = NormalizeCurrency(configuredCurrency) ?? CountryCurrencyMap.GetValueOrDefault(country) ??
            NormalizeCurrency(configuration["Pricing:DefaultCurrency"]) ?? string.Empty;
        return new PortalCountryResolution(country, currency, source);
    }

    private static string? NormalizeCurrency(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().ToUpperInvariant();
        return normalized.Length == 3 && normalized.All(c => c is >= 'A' and <= 'Z')
            ? normalized
            : null;
    }

    private static readonly IReadOnlyDictionary<string, string> CountryCurrencyMap =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ES"] = "EUR", ["IE"] = "EUR", ["PT"] = "EUR", ["PL"] = "PLN", ["FR"] = "EUR",
            ["DE"] = "EUR", ["IT"] = "EUR", ["NL"] = "EUR", ["BE"] = "EUR",
            ["AT"] = "EUR", ["FI"] = "EUR", ["GR"] = "EUR", ["BR"] = "BRL",
            ["MX"] = "MXN", ["US"] = "USD", ["GB"] = "GBP", ["CA"] = "CAD",
            ["BZ"] = "BZD", ["CR"] = "CRC", ["SV"] = "USD", ["GT"] = "GTQ",
            ["HN"] = "HNL", ["NI"] = "NIO", ["PA"] = "USD", ["AG"] = "XCD",
            ["BS"] = "BSD", ["BB"] = "BBD", ["DM"] = "XCD", ["DO"] = "DOP",
            ["GD"] = "XCD", ["HT"] = "HTG", ["JM"] = "JMD", ["KN"] = "XCD",
            ["LC"] = "XCD", ["VC"] = "XCD", ["TT"] = "TTD", ["AR"] = "ARS",
            ["BO"] = "BOB", ["CL"] = "CLP", ["CO"] = "COP", ["EC"] = "USD",
            ["GY"] = "GYD", ["PY"] = "PYG", ["PE"] = "PEN", ["SR"] = "SRD",
            ["UY"] = "UYU", ["VE"] = "VES", ["SG"] = "SGD", ["HK"] = "HKD",
            ["PH"] = "PHP", ["VN"] = "VND", ["ID"] = "IDR"
        };
}
