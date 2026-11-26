namespace InvestindoEmNegocio.Application.DTOs;

/// <param name="PayRemaining">
/// "Quitar": a API calcula o saldo em aberto (valor da parcela − já pago) e ignora
/// <paramref name="PaidAmount"/>. É o que as ações "marcar como paga/recebida" usam, para que
/// uma parcela de 1.000 com 400 já pagos baixe só 600 (COR-2).
/// </param>
/// <param name="IdempotencyKey">
/// Repetir a requisição com a mesma chave não cria outro pagamento (COR-2b). Também aceita
/// o header <c>Idempotency-Key</c>, que tem prioridade.
/// </param>
public record PaymentRequest(DateTime PaidAt, decimal PaidAmount, int? MethodId = null, string? Note = null, Guid? AccountId = null, bool PayRemaining = false, string? IdempotencyKey = null);
