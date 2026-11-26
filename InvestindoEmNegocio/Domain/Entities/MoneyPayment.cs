using InvestindoEmNegocio.Domain.Common;

namespace InvestindoEmNegocio.Domain.Entities;

public class MoneyPayment : ISoftDeletable
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid InstallmentId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid SpaceId { get; private set; }
    public DateTime PaidAt { get; private set; }
    public decimal PaidAmount { get; private set; }
    public int? MethodId { get; private set; }
    public Guid? AccountId { get; private set; }
    public string? Note { get; private set; }
    public string? ReceiptUrl { get; private set; }
    /// <summary>
    /// Chave enviada pelo cliente para que repetir a mesma requisição (duplo clique, retry de
    /// rede) não gere um segundo pagamento. Única por usuário; nula em pagamentos antigos,
    /// estornos e importações.
    /// </summary>
    public string? IdempotencyKey { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? DeletedAt { get; private set; }

    private MoneyPayment() { }

    public MoneyPayment(Guid installmentId, Guid userId, Guid spaceId, DateTime paidAt, decimal paidAmount, int? methodId = null, string? note = null, Guid? accountId = null, string? idempotencyKey = null)
    {
        if (idempotencyKey is { Length: > 120 })
            throw new ArgumentException("Chave de idempotência deve ter no máximo 120 caracteres.");
        IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        InstallmentId = installmentId;
        UserId = userId;
        SpaceId = spaceId;
        PaidAt = paidAt.Kind == DateTimeKind.Utc ? paidAt : DateTime.SpecifyKind(paidAt, DateTimeKind.Utc);
        PaidAmount = paidAmount;
        MethodId = methodId;
        AccountId = accountId;
        Note = note;
    }

    public void MarkDeleted(DateTime nowUtc) => DeletedAt = nowUtc;

    public void AttachReceipt(string url) => ReceiptUrl = url;
}
