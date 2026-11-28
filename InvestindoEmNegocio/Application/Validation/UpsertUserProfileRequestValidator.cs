using FluentValidation;
using InvestindoEmNegocio.Application.DTOs;

namespace InvestindoEmNegocio.Application.Validation;

public class UpsertUserProfileRequestValidator : AbstractValidator<UpsertUserProfileRequest>
{
    public UpsertUserProfileRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Nome completo é obrigatório.")
            .MinimumLength(3).WithMessage("Nome completo deve ter ao menos 3 caracteres.");

        // Limites das colunas: acima disso o banco recusa e a API respondia 500.
        RuleFor(x => x.FullName).MaximumLength(200).WithMessage("Nome completo deve ter no máximo 200 caracteres.");
        RuleFor(x => x.City).MaximumLength(120).WithMessage("Cidade deve ter no máximo 120 caracteres.");
        RuleFor(x => x.State).MaximumLength(80).WithMessage("Estado deve ter no máximo 80 caracteres.");
        RuleFor(x => x.Country).MaximumLength(120).WithMessage("País deve ter no máximo 120 caracteres.");
        RuleFor(x => x.AvatarUrl).MaximumLength(400).WithMessage("Endereço do avatar deve ter no máximo 400 caracteres.");
        RuleFor(x => x.Language).MaximumLength(100).WithMessage("Idioma inválido.");

        RuleFor(x => x.BirthDate)
            .Must(d => d is null || (d.Value.Date >= new DateTime(1900, 1, 1) && d.Value.Date <= DateTime.UtcNow.Date))
            .WithMessage("Data de nascimento inválida.");

        RuleFor(x => x.Phone)
            .NotEmpty().WithMessage("Telefone é obrigatório.")
            .Matches(@"^(\(\d{2}\)\s\d{5}-\d{4}|\+\d{2}\s\d{2}\s\d{9})$").WithMessage("Telefone deve estar no formato (81) 99525-7823.");

        RuleFor(x => x.FinancialGoal)
            .MaximumLength(80).WithMessage("Objetivo financeiro deve ter no máximo 80 caracteres.");

        RuleFor(x => x.CarryOverDay)
            .InclusiveBetween(1, 31).WithMessage("Dia de competência deve estar entre 1 e 31.");

        RuleFor(x => x.IntelligenceMode)
            .NotEmpty().WithMessage("Modo de inteligência é obrigatório.")
            .Must(mode =>
            {
                var normalized = (mode ?? string.Empty).Trim().ToUpperInvariant();
                return normalized is "A" or "B" or "C";
            })
            .WithMessage("Modo de inteligência deve ser A, B ou C.");
    }
}
