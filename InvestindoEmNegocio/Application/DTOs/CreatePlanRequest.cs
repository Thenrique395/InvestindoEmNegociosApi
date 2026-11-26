using InvestindoEmNegocio.Domain.Enums;

namespace InvestindoEmNegocio.Application.DTOs;

public record CreatePlanRequest(
    MoneyType Type,
    string Title,
    decimal Amount,
    ScheduleType Schedule,
    DateOnly StartDate,
    FrequencyType? Frequency = null,
    int? InstallmentsCount = null,
    int? DefaultPaymentMethodId = null,
    Guid? CategoryId = null,
    Guid? CardId = null,
    // Compra parcelada: valor TOTAL da compra. Quando informado (só na criação e só com
    // Schedule = Installments), a API divide o total entre as parcelas com centavos exatos
    // e ignora Amount. Despesa fixa por N meses continua usando Amount como valor mensal.
    decimal? TotalAmount = null
);
