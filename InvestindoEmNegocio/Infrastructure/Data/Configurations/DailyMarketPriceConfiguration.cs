using InvestindoEmNegocio.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InvestindoEmNegocio.Infrastructure.Data.Configurations;

public sealed class DailyMarketPriceConfiguration : IEntityTypeConfiguration<DailyMarketPrice>
{
    public void Configure(EntityTypeBuilder<DailyMarketPrice> builder)
    {
        builder.ToTable("daily_market_prices");
        builder.HasKey(x => new { x.Symbol, x.Date });
        builder.Property(x => x.Symbol).HasMaxLength(200);
        builder.Property(x => x.Date).HasColumnType("date");
        builder.Property(x => x.Close).HasPrecision(28, 12);
        builder.Property(x => x.Currency).HasMaxLength(10).IsRequired();
        builder.Property(x => x.Source).HasMaxLength(100).IsRequired();
        builder.Property(x => x.CollectedAtUtc).IsRequired();
    }
}
