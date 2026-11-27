using FluentValidation;
using InvestindoEmNegocio.Application.DTOs;

namespace InvestindoEmNegocio.Application.Validation;

public sealed class AccountRequestValidator : AbstractValidator<AccountRequest>
{
    public AccountRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Nome da conta é obrigatório.")
            .MaximumLength(100).WithMessage("Nome da conta deve ter no máximo 100 caracteres.");

        RuleFor(x => x.InitialBalance)
            .GreaterThanOrEqualTo(0m).WithMessage("Saldo inicial não pode ser negativo.")
            // numeric(14,2) no banco: acima disso o Postgres recusa e a API respondia 500.
            .LessThanOrEqualTo(999_999_999_999.99m).WithMessage("Saldo inicial acima do limite permitido.");

        RuleFor(x => x.Currency)
            .NotEmpty().WithMessage("Moeda é obrigatória.")
            .Matches("^[A-Z]{3}$").WithMessage("Moeda deve ser um código de 3 letras, como BRL.");
    }
}
