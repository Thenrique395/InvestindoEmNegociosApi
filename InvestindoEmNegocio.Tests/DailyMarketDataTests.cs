using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using InvestindoEmNegocio.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace InvestindoEmNegocio.Tests;

public class DailyMarketDataTests
{
    private static readonly DateOnly Today = new(2026, 11, 26);

    [Theory]
    [InlineData("PETR4", InvestmentType.ACOES, "BRL", "PETR4")]
    [InlineData("HGLG11 - FII", InvestmentType.FUNDOS, "BRL", "HGLG11")]
    [InlineData("BTC", InvestmentType.CRIPTO, "BRL", "BTCBRL")]
    [InlineData("BTC", InvestmentType.CRIPTO, "USD", "BTCUSD")]
    [InlineData("00.017.024/0001-53", InvestmentType.FUNDOS, "BRL", "CVM:00017024000153")]
    [InlineData("PETR4", InvestmentType.ACOES, "USD", null)]
    [InlineData("XPETR4INVALIDO", InvestmentType.ACOES, "BRL", null)]
    [InlineData("CDB 100% CDI", InvestmentType.RF, "BRL", null)]
    [InlineData("Casa", InvestmentType.IMOVEL, "BRL", null)]
    public void Resolve_Should_Not_Guess_Unsupported_Assets(string asset, InvestmentType type, string currency, string? expected)
        => (new DailyMarketDataOptions().Resolve(asset, type, currency)?.Symbol).Should().Be(expected);

    [Fact]
    public void B3_Should_Parse_Close_And_Quotation_Factor_And_Ignore_Other_Markets()
    {
        var chars = new string(' ', 245).ToCharArray();
        void Write(int offset, string value) => value.CopyTo(0, chars, offset, value.Length);
        Write(0, "01"); Write(2, "20261125"); Write(12, "PETR4       "); Write(24, "010");
        Write(52, "R$  "); Write(108, "0000000035500"); Write(210, "0000010");
        var tracked = new Dictionary<string, DailyMarketInstrument> { ["PETR4"] = new() { Symbol = "PETR4" } };
        var price = B3DailyMarketDataSource.ParseLine(new string(chars), tracked);
        price!.Close.Should().Be(35.50m);
        price.Date.Should().Be(Today.AddDays(-1));
        Write(24, "020");
        B3DailyMarketDataSource.ParseLine(new string(chars), tracked).Should().BeNull();
        Write(24, "010"); Write(210, "0000000");
        B3DailyMarketDataSource.ParseLine(new string(chars), tracked).Should().BeNull();
    }

    [Fact]
    public void Cvm_Should_Select_Exact_Subclass_And_Preserve_Precision()
    {
        using var stream = Csv("CNPJ_FUNDO_CLASSE;ID_SUBCLASSE;DT_COMPTC;VL_QUOTA\n00.017.024/0001-53;A;2026-11-25;45.360755300123\n00.017.024/0001-53;B;2026-11-25;90.0\n00.017.024/0001-53;A;2026-11-26;46.0\n");
        var tracked = new Dictionary<string, DailyMarketInstrument> { ["00017024000153|A"] = new() { Symbol = "FUNDO-A" } };
        var result = CvmDailyMarketDataSource.ParseCsv(stream, tracked, Today, default);
        result.Should().ContainSingle().Which.Close.Should().Be(45.360755300123m);
    }

    [Fact]
    public void Cvm_Should_Not_Choose_An_Arbitrary_Subclass_For_An_Unqualified_Cnpj()
    {
        using var stream = Csv("CNPJ_FUNDO_CLASSE;ID_SUBCLASSE;DT_COMPTC;VL_QUOTA\n00.017.024/0001-53;A;2026-11-25;45.3\n");
        var tracked = new Dictionary<string, DailyMarketInstrument> { ["00017024000153"] = new() { Symbol = "FUNDO" } };
        CvmDailyMarketDataSource.ParseCsv(stream, tracked, Today, default).Should().BeEmpty();
    }

    [Fact]
    public void Treasury_Should_Select_Sale_Price_And_Exact_Maturity()
    {
        using var stream = Csv("Tipo Titulo;Data Vencimento;Data Base;PU Compra Manha;PU Venda Manha\nTesouro Selic;01/03/2027;25/11/2026;20374,84;20363,87\nTesouro Selic;01/03/2029;25/11/2026;21000,00;20900,00\n");
        var tracked = new Dictionary<string, DailyMarketInstrument> { ["Tesouro Selic|2027-03-01"] = new() { Symbol = "TD2027" } };
        TreasuryDailyMarketDataSource.ParseCsv(stream, tracked, Today, default).Should().ContainSingle().Which.Close.Should().Be(20363.87m);
    }

    [Fact]
    public async Task Crypto_Should_Exclude_Open_Candle_And_Check_Quote_Currency()
    {
        var yesterday = new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var today = yesterday + 86400000;
        var factory = Factory(request => request.RequestUri!.AbsolutePath.EndsWith("exchangeInfo")
            ? "{\"symbols\":[{\"quoteAsset\":\"BRL\"}]}"
            : $"[[{yesterday},\"1\",\"2\",\"1\",\"350000.12\"],[{today},\"1\",\"2\",\"1\",\"360000\"]]");
        var source = new CryptoDailyMarketDataSource(factory);
        var prices = await source.FetchAsync([new() { Symbol = "BTCBRL", ExternalId = "BTCBRL" }], Today, default);
        prices.Should().ContainSingle().Which.Close.Should().Be(350000.12m);
        await source.Invoking(s => s.FetchAsync([new() { Symbol = "BTCUSD", ExternalId = "BTCUSDT", Currency = "USD" }], Today, default))
            .Should().ThrowAsync<InvalidDataException>();
    }

    [Fact]
    public async Task Repository_Should_Upsert_Corrections_Idempotently_And_Provider_Should_Keep_Last_Date()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new InvestDbContext(new DbContextOptionsBuilder<InvestDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        var repo = new DailyMarketPriceRepository(db);
        DailyMarketPrice Price(DateOnly date, decimal price) => new("PETR4", date, price, "BRL", "B3 COTAHIST");
        var first = Price(Today.AddDays(-2), 30);
        (await repo.UpsertAsync([first], default)).Should().Be(1);
        (await repo.UpsertAsync([first], default)).Should().Be(0);
        (await repo.UpsertAsync([Price(Today.AddDays(-2), 32), Price(Today.AddDays(-1), 35)], default)).Should().Be(2);
        var provider = new DailyMarketDataProvider(repo, TimeProvider.System);
        var quote = await provider.GetQuoteAsync("PETR4");
        quote.Price.Should().Be(35);
        quote.LastUpdatedUtc.Should().Be(new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero));
        quote.ChangePercent.Should().Be(9.375m);
        (await db.DailyMarketPrices.CountAsync()).Should().Be(2);
        var history = await provider.GetHistoryAsync("PETR4", "5y");
        history.Points.Should().HaveCount(2);
        var unavailable = await provider.GetQuoteAsync("MISSING");
        unavailable.Price.Should().BeNull(); unavailable.LastUpdatedUtc.Should().BeNull();
    }

    [Fact]
    public async Task Robot_Should_Not_Contact_Sources_When_Module_Is_Disabled()
    {
        var repo = new Mock<IDailyMarketPriceRepository>(MockBehavior.Strict);
        var source = new Mock<IDailyMarketDataSource>(MockBehavior.Strict);
        var robot = Robot(repo.Object, [source.Object], new() { Disabled = ["investments"] });
        (await robot.RunAsync()).ZeroItemsReasonCode.Should().Be("MODULE_DISABLED");
        repo.VerifyNoOtherCalls(); source.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Robot_Should_Persist_Healthy_Source_And_Report_Partial_Failure()
    {
        var repo = new Mock<IDailyMarketPriceRepository>();
        repo.Setup(r => r.ListTrackedAssetsAsync(default)).ReturnsAsync(new[] { new TrackedInvestmentAsset("CVM Fund", InvestmentType.FUNDOS, "BRL"), new TrackedInvestmentAsset("TD", InvestmentType.RF, "BRL") });
        repo.Setup(r => r.UpsertAsync(It.IsAny<IReadOnlyCollection<DailyMarketPrice>>(), default)).ReturnsAsync(1);
        var failed = new Mock<IDailyMarketDataSource>(); failed.SetupGet(s => s.Name).Returns("cvm");
        failed.Setup(s => s.FetchAsync(It.IsAny<IReadOnlyCollection<DailyMarketInstrument>>(), It.IsAny<DateOnly>(), default)).ThrowsAsync(new HttpRequestException("offline"));
        var good = new Mock<IDailyMarketDataSource>(); good.SetupGet(s => s.Name).Returns("treasury");
        good.Setup(s => s.FetchAsync(It.IsAny<IReadOnlyCollection<DailyMarketInstrument>>(), It.IsAny<DateOnly>(), default))
            .ReturnsAsync(new[] { new DailyMarketPrice("TD", Today.AddDays(-1), 100, "BRL", "Tesouro") });
        var options = new DailyMarketDataOptions { Instruments = [new() { Asset = "CVM Fund", Symbol = "CVM", Source = "cvm" }, new() { Asset = "TD", Symbol = "TD", Source = "treasury" }] };
        var sut = Robot(repo.Object, [failed.Object, good.Object], new(), options);
        await sut.Invoking(s => s.RunAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*cvm*1 cotações*");
        repo.Verify(r => r.UpsertAsync(It.IsAny<IReadOnlyCollection<DailyMarketPrice>>(), default), Times.Once);
    }

    [Fact]
    public async Task Enrichment_Should_Not_Mix_Currencies_And_Should_Expose_Price_Date()
    {
        var market = new Mock<IMarketDataService>();
        market.Setup(s => s.GetSnapshotsAsync(It.IsAny<IReadOnlyCollection<string>>(), default)).ReturnsAsync(
            new Dictionary<string, MarketSnapshotResponse> { ["BTCBRL"] = new("BTCBRL", 350000, null, "BRL", null, null, new DateTimeOffset(2026, 11, 25, 0, 0, 0, TimeSpan.Zero), "Binance", false, "Diário"),
                ["BTCUSD"] = new("BTCUSD", 100, null, "BRL", null, null, null, "wrong-currency", false, "Diário") });
        var sut = new InvestmentMarketEnrichmentService(market.Object, NullLogger<InvestmentMarketEnrichmentService>.Instance);
        var position = new InvestmentPositionDto(Guid.NewGuid(), InvestmentType.CRIPTO, "BTC", 1, 300000, Today, "", "", null, []);
        var result = await sut.EnrichWithMarketAsync([position]);
        result[0].MarketAsOf.Should().Be(Today.AddDays(-1)); result[0].MarketPrice.Should().Be(350000);
        result = await sut.EnrichWithMarketAsync([position with { Currency = "USD" }]);
        result[0].MarketPrice.Should().BeNull();
    }

    [Fact]
    public async Task Robot_Should_Not_Let_One_Invalid_Crypto_Pair_Block_Other_Pairs()
    {
        var repo = new Mock<IDailyMarketPriceRepository>();
        repo.Setup(r => r.ListTrackedAssetsAsync(default)).ReturnsAsync(new[] {
            new TrackedInvestmentAsset("BTC", InvestmentType.CRIPTO, "BRL"),
            new TrackedInvestmentAsset("XYZ", InvestmentType.CRIPTO, "BRL") });
        repo.Setup(r => r.UpsertAsync(It.IsAny<IReadOnlyCollection<DailyMarketPrice>>(), default)).ReturnsAsync(1);
        var source = new Mock<IDailyMarketDataSource>(); source.SetupGet(s => s.Name).Returns("crypto");
        source.Setup(s => s.FetchAsync(It.Is<IReadOnlyCollection<DailyMarketInstrument>>(i => i.Single().Symbol == "BTCBRL"), It.IsAny<DateOnly>(), default))
            .ReturnsAsync(new[] { new DailyMarketPrice("BTCBRL", Today.AddDays(-1), 350000, "BRL", "Binance") });
        source.Setup(s => s.FetchAsync(It.Is<IReadOnlyCollection<DailyMarketInstrument>>(i => i.Single().Symbol == "XYZBRL"), It.IsAny<DateOnly>(), default))
            .ThrowsAsync(new HttpRequestException("unknown pair"));
        var sut = Robot(repo.Object, [source.Object], new(), new() { CryptoEnabled = true });
        await sut.Invoking(s => s.RunAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*crypto*1 cotações*");
        repo.Verify(r => r.UpsertAsync(It.IsAny<IReadOnlyCollection<DailyMarketPrice>>(), default), Times.Once);
    }

    private static MemoryStream Csv(string content) => new(Encoding.UTF8.GetBytes(content));
    private static IHttpClientFactory Factory(Func<HttpRequestMessage, string> respond)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("MarketDaily")).Returns(new HttpClient(new Handler(respond)));
        return factory.Object;
    }
    private sealed class Handler(Func<HttpRequestMessage, string> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request)) });
    }
    private static DailyMarketPriceRobotTask Robot(IDailyMarketPriceRepository repo, IEnumerable<IDailyMarketDataSource> sources, ModulesOptions modules, DailyMarketDataOptions? options = null)
    {
        var monitor = new Mock<IOptionsMonitor<ModulesOptions>>(); monitor.SetupGet(m => m.CurrentValue).Returns(modules);
        return new(repo, sources, Options.Create(options ?? new()), monitor.Object, TimeProvider.System, NullLogger<DailyMarketPriceRobotTask>.Instance);
    }
}
