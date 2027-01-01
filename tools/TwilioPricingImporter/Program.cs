using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Npgsql;

const string provider = "twilio";
var accountSid = Environment.GetEnvironmentVariable("TWILIO_ACCOUNT_SID");
var authToken = Environment.GetEnvironmentVariable("TWILIO_AUTH_TOKEN");
var connectionString = Environment.GetEnvironmentVariable("PORTAL_PRICING_DB_CONNECTION");
if (string.IsNullOrWhiteSpace(accountSid) || string.IsNullOrWhiteSpace(authToken) ||
    string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("Missing TWILIO_ACCOUNT_SID, TWILIO_AUTH_TOKEN or PORTAL_PRICING_DB_CONNECTION. No data was changed.");
    return 2;
}

var countries = new[]
{
    "AG","AR","BB","BO","BR","BS","BZ","CA","CL","CO","CR","DM","DO","EC",
    "GD","GT","GY","HK","HN","HT","ID","IE","JM","KN","LC","MX","NI","PA",
    "PE","PH","PY","SG","SR","TT","US","UY","VC","VE","VN","ES","GB"
};
var fetchedAt = DateTimeOffset.UtcNow;
var snapshotId = Guid.NewGuid();
var rows = new List<RateRow>();
var payloads = new List<CountryPayload>();

using var http = new HttpClient { BaseAddress = new Uri("https://pricing.twilio.com/") };
var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{accountSid}:{authToken}"));
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", basic);
http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

foreach (var country in countries)
{
    using var response = await http.GetAsync($"v1/Messaging/Countries/{country}");
    if (!response.IsSuccessStatusCode)
        throw new HttpRequestException($"Twilio Pricing API failed for {country}: {(int)response.StatusCode}");
    await using var stream = await response.Content.ReadAsStreamAsync();
    using var doc = await JsonDocument.ParseAsync(stream);
    var root = doc.RootElement;
    var iso = GetString(root, "iso_country")?.ToUpperInvariant();
    if (iso != country) throw new InvalidDataException($"Twilio returned unexpected country for {country}.");
    var currency = GetString(root, "price_unit")?.ToUpperInvariant();
    if (currency is null || currency.Length != 3)
        throw new InvalidDataException($"Twilio did not return a valid price currency for {country}.");

    var countryRows = new List<RateRow>();
    ReadRates(root, "outbound_sms_prices", "outbound", country, currency, countryRows);
    ReadRates(root, "inbound_sms_prices", "inbound", country, currency, countryRows);
    if (countryRows.Count == 0)
        throw new InvalidDataException($"Twilio returned no SMS rates for {country}; snapshot rejected.");
    rows.AddRange(countryRows);
    payloads.Add(new CountryPayload(Guid.NewGuid(), country, currency, doc.RootElement.GetRawText(), countryRows));
}

await using var dataSource = NpgsqlDataSource.Create(connectionString);
await using var connection = await dataSource.OpenConnectionAsync();
await using var transaction = await connection.BeginTransactionAsync();
foreach (var payload in payloads)
{
    await using (var insertSnapshot = new NpgsqlCommand("""
        INSERT INTO portal.provider_rate_snapshots
          (snapshot_id,provider_code,country_code,provider_currency,fetched_at,source_uri,raw_payload,is_complete)
        VALUES (@id,'twilio',@country,@currency,@fetched,
          @uri,@payload::jsonb,true)
        """, connection, transaction))
    {
        insertSnapshot.Parameters.AddWithValue("id", payload.SnapshotId);
        insertSnapshot.Parameters.AddWithValue("country", payload.Country);
        insertSnapshot.Parameters.AddWithValue("currency", payload.Currency);
        insertSnapshot.Parameters.AddWithValue("fetched", fetchedAt);
        insertSnapshot.Parameters.AddWithValue("uri", $"https://pricing.twilio.com/v1/Messaging/Countries/{payload.Country}");
        insertSnapshot.Parameters.AddWithValue("payload", payload.RawJson);
        await insertSnapshot.ExecuteNonQueryAsync();
    }

    foreach (var rate in payload.Rates)
    {
        await using var insertRate = new NpgsqlCommand("""
            INSERT INTO portal.provider_message_rates
              (id,snapshot_id,provider_code,country_code,carrier_name,mcc,mnc,direction,
               number_type,base_price,current_price,provider_currency,fetched_at)
            VALUES (@id,@snapshot,'twilio',@country,@carrier,@mcc,@mnc,@direction,
                    @type,@base,@current,@currency,@fetched)
            """, connection, transaction);
        insertRate.Parameters.AddWithValue("id", Guid.NewGuid());
        insertRate.Parameters.AddWithValue("snapshot", payload.SnapshotId);
        insertRate.Parameters.AddWithValue("country", rate.Country);
        insertRate.Parameters.AddWithValue("carrier", rate.Carrier);
        insertRate.Parameters.AddWithValue("mcc", rate.Mcc);
        insertRate.Parameters.AddWithValue("mnc", rate.Mnc);
        insertRate.Parameters.AddWithValue("direction", rate.Direction);
        insertRate.Parameters.AddWithValue("type", rate.NumberType);
        insertRate.Parameters.AddWithValue("base", rate.BasePrice);
        insertRate.Parameters.AddWithValue("current", rate.CurrentPrice);
        insertRate.Parameters.AddWithValue("currency", rate.Currency);
        insertRate.Parameters.AddWithValue("fetched", fetchedAt);
        await insertRate.ExecuteNonQueryAsync();
    }
}
await transaction.CommitAsync();
Console.WriteLine($"Committed Twilio pricing snapshot {snapshotId} for {payloads.Count} countries and {rows.Count} rate rows at {fetchedAt:O}.");
return 0;

static void ReadRates(JsonElement root, string property, string direction, string country, string currency, List<RateRow> target)
{
    if (!root.TryGetProperty(property, out var groups) || groups.ValueKind != JsonValueKind.Array) return;
    foreach (var group in groups.EnumerateArray())
    {
        var carrier = GetString(group, "carrier") ?? "";
        var mcc = GetString(group, "mcc") ?? "";
        var mnc = GetString(group, "mnc") ?? "";
        if (!group.TryGetProperty("prices", out var prices) || prices.ValueKind != JsonValueKind.Array) continue;
        foreach (var price in prices.EnumerateArray())
        {
            if (!decimal.TryParse(GetString(price, "current_price"), System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var current) ||
                !decimal.TryParse(GetString(price, "base_price"), System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture, out var basePrice))
                throw new InvalidDataException($"Invalid Twilio price value for {country}.");
            var numberType = GetString(price, "number_type");
            if (string.IsNullOrWhiteSpace(numberType)) throw new InvalidDataException($"Missing number type for {country}.");
            target.Add(new RateRow(country, carrier, mcc, mnc, direction, numberType, basePrice, current, currency));
        }
    }
}

static string? GetString(JsonElement element, string property)
{
    if (!element.TryGetProperty(property, out var value)) return null;
    return value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        _ => null
    };
}

sealed record RateRow(string Country, string Carrier, string Mcc, string Mnc, string Direction,
    string NumberType, decimal BasePrice, decimal CurrentPrice, string Currency);
sealed record CountryPayload(Guid SnapshotId, string Country, string Currency, string RawJson, List<RateRow> Rates);
