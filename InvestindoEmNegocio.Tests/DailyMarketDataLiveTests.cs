using FluentAssertions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Infrastructure.Services;
using Moq;

namespace InvestindoEmNegocio.Tests;

// Execução explícita: IEN_TEST_MARKET_LIVE=1 dotnet test --filter FullyQualifiedName~DailyMarketDataLiveTests
public sealed class DailyMarketDataLiveTests
{
    [MarketDataLiveFact]
    public async Task Cvm_Should_Read_Actual_Published_File()
        => await CheckAsync(new CvmDailyMarketDataSource(Factory()), new() { Symbol = "CVM:00017024000153", ExternalId = "00017024000153" });

    [MarketDataLiveFact]
    public async Task Treasury_Should_Read_Actual_Published_File()
        => await CheckAsync(new TreasuryDailyMarketDataSource(Factory()), new() { Symbol = "TD-SELIC-2027", ExternalId = "Tesouro Selic|2027-03-01" });

    [MarketDataLiveFact]
    public async Task Crypto_Should_Read_Actual_Closed_Candles()
        => await CheckAsync(new CryptoDailyMarketDataSource(Factory()), new() { Symbol = "BTCBRL", ExternalId = "BTCBRL" });

    private static async Task CheckAsync(IDailyMarketDataSource source, DailyMarketInstrument instrument)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var result = await source.FetchAsync([instrument], today, default);
        result.Should().NotBeEmpty();
        result.Should().OnlyContain(p => p.Symbol == instrument.Symbol && p.Currency == "BRL" && p.Close > 0 && p.Date < today);
        result.Max(p => p.Date).Should().BeOnOrAfter(today.AddDays(-10));
    }

    private static IHttpClientFactory Factory()
    {
        var factory = new Mock<IHttpClientFactory>();
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("InvestindoEmNegocio/1.0 (+daily-market-data-validation)");
        factory.Setup(f => f.CreateClient("MarketDaily")).Returns(client);
        return factory.Object;
    }
}

public sealed class MarketDataLiveFactAttribute : FactAttribute
{
    public MarketDataLiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("IEN_TEST_MARKET_LIVE") != "1")
            Skip = "Requer IEN_TEST_MARKET_LIVE=1 para consultar as fontes públicas reais.";
    }
}
