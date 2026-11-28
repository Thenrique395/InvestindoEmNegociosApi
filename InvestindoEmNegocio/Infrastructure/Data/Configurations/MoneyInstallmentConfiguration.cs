using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InvestindoEmNegocio.Infrastructure.Data.Configurations;

public class MoneyInstallmentConfiguration : IEntityTypeConfiguration<MoneyInstallment>
{
    [Obsolete("Obsolete")]
    public void Configure(EntityTypeBuilder<MoneyInstallment> builder)
    {
        builder.ToTable("money_installments");

        builder.HasKey(i => i.Id);

        builder.Property(i => i.Status)
            .HasConversion<string>()
            .IsRequired();

        builder.Property(i => i.Amount)
            .HasColumnType("numeric(14,2)")
            .IsRequired();

        builder.Property(i => i.DueDate)
            .HasColumnType("date")
            .IsRequired();

        builder.Property(i => i.OriginalDueDate)
            .HasColumnType("date");

        builder.Property(i => i.StatementCloseDate)
            .HasColumnType("date");

        builder.Property(i => i.StatementDueDate)
            .HasColumnType("date");

        builder.Property(i => i.CreatedAt).IsRequired();
        // Controle otimista: pagamento, estorno e antecipação sempre mudam UpdatedAt. Duas gravações
        // simultâneas na mesma parcela (ex.: dois pagamentos com chaves diferentes) não passam mais
        // juntas — a segunda falha e vira 409, em vez de pagar além do valor.
        builder.Property(i => i.UpdatedAt).IsRequired().IsConcurrencyToken();
        builder.Property(i => i.DeletedAt);

        builder.Property(i => i.SpaceId).IsRequired();

        builder.HasIndex(i => new { i.UserId, i.DueDate });
        builder.HasIndex(i => new { i.UserId, i.SpaceId, i.DueDate });
        builder.HasIndex(i => new { i.PlanId, i.DueDate });

        builder.HasOne<MoneyPlan>()
            .WithMany()
            .HasForeignKey(i => i.PlanId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasCheckConstraint("ck_installment_no_positive", "\"InstallmentNo\" >= 1");
        builder.HasCheckConstraint("ck_installment_amount_positive", "\"Amount\" > 0");

        builder.HasIndex(i => new { i.PlanId, i.InstallmentNo }).IsUnique();

        builder.HasQueryFilter(i => i.DeletedAt == null);
    }
}
