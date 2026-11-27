using FluentAssertions;
using FluentValidation;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Validation;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// Corpo sem a lista (ou com o texto nulo) tem que virar 400, não 500. Sem <c>Cascade(Stop)</c>
/// o FluentValidation seguia para o <c>Must</c> depois do <c>NotNull</c> e estourava
/// NullReferenceException — achado pela bateria contra a API real (POST /accounts/ofx/import {}).
/// </summary>
public class ValidatorNullSafetyTests
{
    public static TheoryData<IValidator, object> CorposIncompletos => new()
    {
        { new BankStatementImportRequestValidator(), new BankStatementImportRequest(Guid.NewGuid(), true, null!) },
        { new InvoiceImportRequestValidator(), new InvoiceImportRequest(Guid.NewGuid(), null, null, null, null, null, true, null!) },
        { new UpdatePreferencesRequestValidator(), new UpdatePreferencesRequest("BRL", null!, null) },
        { new ConfirmB3ImportRequestValidator(), new ConfirmB3ImportRequest("token", null!) }
    };

    [Theory]
    [MemberData(nameof(CorposIncompletos))]
    public void Valor_Nulo_Vira_Erro_De_Validacao_Sem_Excecao(IValidator validator, object request)
    {
        var context = new ValidationContext<object>(request);

        var act = () => validator.Validate(context);

        act.Should().NotThrow();
        act().IsValid.Should().BeFalse();
    }
}
