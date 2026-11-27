using FluentValidation;
using InvestindoEmNegocio.Application.DTOs;

namespace InvestindoEmNegocio.Application.Validation;

public sealed class GoalContributionRequestValidator : AbstractValidator<GoalContributionRequest>
{
    public GoalContributionRequestValidator()
    {
        RuleFor(x => x.Amount)
            .GreaterThan(0m).WithMessage("Valor deve ser maior que zero.");

        // Aporte registra algo que já aconteceu: data futura (até um dia de folga pelo fuso) inflava o acumulado.
        RuleFor(x => x.Date)
            .Must(d => d >= new DateOnly(2000, 1, 1) && d <= DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1))
            .WithMessage("Data do aporte não pode ser futura.");

        RuleFor(x => x.Note)
            .MaximumLength(500).WithMessage("Observação deve ter no máximo 500 caracteres.")
            .When(x => !string.IsNullOrWhiteSpace(x.Note));
    }
}
