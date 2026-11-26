using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Common;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace InvestindoEmNegocio.Application.Services;

using BCryptNet = BCrypt.Net.BCrypt;

/// <summary>Troca, esquecimento e redefinição de senha, com auditoria e contrato de erro da API.</summary>
public sealed class AuthPasswordService(
    IUserRepository userRepository,
    IPasswordResetService passwordResetService,
    IUserSessionService userSessionService,
    IAuditService auditService,
    ILogger<AuthPasswordService> logger) : IAuthPasswordService
{
    private readonly ILogger<AuthPasswordService> _logger = logger;

    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, string? ipAddress, string? userAgent, CancellationToken cancellationToken = default)
    {
        try
        {
            await ApplyNewPasswordAsync(userId, request, cancellationToken);
            await auditService.LogAsync(userId, "CHANGE_PASSWORD", "User", userId.ToString(), ipAddress, userAgent, null, cancellationToken);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Tentativa de troca de senha sem autorização para {UserId}", userId);
            throw new AppProblemException("Senha inválida", ex.Message, StatusCodes.Status401Unauthorized);
        }
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, string? ipAddress, string? userAgent, CancellationToken cancellationToken = default)
    {
        try
        {
            await passwordResetService.ForgotPasswordAsync(request, cancellationToken);
            await auditService.LogAsync(null, "FORGOT_PASSWORD_REQUEST", "User", request.Email.Trim().ToLowerInvariant(), ipAddress, userAgent, null, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Falha de validação em forgot-password para {Email}", LogMasking.Email(request.Email));
            throw new AppProblemException("Requisição inválida", ex.Message, StatusCodes.Status400BadRequest);
        }
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, string? ipAddress, string? userAgent, CancellationToken cancellationToken = default)
    {
        try
        {
            await passwordResetService.ResetPasswordAsync(request, cancellationToken);
            await auditService.LogAsync(null, "RESET_PASSWORD", "User", "password-reset", ipAddress, userAgent, null, cancellationToken);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Invalid token na redefinição de senha");
            throw new AppProblemException("Token inválido", ex.Message, StatusCodes.Status401Unauthorized);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Falha de validação em reset-password");
            throw new AppProblemException("Requisição inválida", ex.Message, StatusCodes.Status400BadRequest);
        }
    }

    private async Task ApplyNewPasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null) throw new UnauthorizedAccessException("Usuário não encontrado.");

        if (!BCryptNet.Verify(request.CurrentPassword, user.PasswordHash))
            throw new UnauthorizedAccessException("Senha atual inválida.");

        var now = DateTime.UtcNow;
        var newHash = BCryptNet.HashPassword(request.NewPassword, AuthServicePolicies.BcryptWorkFactor);
        user.ChangePassword(newHash);
        user.RevokeSessions();
        await userRepository.SaveChangesAsync(cancellationToken);
        await userSessionService.RevokeActiveAsync(user.Id, now, cancellationToken);
        _logger.LogInformation("Password changed {UserId}", user.Id);
    }
}
