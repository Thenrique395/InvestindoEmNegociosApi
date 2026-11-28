using FluentValidation;
using InvestindoEmNegocio.Application.DTOs;
using System.Linq;

namespace InvestindoEmNegocio.Application.Validation;

public sealed class UpdatePreferencesRequestValidator : AbstractValidator<UpdatePreferencesRequest>
{
    // As moedas que a tela de preferências oferece.
    private static readonly string[] SupportedCurrencies = ["BRL", "USD", "EUR"];

    public UpdatePreferencesRequestValidator()
    {
        RuleFor(x => x.Currency)
            .NotEmpty().WithMessage("Moeda é obrigatória.")
            .Length(3).WithMessage("Moeda deve ter 3 caracteres.")
            .Matches("^[A-Za-z]{3}$").WithMessage("Moeda deve seguir o padrão ISO de 3 letras.")
            .Must(c => SupportedCurrencies.Contains(c, StringComparer.OrdinalIgnoreCase)).WithMessage("Moeda não suportada. Use BRL, USD ou EUR.");

        RuleFor(x => x.Locales)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Lista de localizações é obrigatória.")
            .Must(x => x.Count > 0).WithMessage("Informe ao menos uma localização.")
            .Must(x => x.All(loc => !string.IsNullOrWhiteSpace(loc))).WithMessage("As localizações não podem ser vazias.")
            .Must(x => x.Count <= 5).WithMessage("Informe no máximo 5 localizações.")
            .Must(x => x.All(loc => System.Text.RegularExpressions.Regex.IsMatch(loc ?? "", "^[a-z]{2}-[A-Z]{2}$")))
            .WithMessage("Localização deve seguir o formato pt-BR.");

        When(x => x.Notifications is not null, () =>
        {
            RuleFor(x => x.Notifications!.DaysBeforeDue)
                .InclusiveBetween(0, 60)
                .WithMessage("Dias antes do vencimento deve estar entre 0 e 60.");
        });
    }
}
