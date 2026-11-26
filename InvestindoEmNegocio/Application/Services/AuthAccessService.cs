using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Exceptions;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Domain.Common;
using InvestindoEmNegocio.Domain.Repositories;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace InvestindoEmNegocio.Application.Services;

using BCryptNet = BCrypt.Net.BCrypt;

/// <summary>
/// Login, renovação e saída. Aplica a regra (bloqueio, e-mail confirmado, sessão), audita o login e
/// traduz as falhas para o contrato de erro da API.
/// </summary>
public sealed class AuthAccessService(
    IUserRepository userRepository,
    IUserAccountBootstrapService userAccountBootstrapService,
    ISpaceBootstrapService spaceBootstrapService,
    IUserSessionService userSessionService,
    IAuditService auditService,
    ILogger<AuthAccessService> logger) : IAuthAccessService
{
    private readonly ILogger<AuthAccessService> _logger = logger;

    public async Task<AuthResponse> LoginAsync(LoginRequest request, string? ipAddress, string? userAgent, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await AuthenticateAsync(request, cancellationToken);
            await auditService.LogAsync(response.UserId, "LOGIN", "User", response.UserId.ToString(), ipAddress, userAgent, null, cancellationToken);
            return response;
        }
        catch (EmailNotConfirmedException ex)
        {
            _logger.LogWarning("Login blocked, email not confirmed para {Email}", LogMasking.Email(request.Email));
            throw new AppProblemException("E-mail não confirmado", ex.Message, StatusCodes.Status403Forbidden, code: "email_not_confirmed");
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "Account locked para {Email}", LogMasking.Email(request.Email));
            throw new AppProblemException("Conta bloqueada", ex.Message, StatusCodes.Status423Locked);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex, "Falha de validação no login para {Email}", LogMasking.Email(request.Email));
            throw new AppProblemException("Login inválido", ex.Message, StatusCodes.Status400BadRequest);
        }
        catch (UnauthorizedAccessException)
        {
            _logger.LogWarning("Invalid credentials para {Email}", LogMasking.Email(request.Email));
            throw new AppProblemException("Credenciais inválidas", "Email ou senha incorretos.", StatusCodes.Status401Unauthorized);
        }
    }

    public async Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await RotateAsync(request, cancellationToken);
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.LogWarning(ex, "Refresh token inválido");
            throw new AppProblemException("Token inválido", ex.Message, StatusCodes.Status401Unauthorized);
        }
    }

    public async Task LogoutAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        await userSessionService.RevokeByRawTokenAsync(request.RefreshToken, cancellationToken);
        _logger.LogInformation("User logged out");
    }

    private async Task<AuthResponse> AuthenticateAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await userRepository.GetByEmailAsync(AuthServicePolicies.NormalizeEmail(request.Email), cancellationToken);
        var now = DateTime.UtcNow;

        if (user is null)
            throw new UnauthorizedAccessException("Credenciais inválidas.");

        if (user.IsLocked(now))
        {
            _logger.LogWarning("Login blocked due to lockout {UserId}", user.Id);
            throw new InvalidOperationException("Conta bloqueada temporariamente. Tente novamente mais tarde.");
        }

        if (!user.IsActive)
        {
            _logger.LogWarning("Login blocked, account deactivated {UserId}", user.Id);
            throw new UnauthorizedAccessException("Credenciais inválidas.");
        }

        if (!BCryptNet.Verify(request.Password, user.PasswordHash))
        {
            user.RegisterFailedLogin(now, AuthServicePolicies.MaxFailedLoginAttempts, AuthServicePolicies.LockoutDuration);
            await userRepository.SaveChangesAsync(cancellationToken);
            if (user.IsLocked(now))
            {
                _logger.LogWarning("Login blocked due to lockout {UserId}", user.Id);
                throw new InvalidOperationException("Conta bloqueada temporariamente. Tente novamente mais tarde.");
            }

            _logger.LogWarning("Invalid login attempt {UserId}", user.Id);
            throw new UnauthorizedAccessException("Credenciais inválidas.");
        }

        // Gate do double opt-in: senha correta, mas e-mail ainda não confirmado → bloqueia o login.
        if (!user.EmailConfirmed)
        {
            _logger.LogWarning("Login blocked, email not confirmed {UserId}", user.Id);
            throw new EmailNotConfirmedException("Confirme seu e-mail para acessar sua conta.");
        }

        if (user.FailedLoginAttempts > 0 || user.LockoutUntil.HasValue)
            user.ResetFailedLogins(now);

        var spaceId = await spaceBootstrapService.EnsureDefaultSpaceAsync(user, cancellationToken);
        await userAccountBootstrapService.EnsureDefaultAccountForBasicAsync(user, spaceId, cancellationToken);
        user.UpdateLastLogin(now);
        await userRepository.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("User logged in {UserId}", user.Id);
        return await userSessionService.IssueAsync(user, spaceId, cancellationToken);
    }

    private async Task<AuthResponse> RotateAsync(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var stored = await userSessionService.GetActiveByRawTokenAsync(request.RefreshToken, now, cancellationToken);

        if (stored is null || stored.IsRevoked || stored.IsExpired(now))
            throw new UnauthorizedAccessException("Refresh token inválido.");

        var user = await userRepository.GetByIdAsync(stored.UserId, cancellationToken);
        if (user is null)
            throw new UnauthorizedAccessException("Usuário não encontrado.");

        if (!user.IsActive)
        {
            _logger.LogWarning("Refresh blocked, account deactivated {UserId}", user.Id);
            throw new UnauthorizedAccessException("Refresh token inválido.");
        }

        _logger.LogInformation("Refresh token rotated {UserId}", user.Id);
        return await userSessionService.RotateAsync(user, stored, now, cancellationToken);
    }
}
