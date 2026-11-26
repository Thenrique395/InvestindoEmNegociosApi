using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Validation;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Common;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace InvestindoEmNegocio.Application.Services;

using BCryptNet = BCrypt.Net.BCrypt;

/// <summary>Cadastro com double opt-in e contrato de erro da API.</summary>
public sealed class AuthRegistrationService(
    IUserRepository userRepository,
    IUserAccountBootstrapService userAccountBootstrapService,
    ISpaceBootstrapService spaceBootstrapService,
    IEmailConfirmationService emailConfirmationService,
    ILogger<AuthRegistrationService> logger) : IAuthRegistrationService
{
    private readonly ILogger<AuthRegistrationService> _logger = logger;

    public async Task<RegisteredUserResponse> RegisterAsync(RegisterUserRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await CreateUserAsync(request, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Falha de validação ao registrar usuário para {Email}", LogMasking.Email(request.Email));
            throw new AppProblemException("Cadastro inválido", ex.Message, StatusCodes.Status400BadRequest);
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "Conflito de registro para {Email}", LogMasking.Email(request.Email));
            throw new AppProblemException("Cadastro inválido", ex.Message, StatusCodes.Status409Conflict);
        }
    }

    private async Task<RegisteredUserResponse> CreateUserAsync(RegisterUserRequest request, CancellationToken cancellationToken)
    {
        var normalizedEmail = AuthServicePolicies.NormalizeEmail(request.Email);
        if (await userRepository.EmailExistsAsync(normalizedEmail, cancellationToken))
            throw new InvalidOperationException("E-mail já está em uso.");

        var document = CpfValidation.Normalize(request.Document);
        if (await userRepository.DocumentExistsAsync(document, cancellationToken))
            throw new InvalidOperationException("CPF já está em uso.");

        var passwordHash = BCryptNet.HashPassword(request.Password, AuthServicePolicies.BcryptWorkFactor);
        var user = new User(request.Name.Trim(), normalizedEmail, passwordHash, document);

        await userRepository.AddAsync(user, cancellationToken);
        await userRepository.SaveChangesAsync(cancellationToken);
        var spaceId = await spaceBootstrapService.EnsureDefaultSpaceAsync(user, cancellationToken);
        await userAccountBootstrapService.EnsureDefaultAccountForBasicAsync(user, spaceId, cancellationToken);

        // Double opt-in: NÃO loga o usuário. Envia o e-mail de confirmação; o login só é liberado
        // depois de confirmar (gate em AuthAccessService.LoginAsync).
        await emailConfirmationService.SendConfirmationAsync(user, cancellationToken);

        _logger.LogInformation("User registered {UserId} (pending email confirmation)", user.Id);
        return new RegisteredUserResponse(user.Id, user.Name, user.Email, RequiresEmailConfirmation: true);
    }
}
