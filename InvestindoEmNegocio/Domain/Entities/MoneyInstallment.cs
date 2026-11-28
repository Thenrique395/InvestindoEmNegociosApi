using InvestindoEmNegocio.Domain.Common;
using InvestindoEmNegocio.Domain.Enums;

namespace InvestindoEmNegocio.Domain.Entities;

public class MoneyInstallment : ISoftDeletable
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid PlanId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid SpaceId { get; private set; }
    public int InstallmentNo { get; private set; }
    public DateOnly DueDate { get; private set; }
    public DateOnly? OriginalDueDate { get; private set; }
    public int? StatementYear { get; private set; }
    public int? StatementMonth { get; private set; }
    public DateOnly? StatementCloseDate { get; private set; }
    public DateOnly? StatementDueDate { get; private set; }
    public decimal Amount { get; private set; }
    public InstallmentStatus Status { get; private set; } = InstallmentStatus.Open;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? DeletedAt { get; private set; }

    private MoneyInstallment() { }

    public MoneyInstallment(
        Guid planId,
        Guid userId,
        Guid spaceId,
        int installmentNo,
        DateOnly dueDate,
        decimal amount,
        DateOnly? originalDueDate = null,
        int? statementYear = null,
        int? statementMonth = null,
        DateOnly? statementCloseDate = null,
        DateOnly? statementDueDate = null)
    {
        PlanId = planId;
        UserId = userId;
        SpaceId = spaceId;
        InstallmentNo = installmentNo;
        DueDate = dueDate;
        OriginalDueDate = originalDueDate;
        StatementYear = statementYear;
        StatementMonth = statementMonth;
        StatementCloseDate = statementCloseDate;
        StatementDueDate = statementDueDate;
        Amount = amount;
    }

    // Edita valor e vencimento de uma única parcela in-place, preservando pagamentos.
    // O status é rederivado pelo serviço a partir dos pagamentos existentes.
    public void Edit(decimal amount, DateOnly dueDate)
    {
        if (amount <= 0)
            throw new ArgumentException("Valor da parcela deve ser maior que zero.");

        Amount = amount;
        DueDate = dueDate;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Preenche o ciclo de fatura de uma parcela que nasceu sem cartão.
    /// Não mexe em vencimento nem em valor: a parcela paga fica como está, só
    /// passa a saber a qual fatura pertence.
    /// </summary>
    public void AssignStatementCycle(int year, int month, DateOnly closeDate, DateOnly dueDate)
    {
        StatementYear = year;
        StatementMonth = month;
        StatementCloseDate = closeDate;
        StatementDueDate = dueDate;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Anticipate(DateOnly dueDate, DateOnly today)
    {
        if (DueDate.Year == today.Year && DueDate.Month == today.Month)
            throw new InvalidOperationException("Não é possível antecipar parcelas do mês atual.");
        // Antecipar é trazer para antes: a data nova precisa ser anterior ao vencimento e não
        // pode cair num mês que já passou (antes aceitava o ano 2000 e datas depois do vencimento).
        if (dueDate >= DueDate)
            throw new InvalidOperationException("A nova data precisa ser anterior ao vencimento atual.");
        if (dueDate < new DateOnly(today.Year, today.Month, 1))
            throw new InvalidOperationException("Não é possível antecipar para um mês que já passou.");

        if (OriginalDueDate is null)
            OriginalDueDate = DueDate;

        DueDate = dueDate;
        Status = InstallmentStatus.Anticipated;
        UpdatedAt = DateTime.UtcNow;
    }

    public void RefreshPaymentStatus(decimal totalPaid)
    {
        if (totalPaid <= 0)
            Status = InstallmentStatus.Open;
        else if (totalPaid < Amount)
            Status = InstallmentStatus.PartiallyPaid;
        else
            Status = InstallmentStatus.Paid;

        UpdatedAt = DateTime.UtcNow;
    }

    public void RestoreStatus(InstallmentStatus status)
    {
        Status = status;
        UpdatedAt = DateTime.UtcNow;
    }

    internal void RestoreCreatedAt(DateTime createdAt)
    {
        CreatedAt = createdAt.Kind == DateTimeKind.Utc
            ? createdAt
            : DateTime.SpecifyKind(createdAt, DateTimeKind.Utc);
    }

    public void MarkDeleted(DateTime nowUtc)
    {
        DeletedAt = nowUtc;
        UpdatedAt = nowUtc;
    }
}
