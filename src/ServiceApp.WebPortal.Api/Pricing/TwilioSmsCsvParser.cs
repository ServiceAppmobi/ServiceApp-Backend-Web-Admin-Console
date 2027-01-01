using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ServiceApp.WebPortal.Api.Pricing;

public sealed record TwilioSmsRateRow(
    int SourceRowNumber,
    string CountryCode,
    string CountryName,
    string CurrencyCode,
    string? NumberType,
    string? CarrierName,
    string? Mcc,
    string? Mnc,
    decimal OutboundSmsPrice,
    string RawRecordJson);

/// <summary>
/// Strict, header-driven parser for Twilio's public SMS pricing CSV.
/// Unknown CSV layouts fail closed; raw provider rows are retained for audit.
/// </summary>
public static class TwilioSmsCsvParser
{
    private static readonly string[] CountryHeaders = ["country", "countryname", "destinationcountry"];
    private static readonly string[] CountryCodeHeaders = ["countrycode", "isocountry", "isocountrycode", "countryiso"];
    private static readonly string[] CurrencyHeaders = ["currency", "currencycode", "priceunit", "pricecurrency"];
    private static readonly string[] OutboundHeaders = ["outboundsmsprice", "outboundsms", "smsoutbound", "smsoutboundprice"];
    private static readonly string[] NumberTypeHeaders = ["numbertype", "sendertype", "phonenumbertype"];
    private static readonly string[] CarrierHeaders = ["carrier", "carriername"];
    private static readonly string[] MccHeaders = ["mcc", "mobilecountrycode"];
    private static readonly string[] MncHeaders = ["mnc", "mobilenetworkcode"];

    public static IReadOnlyList<TwilioSmsRateRow> Parse(string csv, string defaultCurrency = "USD")
    {
        if (string.IsNullOrWhiteSpace(csv))
            throw new InvalidDataException("Twilio pricing CSV is empty.");

        var fallbackCurrency = NormalizeCurrency(defaultCurrency);
        var records = ReadCsvRecords(csv).ToArray();
        if (records.Length < 2)
            throw new InvalidDataException("Twilio pricing CSV contains no data rows.");

        var headers = records[0].Select(NormalizeHeader).ToArray();
        var countryIndex = FindHeader(headers, CountryHeaders);
        var countryCodeIndex = FindHeader(headers, CountryCodeHeaders);
        var outboundIndex = FindHeader(headers, OutboundHeaders);
        var currencyIndex = FindHeader(headers, CurrencyHeaders);
        var numberTypeIndex = FindHeader(headers, NumberTypeHeaders);
        var carrierIndex = FindHeader(headers, CarrierHeaders);
        var mccIndex = FindHeader(headers, MccHeaders);
        var mncIndex = FindHeader(headers, MncHeaders);

        if (countryIndex < 0 || countryCodeIndex < 0 || outboundIndex < 0)
            throw new InvalidDataException(
                "Unsupported Twilio CSV schema: Country, Country Code and Outbound SMS Price columns are required.");

        var result = new List<TwilioSmsRateRow>();
        for (var i = 1; i < records.Length; i++)
        {
            var fields = records[i];
            if (fields.All(string.IsNullOrWhiteSpace)) continue;
            if (fields.Length != headers.Length)
                throw new InvalidDataException($"Twilio CSV row {i + 1} has {fields.Length} columns; expected {headers.Length}.");

            var country = Get(fields, countryIndex);
            var countryCode = Get(fields, countryCodeIndex).ToUpperInvariant();
            if (countryCode.Length != 2 || countryCode.Any(c => c is < 'A' or > 'Z'))
                throw new InvalidDataException($"Twilio CSV row {i + 1} contains an invalid ISO country code.");

            var rawPrice = Get(fields, outboundIndex);
            if (!TryParsePrice(rawPrice, out var outboundPrice))
                throw new InvalidDataException($"Twilio CSV row {i + 1} has an invalid outbound SMS price.");

            var currency = currencyIndex >= 0
                ? NormalizeCurrency(Get(fields, currencyIndex))
                : fallbackCurrency;
            var raw = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var h = 0; h < headers.Length; h++)
                raw[records[0][h]] = fields[h];

            result.Add(new TwilioSmsRateRow(
                i + 1,
                countryCode,
                country,
                currency,
                Optional(fields, numberTypeIndex),
                Optional(fields, carrierIndex),
                Optional(fields, mccIndex),
                Optional(fields, mncIndex),
                outboundPrice,
                JsonSerializer.Serialize(raw)));
        }

        if (result.Count == 0)
            throw new InvalidDataException("Twilio pricing CSV contained no valid outbound SMS price rows.");

        return result;
    }

    private static IEnumerable<string[]> ReadCsvRecords(string input)
    {
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < input.Length; i++)
        {
            var ch = input[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < input.Length && input[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (ch == '"') quoted = false;
                else field.Append(ch);
                continue;
            }

            if (ch == '"' && field.Length == 0) quoted = true;
            else if (ch == ',')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < input.Length && input[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Clear();
                yield return row.ToArray();
                row.Clear();
            }
            else field.Append(ch);
        }

        if (quoted) throw new InvalidDataException("Twilio pricing CSV contains an unterminated quoted field.");
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            yield return row.ToArray();
        }
    }

    private static string NormalizeHeader(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static int FindHeader(string[] headers, IEnumerable<string> aliases)
    {
        var accepted = aliases.ToHashSet(StringComparer.Ordinal);
        return Array.FindIndex(headers, accepted.Contains);
    }

    private static string Get(string[] fields, int index) => fields[index].Trim();

    private static string? Optional(string[] fields, int index) =>
        index >= 0 && !string.IsNullOrWhiteSpace(fields[index]) ? fields[index].Trim() : null;

    private static string NormalizeCurrency(string value)
    {
        var currency = value.Trim().ToUpperInvariant();
        if (currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z'))
            throw new InvalidDataException("Twilio CSV currency must be an ISO 4217 three-letter code.");
        return currency;
    }

    private static bool TryParsePrice(string value, out decimal price)
    {
        var cleaned = value.Trim().Replace("$", "").Replace("€", "")
            .Replace("£", "").Replace("USD", "", StringComparison.OrdinalIgnoreCase)
            .Replace("EUR", "", StringComparison.OrdinalIgnoreCase)
            .Replace("GBP", "", StringComparison.OrdinalIgnoreCase).Trim();
        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out price)
               && price >= 0;
    }
}
