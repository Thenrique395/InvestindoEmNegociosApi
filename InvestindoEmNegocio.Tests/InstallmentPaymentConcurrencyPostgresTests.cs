using FluentAssertions;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Entities;
using InvestindoEmNegocio.Domain.Enums;
using InvestindoEmNegocio.Domain.Repositories;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;

namespace InvestindoEmNegocio.Tests;

/// <summary>
/// COR-2b com corrida de verdade: vários "marcar como paga" simultâneos, cada um com o seu
/// DbContext (como requisições HTTP distintas), mesma chave de idempotência. Só o PostgreSQL
/// reproduz a concorrência real; roda quando IEN_TEST_POSTGRES está configurada (o CI configura).
/// </summary>
public class InstallmentPaymentConcurrencyPostgresTests
{
    private static IUserRepository UsuarioFixo(User user)
    {
        var users = new Mock<IUserRepository>();
        users.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(user);
        return users.Object;
    }

    private sealed class EspacoFixo(Guid id) : ICurrentSpaceAccessor
    {
        public Guid? SpaceId => id;
        public Guid RequireSpaceId() => id;
    }

    [PostgresFact]
    public async Task Pagamentos_Simultaneos_Com_Mesma_Chave_Gravam_Uma_Unica_Vez()
    {
        var connection = Environment.GetEnvironmentVariable("IEN_TEST_POSTGRES")!;
        var schema = "ien_test_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connection);
        await admin.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await command.ExecuteNonQueryAsync();
        try
        {
            var isolated = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<InvestDbContext>().UseNpgsql(isolated).Options;

            var user = new User("Concorrência", "concorrencia@local", BCrypt.Net.BCrypt.HashPassword("Password123!"));
            user.SetRole(UserRole.Intermediate);
            var spaceId = Guid.NewGuid();
            Guid installmentId, accountId;

            await using (var db = new InvestDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync();
                db.Users.Add(user);
                await db.SaveChangesAsync();
                var conta = new Account(user.Id, spaceId, "Conta", AccountType.Checking, 0m);
                db.Accounts.Add(conta);
                var plan = new MoneyPlan(user.Id, spaceId, MoneyType.Expense, "Aluguel", 1500m, ScheduleType.OneTime, new DateOnly(2026, 1, 5));
                db.MoneyPlans.Add(plan);
                await db.SaveChangesAsync();
                var parcela = new MoneyInstallment(plan.Id, user.Id, spaceId, 1, new DateOnly(2026, 1, 5), 1500m);
                db.MoneyInstallments.Add(parcela);
                await db.SaveChangesAsync();
                installmentId = parcela.Id;
                accountId = conta.Id;
            }

            var request = new PaymentRequest(DateTime.UtcNow, 1500m, AccountId: accountId, PayRemaining: true, IdempotencyKey: "duplo-clique");
            using var largada = new ManualResetEventSlim(false);

            var tentativas = Enumerable.Range(0, 10).Select(_ => Task.Run(async () =>
            {
                await using var db = new InvestDbContext(options);
                var acessor = new EspacoFixo(spaceId);
                var users = new Mock<IUserRepository>();
                users.Setup(x => x.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(user);
                var sut = new InstallmentsService(
                    new MoneyInstallmentRepository(db, acessor),
                    new MoneyPaymentRepository(db, acessor),
                    new MoneyPlanRepository(db, acessor),
                    users.Object,
                    new AccountRepository(db, acessor),
                    new AccountTransactionRepository(db, acessor),
                    Mock.Of<IReceiptStorageService>(),
                    Mock.Of<IPlanHistoryService>(),
                    NullLogger<InstallmentsService>.Instance);
                largada.Wait();
                return await sut.PayAsync(user.Id, installmentId, request);
            })).ToArray();

            largada.Set();
            var resultados = await Task.WhenAll(tentativas);

            resultados.Should().OnlyContain(r => r, "toda repetição com a mesma chave é sucesso, não erro");
            await using var verificado = new InvestDbContext(options);
            (await verificado.MoneyPayments.CountAsync(p => p.InstallmentId == installmentId)).Should().Be(1);
            (await verificado.AccountTransactions.CountAsync(t => t.AccountId == accountId)).Should().Be(1, "um único débito na conta");
            (await verificado.MoneyInstallments.SingleAsync(i => i.Id == installmentId)).Status.Should().Be(InstallmentStatus.Paid);
        }
        finally
        {
            await using var command = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
            await command.ExecuteNonQueryAsync();
        }
    }

    [PostgresFact]
    public async Task Pagamentos_Simultaneos_Com_Chaves_Diferentes_Nao_Pagam_Alem_Do_Valor()
    {
        // Dois aparelhos (ou um clique que gera chave nova) pagando a mesma parcela ao mesmo tempo.
        // Antes, todos liam "falta 100" e a parcela de 100 era paga 8 vezes (achado pela bateria).
        var connection = Environment.GetEnvironmentVariable("IEN_TEST_POSTGRES")!;
        var schema = "ien_test_" + Guid.NewGuid().ToString("N");
        await using var admin = new NpgsqlConnection(connection);
        await admin.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE SCHEMA {schema}", admin)) await command.ExecuteNonQueryAsync();
        try
        {
            var isolated = new NpgsqlConnectionStringBuilder(connection) { SearchPath = schema }.ConnectionString;
            var options = new DbContextOptionsBuilder<InvestDbContext>().UseNpgsql(isolated).Options;
            var user = new User("Concorrência", "concorrencia2@local", "hash");
            user.SetRole(UserRole.Intermediate);
            var spaceId = Guid.NewGuid();
            Guid installmentId, accountId;
            await using (var db = new InvestDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync();
                db.Users.Add(user);
                await db.SaveChangesAsync();
                var conta = new Account(user.Id, spaceId, "Conta", AccountType.Checking, 1000m);
                db.Accounts.Add(conta);
                var plan = new MoneyPlan(user.Id, spaceId, MoneyType.Expense, "Luz", 100m, ScheduleType.OneTime, new DateOnly(2026, 1, 5));
                db.MoneyPlans.Add(plan);
                await db.SaveChangesAsync();
                var parcela = new MoneyInstallment(plan.Id, user.Id, spaceId, 1, new DateOnly(2026, 1, 5), 100m);
                db.MoneyInstallments.Add(parcela);
                await db.SaveChangesAsync();
                installmentId = parcela.Id;
                accountId = conta.Id;
            }

            using var largada = new ManualResetEventSlim(false);
            var tentativas = Enumerable.Range(0, 8).Select(i => Task.Run(async () =>
            {
                await using var db = new InvestDbContext(options);
                var acessor = new EspacoFixo(spaceId);
                var sut = new InstallmentsService(
                    new MoneyInstallmentRepository(db, acessor), new MoneyPaymentRepository(db, acessor),
                    new MoneyPlanRepository(db, acessor), UsuarioFixo(user), new AccountRepository(db, acessor),
                    new AccountTransactionRepository(db, acessor), Mock.Of<IReceiptStorageService>(),
                    Mock.Of<IPlanHistoryService>(), NullLogger<InstallmentsService>.Instance);
                largada.Wait();
                try
                {
                    return await sut.PayAsync(user.Id, installmentId,
                        new PaymentRequest(DateTime.UtcNow, 100m, AccountId: accountId, PayRemaining: true, IdempotencyKey: $"aparelho-{i}"));
                }
                catch (InvestindoEmNegocio.Application.Exceptions.AppProblemException e) when (e.StatusCode == 409)
                {
                    return false; // conflito ou parcela já quitada: esperado para os perdedores
                }
            })).ToArray();

            largada.Set();
            var resultados = await Task.WhenAll(tentativas);

            await using var verificado = new InvestDbContext(options);
            var pagos = await verificado.MoneyPayments.Where(p => p.InstallmentId == installmentId).ToListAsync();
            pagos.Sum(p => p.PaidAmount).Should().Be(100m, "uma parcela de 100 não pode receber mais que 100");
            resultados.Count(r => r).Should().Be(1);
            (await verificado.AccountTransactions.CountAsync(t => t.AccountId == accountId)).Should().Be(1, "um único débito na conta");
        }
        finally
        {
            await using var command = new NpgsqlCommand($"DROP SCHEMA {schema} CASCADE", admin);
            await command.ExecuteNonQueryAsync();
        }
    }
}
