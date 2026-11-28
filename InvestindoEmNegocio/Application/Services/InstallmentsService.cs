using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Common;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace InvestindoEmNegocio.Application.Services;

public class InstallmentsService(
    IMoneyInstallmentRepository installmentRepository,
    IMoneyPaymentRepository paymentRepository,
    IMoneyPlanRepository planRepository,
    IUserRepository userRepository,
    IAccountRepository accountRepository,
    IAccountTransactionRepository accountTransactionRepository,
    IReceiptStorageService receiptStorageService,
    IPlanHistoryService planHistoryService,
    ILogger<InstallmentsService> logger)
    : IInstallmentsService
{
    private readonly ILogger<InstallmentsService> _logger = logger;
    public async Task<IReadOnlyList<InstallmentResponse>> ListAsync(Guid userId, InstallmentStatus? status, DateOnly? from, DateOnly? to, MoneyType? type, CancellationToken cancellationToken = default)
    {
        var data = await installmentRepository.ListByUserAsync(userId, status, from, to, type, cancellationToken);
        return data.Select(i => new InstallmentResponse(
            i.Id,
            i.PlanId,
            i.InstallmentNo,
            i.DueDate,
            i.Amount,
            i.Status,
            i.StatementYear,
            i.StatementMonth,
            i.StatementCloseDate,
            i.StatementDueDate,
            FormatStatementReference(i.StatementYear, i.StatementMonth))).ToList();
    }

    public async Task<IReadOnlyList<InstallmentPaymentResponse>?> ListPaymentsAsync(Guid userId, Guid installmentId, CancellationToken cancellationToken = default)
    {
        var installment = await installmentRepository.GetByIdAsync(installmentId, cancellationToken);
        if (installment is null || installment.UserId != userId) return null;

        var payments = await paymentRepository.ListByInstallmentIdAsync(installmentId, cancellationToken);
        if (payments.Count == 0) return [];

        var positivePaymentIds = payments
            .Where(p => p.PaidAmount > 0)
            .Select(p => p.Id)
            .ToList();

        var reversals = await accountTransactionRepository.ListBySourceAsync(
            userId,
            AccountTransactionSourceTypes.InstallmentPaymentReversal,
            positivePaymentIds,
            cancellationToken) ?? [];
        var reversedIds = reversals
            .Select(r => r.SourceId)
            .Distinct()
            .ToHashSet();

        return payments
            .OrderByDescending(p => p.PaidAt)
            .Select(p =>
            {
                var isReversal = p.PaidAmount < 0;
                var canReverse = p.PaidAmount > 0 && !reversedIds.Contains(p.Id);
                return new InstallmentPaymentResponse(
                    p.Id,
                    p.PaidAt,
                    p.PaidAmount,
                    p.MethodId,
                    p.Note,
                    isReversal,
                    canReverse,
                    p.ReceiptUrl);
            })
            .ToList();
    }

    public async Task<bool> PayAsync(Guid userId, Guid installmentId, PaymentRequest request, CancellationToken cancellationToken = default)
    {
        var installment = await installmentRepository.GetByIdAsync(installmentId, cancellationToken);
        if (installment is null || installment.UserId != userId) return false;

        // COR-2b: repetição com a mesma chave (duplo clique, retry de rede) devolve sucesso sem
        // criar outro pagamento. Vem ANTES da checagem de quitação: a 1ª requisição já quitou.
        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim();
        if (idempotencyKey is not null)
        {
            var anterior = await paymentRepository.GetByIdempotencyKeyAsync(userId, idempotencyKey, cancellationToken);
            if (anterior is not null)
            {
                if (anterior.InstallmentId != installment.Id)
                    throw new AppProblemException(
                        "Chave de idempotência reutilizada",
                        "Esta chave já foi usada em outro pagamento.",
                        StatusCodes.Status409Conflict,
                        code: "idempotency_key_reused");
                _logger.LogInformation("Installment payment replay {UserId} {InstallmentId}", userId, installmentId);
                return true;
            }
        }

        // COR-2: parcela já quitada não aceita novo pagamento. Antes, repetir "marcar como paga"
        // gerava um segundo pagamento e um segundo débito na conta. Para corrigir um pagamento,
        // o caminho é estornar primeiro.
        var existingPaid = await paymentRepository.SumPaidAmountAsync(installment.Id, cancellationToken);
        var saldoEmAberto = installment.Amount - existingPaid;
        if (saldoEmAberto <= 0)
        {
            throw new AppProblemException(
                "Parcela já paga",
                "Esta parcela já está quitada. Para corrigir o valor, estorne o pagamento antes.",
                StatusCodes.Status409Conflict,
                code: "installment_already_paid");
        }

        var valorPago = request.PayRemaining ? saldoEmAberto : request.PaidAmount;

        var account = await ResolveAccountForPaymentAsync(userId, request.AccountId, cancellationToken);

        var payment = new MoneyPayment(installmentId, userId, installment.SpaceId, request.PaidAt.ToUniversalTime(), valorPago, request.MethodId, request.Note, account?.Id, idempotencyKey);
        await paymentRepository.AddAsync(payment, cancellationToken);

        if (account is not null)
        {
            var plan = await planRepository.GetByIdAsync(installment.PlanId, userId, cancellationToken);
            if (plan is null)
            {
                throw new AppProblemException("Plano inválido", "Plano parcelado não encontrado.", StatusCodes.Status400BadRequest);
            }

            var transactionKind = plan.Type == MoneyType.Income
                ? AccountTransactionKind.Credit
                : AccountTransactionKind.Debit;

            var transaction = new AccountTransaction(
                account.Id,
                userId,
                account.SpaceId,
                request.PaidAt.ToUniversalTime(),
                transactionKind,
                valorPago,
                $"Pagamento parcela {installment.InstallmentNo} - {plan.Title}",
                AccountTransactionSourceTypes.InstallmentPayment,
                payment.Id);

            await accountTransactionRepository.AddAsync(transaction, cancellationToken);
        }

        // Atualiza o status ANTES de salvar, computando o total como (pagamentos já
        // existentes) + este pagamento. Resultado idêntico ao antigo (que somava após
        // o save, incluindo o novo), mas agora em UMA transação atômica: pagamento,
        // transação e status da parcela persistem juntos (era 2 SaveChanges).
        installment.RefreshPaymentStatus(existingPaid + valorPago);

        try
        {
            await paymentRepository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Mesma chave: a outra requisição era a mesma intenção e já gravou — é sucesso.
            if (idempotencyKey is not null)
            {
                var mesmaIntencao = await paymentRepository.GetByIdempotencyKeyAsync(userId, idempotencyKey, cancellationToken);
                if (mesmaIntencao is not null && mesmaIntencao.Id != payment.Id) return true;
            }
            // Outro pagamento (com outra chave) gravou esta parcela no mesmo instante. Sem este
            // controle, os dois liam o mesmo saldo em aberto e a parcela era paga duas vezes.
            _logger.LogWarning("Installment payment concurrency conflict {UserId} {InstallmentId}", userId, installmentId);
            throw new AppProblemException(
                "Pagamento simultâneo",
                "Outro pagamento desta parcela foi registrado ao mesmo tempo. Atualize a lista e confira antes de pagar de novo.",
                StatusCodes.Status409Conflict,
                code: "installment_payment_conflict");
        }
        catch (DbUpdateException) when (idempotencyKey is not null)
        {
            // Corrida: duas requisições com a mesma chave passaram pelas checagens juntas e o
            // índice único barrou a segunda. Pagamento, movimentação e status são gravados num
            // único SaveChanges, então nada desta tentativa persistiu. Se o vencedor existe,
            // a operação já está feita.
            var vencedor = await paymentRepository.GetByIdempotencyKeyAsync(userId, idempotencyKey, cancellationToken);
            if (vencedor is not null && vencedor.Id != payment.Id)
            {
                _logger.LogInformation("Installment payment race resolved {UserId} {InstallmentId}", userId, installmentId);
                return true;
            }
            throw;
        }
        _logger.LogInformation("Installment paid {UserId} {InstallmentId}", userId, installmentId);

        await planHistoryService.RecordAsync(
            userId,
            installment.PlanId,
            PlanHistoryEventType.PaymentRegistered,
            request.PaidAt.ToUniversalTime(),
            actorUserId: userId,
            installmentId: installmentId,
            newValue: valorPago.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken: cancellationToken);

        return true;
    }

    public async Task<bool> ReversePaymentAsync(
        Guid userId,
        Guid installmentId,
        Guid paymentId,
        PaymentReversalRequest request,
        CancellationToken cancellationToken = default)
    {
        var installment = await installmentRepository.GetByIdAsync(installmentId, cancellationToken);
        if (installment is null || installment.UserId != userId) return false;

        var payment = await paymentRepository.GetByIdAsync(paymentId, userId, cancellationToken);
        if (payment is null || payment.InstallmentId != installmentId) return false;

        if (payment.PaidAmount <= 0)
            throw new AppProblemException("Pagamento inválido", "Somente pagamentos positivos podem ser estornados.", StatusCodes.Status400BadRequest);

        var existingReversalTransactions = await accountTransactionRepository.ListBySourceAsync(
            userId,
            AccountTransactionSourceTypes.InstallmentPaymentReversal,
            [paymentId],
            cancellationToken) ?? [];
        if (existingReversalTransactions.Count > 0)
            throw new AppProblemException("Pagamento já estornado", "Já existe um estorno para este pagamento.", StatusCodes.Status400BadRequest);

        var reversedAt = (request.ReversedAt ?? DateTime.UtcNow).ToUniversalTime();
        var reversalNote = string.IsNullOrWhiteSpace(request.Note)
            ? $"Estorno do pagamento {paymentId}"
            : request.Note.Trim();

        await RegistrarEstornoAsync(installment, payment, reversedAt, reversalNote, userId, cancellationToken);

        await paymentRepository.SaveChangesAsync(cancellationToken);
        await UpdateInstallmentStatusAsync(installment, cancellationToken);
        await installmentRepository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Installment payment reversed {UserId} {InstallmentId} {PaymentId}", userId, installmentId, paymentId);

        await planHistoryService.RecordAsync(
            userId,
            installment.PlanId,
            PlanHistoryEventType.PaymentReversed,
            DateTime.UtcNow,
            actorUserId: userId,
            installmentId: installmentId,
            cancellationToken: cancellationToken);

        return true;
    }

    /// <summary>
    /// Registra o estorno de um pagamento — pagamento negativo espelhando o original e, quando
    /// havia conta vinculada, a transação compensatória. NÃO salva: quem chama decide o momento,
    /// para que estorno, edição e status caiam numa transação só.
    /// </summary>
    private async Task RegistrarEstornoAsync(
        MoneyInstallment installment,
        MoneyPayment payment,
        DateTime reversedAt,
        string note,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var reversalPayment = new MoneyPayment(
            installment.Id,
            userId,
            installment.SpaceId,
            reversedAt,
            -payment.PaidAmount,
            payment.MethodId,
            note,
            payment.AccountId);
        await paymentRepository.AddAsync(reversalPayment, cancellationToken);

        if (!payment.AccountId.HasValue) return;

        var account = await accountRepository.GetByIdAsync(payment.AccountId.Value, userId, cancellationToken);
        if (account is null) return;

        var plan = await planRepository.GetByIdAsync(installment.PlanId, userId, cancellationToken);
        if (plan is null)
            throw new AppProblemException("Plano inválido", "Plano parcelado não encontrado.", StatusCodes.Status400BadRequest);

        var reversalKind = plan.Type == MoneyType.Income
            ? AccountTransactionKind.Debit
            : AccountTransactionKind.Credit;

        var reversalTransaction = new AccountTransaction(
            account.Id,
            userId,
            account.SpaceId,
            reversedAt,
            reversalKind,
            payment.PaidAmount,
            $"Estorno pagamento parcela {installment.InstallmentNo} - {plan.Title}",
            AccountTransactionSourceTypes.InstallmentPaymentReversal,
            payment.Id);

        await accountTransactionRepository.AddAsync(reversalTransaction, cancellationToken);
    }

    private async Task<Account?> ResolveAccountForPaymentAsync(Guid userId, Guid? requestedAccountId, CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null)
            throw new UnauthorizedAccessException("Usuário não encontrado.");

        var activeAccounts = (await accountRepository.ListByUserAsync(userId, cancellationToken))
            .Where(a => a.IsActive)
            .ToList();

        if (activeAccounts.Count == 0)
            throw new AppProblemException("Conta obrigatória", "Nenhuma conta ativa foi encontrada para registrar a transação.", StatusCodes.Status400BadRequest);

        if (user.Role == UserRole.Basic)
            return SelectDefaultAccount(activeAccounts);

        if (!requestedAccountId.HasValue)
        {
            if (activeAccounts.Count == 1)
                return activeAccounts[0];

            throw new AppProblemException(
                "Conta obrigatória",
                "Selecione a conta para registrar o pagamento.",
                StatusCodes.Status400BadRequest);
        }

        var account = await accountRepository.GetByIdAsync(requestedAccountId.Value, userId, cancellationToken);
        if (account is null)
            throw new AppProblemException("Conta inválida", "A conta informada não foi encontrada.", StatusCodes.Status400BadRequest);

        if (!account.IsActive)
            throw new AppProblemException("Conta inativa", "Ative a conta para registrar transações.", StatusCodes.Status400BadRequest);

        return account;
    }

    private static Account SelectDefaultAccount(List<Account> activeAccounts)
    {
        return activeAccounts
            .OrderBy(a => a.CreatedAt)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Id)
            .First();
    }

    private static string? FormatStatementReference(int? year, int? month)
    {
        if (!year.HasValue || !month.HasValue)
            return null;
        return $"{month.Value:D2}/{year.Value}";
    }

    public async Task<string?> AttachReceiptAsync(
        Guid userId,
        Guid installmentId,
        Guid paymentId,
        Stream content,
        string originalFileName,
        string contentType,
        string baseUrl,
        CancellationToken cancellationToken = default)
    {
        var payment = await paymentRepository.GetByIdAsync(paymentId, userId, cancellationToken);
        if (payment is null || payment.InstallmentId != installmentId) return null;

        var receiptUrl = await receiptStorageService.SaveAsync(userId, content, originalFileName, contentType, baseUrl, cancellationToken);
        payment.AttachReceipt(receiptUrl);
        await paymentRepository.SaveChangesAsync(cancellationToken);

        return receiptUrl;
    }

    public async Task<bool> AnticipateAsync(Guid userId, Guid installmentId, AnticipationRequest request, CancellationToken cancellationToken = default)
    {
        var installment = await installmentRepository.GetByIdAsync(installmentId, cancellationToken);
        if (installment is null || installment.UserId != userId) return false;

        var today = BrazilTime.TodayLocal;
        installment.Anticipate(request.DueDate, today);

        await installmentRepository.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Installment anticipated {UserId} {InstallmentId} {DueDate}", userId, installmentId, request.DueDate);
        return true;
    }

    public async Task<bool> UpdateAsync(Guid userId, Guid installmentId, UpdateInstallmentRequest request, CancellationToken cancellationToken = default)
    {
        var installment = await installmentRepository.GetByIdAsync(installmentId, cancellationToken);
        if (installment is null || installment.UserId != userId) return false;

        if (installment.Status is InstallmentStatus.Canceled or InstallmentStatus.Anticipated)
            throw new InvalidOperationException("Não é possível editar uma parcela cancelada ou antecipada.");

        // Capturados antes do Edit, senão o "de" já virou o "para".
        var valorAnterior = installment.Amount;
        var vencimentoAnterior = installment.DueDate;

        /*
         * Mudar o VALOR de uma parcela já paga estorna os pagamentos dela.
         *
         * Antes, a edição preservava os pagamentos e só rederivava o status. Com valor novo
         * MENOR que o pago, `RefreshPaymentStatus` caía no ramo `totalPaid >= Amount` e
         * mantinha `Paid` — a parcela dizia "quitada", a conta tinha o valor antigo, e a
         * diferença ficava invisível. Um caso real em produção: salário cadastrado como
         * 12.700, recebido, depois corrigido para 12.263. Sobraram R$ 437 na conta que
         * ninguém conseguia explicar.
         *
         * Estornar devolve a parcela para "em aberto" e desfaz a transação na conta, então o
         * pagamento certo pode ser registrado. Só o valor dispara isso: mudar apenas o
         * vencimento não desencaixa nada.
         *
         * A tela CONFIRMA antes — isto mexe em dinheiro e não pode ser silencioso.
         */
        var pagamentos = await paymentRepository.ListByInstallmentIdAsync(installmentId, cancellationToken);
        var totalLiquido = pagamentos.Sum(p => p.PaidAmount);
        var mudouValor = request.Amount != valorAnterior;

        if (mudouValor && totalLiquido > 0)
        {
            // Mesmo critério do ListPaymentsAsync: o que marca um pagamento como já
            // estornado é existir transação de estorno apontando para ele.
            var idsPositivos = pagamentos.Where(x => x.PaidAmount > 0).Select(x => x.Id).ToList();
            var estornosExistentes = await accountTransactionRepository.ListBySourceAsync(
                userId,
                AccountTransactionSourceTypes.InstallmentPaymentReversal,
                idsPositivos,
                cancellationToken) ?? [];
            var jaEstornados = estornosExistentes.Select(x => x.SourceId).Distinct().ToHashSet();

            var aEstornar = pagamentos
                .Where(x => x.PaidAmount > 0 && !jaEstornados.Contains(x.Id))
                .ToList();

            var agoraUtc = DateTime.UtcNow;
            foreach (var pagamento in aEstornar)
            {
                await RegistrarEstornoAsync(
                    installment, pagamento, agoraUtc,
                    $"Estorno automático: valor da parcela alterado de {valorAnterior:0.00} para {request.Amount:0.00}",
                    userId, cancellationToken);
                totalLiquido -= pagamento.PaidAmount;
            }

            if (aEstornar.Count > 0)
            {
                _logger.LogInformation(
                    "Installment edit reversed {Count} payment(s) {UserId} {InstallmentId}",
                    aEstornar.Count, userId, installmentId);
            }
        }

        installment.Edit(request.Amount, request.DueDate);

        // Rederiva o status a partir do total líquido (estorno é pagamento negativo).
        installment.RefreshPaymentStatus(totalLiquido);

        await installmentRepository.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Installment updated {UserId} {InstallmentId} {Amount} {DueDate}", userId, installmentId, request.Amount, request.DueDate);

        var agora = DateTime.UtcNow;
        var cultura = System.Globalization.CultureInfo.InvariantCulture;

        if (valorAnterior != installment.Amount)
        {
            await planHistoryService.RecordAsync(
                userId, installment.PlanId, PlanHistoryEventType.AmountChanged, agora,
                actorUserId: userId,
                installmentId: installmentId,
                oldValue: valorAnterior.ToString("0.00", cultura),
                newValue: installment.Amount.ToString("0.00", cultura),
                cancellationToken: cancellationToken);
        }

        if (vencimentoAnterior != installment.DueDate)
        {
            await planHistoryService.RecordAsync(
                userId, installment.PlanId, PlanHistoryEventType.DueDateChanged, agora,
                actorUserId: userId,
                installmentId: installmentId,
                oldValue: vencimentoAnterior.ToString("yyyy-MM-dd"),
                newValue: installment.DueDate.ToString("yyyy-MM-dd"),
                cancellationToken: cancellationToken);
        }

        return true;
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid installmentId, CancellationToken cancellationToken = default)
    {
        var installment = await installmentRepository.GetByIdAsync(installmentId, cancellationToken);
        // Dono errado é tratado como "não encontrado" (return false → 404), igual aos
        // demais métodos deste serviço — evita vazar a existência da parcela de outro usuário.
        if (installment is null || installment.UserId != userId) return false;

        var now = DateTime.UtcNow;
        var payments = await paymentRepository.ListByInstallmentIdAsync(installmentId, cancellationToken);
        var paymentIds = payments.Select(p => p.Id).ToList();
        if (paymentIds.Count > 0)
        {
            var transactions = await accountTransactionRepository.ListBySourceAsync(
                userId,
                "InstallmentPayment",
                paymentIds,
                cancellationToken) ?? [];
            var reversals = await accountTransactionRepository.ListBySourceAsync(
                userId, AccountTransactionSourceTypes.InstallmentPaymentReversal, paymentIds, cancellationToken) ?? [];
            foreach (var transaction in transactions.Concat(reversals))
                transaction.MarkDeleted(now);
        }

        foreach (var payment in payments)
            payment.MarkDeleted(now);

        installment.MarkDeleted(now);
        await installmentRepository.SaveChangesAsync(cancellationToken);
        _logger.LogInformation(
            "Installment deleted {UserId} {InstallmentId} with {PaymentsCount} payments cleaned from ledger",
            userId,
            installmentId,
            paymentIds.Count);
        return true;
    }

    private async Task UpdateInstallmentStatusAsync(MoneyInstallment installment, CancellationToken cancellationToken)
    {
        var totalPaid = await paymentRepository.SumPaidAmountAsync(installment.Id, cancellationToken);
        installment.RefreshPaymentStatus(totalPaid);
    }
}
