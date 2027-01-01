using ServiceApp.WebPortal.Api.Pricing;
using Xunit;

namespace ServiceApp.WebPortal.Api.Tests;

public sealed class TwilioSmsCsvParserTests
{
    [Fact]
    public void Parses_country_and_carrier_rows_with_quoted_commas()
    {
        const string csv = """
            Country,Country Code,Currency,Number Type,Carrier,MCC,MNC,Outbound SMS Price
            Spain,ES,USD,International Numbers,Carrier One,214,01,0.0875
            "Korea, Republic of",KR,USD,Mobile,Carrier Two,450,08,0.0123
            """;

        var rows = TwilioSmsCsvParser.Parse(csv);

        Assert.Equal(2, rows.Count);
        Assert.Equal("ES", rows[0].CountryCode);
        Assert.Equal(0.0875m, rows[0].OutboundSmsPrice);
        Assert.Equal("Korea, Republic of", rows[1].CountryName);
        Assert.Equal("450", rows[1].Mcc);
        Assert.Equal("USD", rows[1].CurrencyCode);
    }

    [Fact]
    public void Uses_configured_default_currency_when_feed_omits_currency_column()
    {
        const string csv = """
            Country,Country Code,Outbound SMS Price
            Spain,ES,0.0875
            Brazil,BR,0.0599
            """;

        var rows = TwilioSmsCsvParser.Parse(csv, "EUR");

        Assert.All(rows, row => Assert.Equal("EUR", row.CurrencyCode));
    }

    [Fact]
    public void Rejects_unknown_csv_schema_instead_of_importing_bad_data()
    {
        const string csv = """
            Country,ISO,Message Price
            Spain,ES,0.08
            """;

        Assert.Throws<InvalidDataException>(() => TwilioSmsCsvParser.Parse(csv));
    }

    [Fact]
    public void Rejects_invalid_country_codes_and_malformed_prices()
    {
        const string invalidCountry = """
            Country,Country Code,Outbound SMS Price
            Spain,ESP,0.08
            """;
        const string invalidPrice = """
            Country,Country Code,Outbound SMS Price
            Spain,ES,not-a-price
            """;

        Assert.Throws<InvalidDataException>(() => TwilioSmsCsvParser.Parse(invalidCountry));
        Assert.Throws<InvalidDataException>(() => TwilioSmsCsvParser.Parse(invalidPrice));
    }
}
