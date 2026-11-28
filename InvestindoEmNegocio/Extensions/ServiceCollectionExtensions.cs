using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FluentValidation;
using FluentValidation.AspNetCore;
using InvestindoEmNegocio.Application.DTOs;
using InvestindoEmNegocio.Application.Interfaces;
using InvestindoEmNegocio.Application.Services;
using InvestindoEmNegocio.Domain.Repositories;
using InvestindoEmNegocio.Infrastructure.Auth;
using InvestindoEmNegocio.Infrastructure.Data;
using InvestindoEmNegocio.Infrastructure.Repositories;
using InvestindoEmNegocio.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;

namespace InvestindoEmNegocio.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApiSurface(this IServiceCollection services, bool isDevelopment)
    {
        services.AddEndpointsApiExplorer();
        services.AddMemoryCache();
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[]
            {
                "application/json",
                "application/problem+json"
            });
        });

        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
                {
                    Description = "JWT Authorization header usando o esquema Bearer. Exemplo: \"Bearer {token}\"",
                    Name = "Authorization",
                    In = ParameterLocation.Header,
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT"
                };
                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, _) =>
            {
                var requiresAuth = context.Description.ActionDescriptor.EndpointMetadata
                    .OfType<IAuthorizeData>()
                    .Any();
                var allowsAnonymous = context.Description.ActionDescriptor.EndpointMetadata
                    .OfType<IAllowAnonymous>()
                    .Any();

                if (!requiresAuth || allowsAnonymous)
                    return Task.CompletedTask;

                operation.Security ??= [];
                operation.Security.Add(new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("Bearer")] = []
                });

                return Task.CompletedTask;
            });
        });

        services.AddHttpContextAccessor();
        services.AddControllers()
            .AddJsonOptions(opts =>
            {
                opts.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
            });

        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var problemDetails = new ValidationProblemDetails(context.ModelState)
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Dados inválidos.",
                    Detail = "Revise os campos informados.",
                    Instance = context.HttpContext.Request.Path
                };

                problemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;

                return new BadRequestObjectResult(problemDetails)
                {
                    ContentTypes = { "application/problem+json" }
                };
            };
        });

        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
                if (isDevelopment && context.Exception is not null)
                    context.ProblemDetails.Extensions["exception"] = context.Exception.GetType().Name;
            };
        });

        return services;
    }

    public static IServiceCollection AddAppOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        // Módulos desligados no lançamento (DEC-1). Nome desconhecido derruba a subida: um erro de
        // digitação deixaria o módulo ligado sem ninguém perceber.
        services.AddOptions<ModulesOptions>()
            .Bind(configuration.GetSection(ModulesOptions.SectionName))
            .Validate(o => o.IsValid(out _), $"Modules:Disabled contém módulo desconhecido. Válidos: {string.Join(", ", InvestindoEmNegocio.Domain.Security.AppModules.FeaturesByModule.Keys)}.")
            .ValidateOnStart();
        services.Configure<DataPortabilityOptions>(configuration.GetSection("DataPortability"));
        services.AddOptions<DailyMarketDataOptions>()
            .Bind(configuration.GetSection(DailyMarketDataOptions.SectionName))
            .Validate(o => o.Instruments.All(i => !string.IsNullOrWhiteSpace(i.Asset) && i.Asset.Length <= 200
                && !string.IsNullOrWhiteSpace(i.Symbol) && i.Symbol.Length <= 200
                && !string.IsNullOrWhiteSpace(i.ExternalId) && i.Currency.Length is >= 3 and <= 10
                && new[] { "b3", "cvm", "treasury", "crypto" }.Contains(i.Source)), "Mapeamento de cotação diária inválido.")
            .Validate(o => o.Instruments.GroupBy(i => i.Symbol.Trim().ToUpperInvariant()).All(g =>
                g.Select(i => (i.Source, i.ExternalId, i.Currency)).Distinct().Count() == 1), "Símbolo diário com fontes ou moedas conflitantes.")
            .Validate(o => o.Instruments.GroupBy(i => (i.Asset.Trim().ToUpperInvariant(), i.Currency)).All(g => g.Count() == 1),
                "Ativo diário com mapeamentos duplicados.")
            .Validate(o => o.Instruments.GroupBy(i => (i.Source, i.ExternalId)).All(g =>
                g.Select(i => i.Symbol.Trim().ToUpperInvariant()).Distinct().Count() == 1), "Instrumento externo com símbolos conflitantes.")
            .ValidateOnStart();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.Configure<MarketDataOptions>(configuration.GetSection(MarketDataOptions.SectionName));
        services.Configure<PasswordResetOptions>(configuration.GetSection(PasswordResetOptions.SectionName));
        services.Configure<EmailConfirmationOptions>(configuration.GetSection(EmailConfirmationOptions.SectionName));
        services.Configure<SmtpEmailOptions>(configuration.GetSection(SmtpEmailOptions.SectionName));
        services.Configure<RobotsOptions>(configuration.GetSection(RobotsOptions.SectionName));
        services.Configure<MercadoPagoOptions>(configuration.GetSection(MercadoPagoOptions.SectionName));
        services.Configure<BillingOptions>(configuration.GetSection(BillingOptions.SectionName));
        services.Configure<AnthropicOptions>(configuration.GetSection(AnthropicOptions.SectionName));
        services.Configure<AuthCookieOptions>(configuration.GetSection(AuthCookieOptions.SectionName));
        return services;
    }

    public static IServiceCollection AddAppCors(this IServiceCollection services, string corsPolicy, IConfiguration configuration)
    {
        var allowedOrigins = ParseCorsOrigins(configuration);

        services.AddCors(options =>
        {
            options.AddPolicy(corsPolicy, policy =>
            {
                // Permite sempre origens de loopback (dev local, qualquer porta) e as origens
                // explicitamente configuradas (PRD). Origens cross-site não listadas são negadas.
                policy.SetIsOriginAllowed(origin => IsAllowedOrigin(origin, allowedOrigins))
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
            });
        });

        return services;
    }

    private static bool IsAllowedOrigin(string origin, string[] allowedOrigins)
    {
        if (allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)) return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri) && IsLoopbackHost(uri.Host);
    }

    /// <summary>
    /// Lê as origens de CORS aceitando as duas formas: lista indexada
    /// (Cors:AllowedOrigins:0..) e — o mais comum em env var — uma string única
    /// separada por vírgula (Cors__AllowedOrigins=a,b,c). O binder .Get&lt;string[]&gt;()
    /// NÃO divide a string por vírgula sozinho, o que deixava a lista vazia (só o
    /// loopback passava) e bloqueava o frontend do VPS.
    /// </summary>
    public static string[] ParseCorsOrigins(IConfiguration configuration)
    {
        var raw = configuration["Cors:AllowedOrigins"];
        if (!string.IsNullOrWhiteSpace(raw))
            return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
    }

    private static bool IsLoopbackHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        var trimmed = host.Trim('[', ']');
        return System.Net.IPAddress.TryParse(trimmed, out var ip) && System.Net.IPAddress.IsLoopback(ip);
    }

    public static IServiceCollection AddAppRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Particionado por IP (antes era global): auth é anônimo, então um limiter global de
            // 5/min bloqueava o sistema INTEIRO — o 6º login/cadastro de QUALQUER usuário no minuto
            // levava 429, barrando gente legítima. Por IP mantém a proteção anti-flood por origem
            // sem impedir usuários reais de entrar. Brute-force por conta é tratado pelo lockout de
            // conta (não aqui). Cobre AuthController, AuthRegistrationController e AuthPasswordsController.
            // ATENÇÃO: ao colocar um proxy reverso/HTTPS na frente, configurar UseForwardedHeaders para
            // que RemoteIpAddress reflita o IP real do cliente — senão o particionamento vira por-proxy.
            options.AddPolicy("auth", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                        ?? context.Connection.RemoteIpAddress?.ToString()
                        ?? "anonymous",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            options.AddFixedWindowLimiter("admin-robots", limiterOptions =>
            {
                limiterOptions.PermitLimit = 20;
                limiterOptions.Window = TimeSpan.FromMinutes(1);
                limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                limiterOptions.QueueLimit = 2;
            });

            options.AddFixedWindowLimiter("mercadopago-webhook", limiterOptions =>
            {
                limiterOptions.PermitLimit = 200;
                limiterOptions.Window = TimeSpan.FromMinutes(1);
                limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
                limiterOptions.QueueLimit = 0;
            });

            // Particionado por usuário (não global como os limiters acima) — checkout é uma
            // ação autenticada por usuário; um limiter global deixaria um único usuário
            // esgotar a cota de todo mundo.
            options.AddPolicy("billing-checkout", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                        ?? context.Connection.RemoteIpAddress?.ToString()
                        ?? "anonymous",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));

            // Particionado por usuário, mesmo motivo do billing-checkout — cada chamada ao
            // assistente financeiro agora tem custo real (API da Anthropic), então um limiter
            // global deixaria um único usuário esgotar a cota de todo mundo.
            options.AddPolicy("financial-assistant-chat", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                        ?? context.Connection.RemoteIpAddress?.ToString()
                        ?? "anonymous",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromHours(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    }));
        });

        return services;
    }

    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string 'Default' não configurada.");

        services.AddMemoryCache();
        services.AddScoped<AnalyticsCacheInvalidationInterceptor>();
        services.AddDbContext<InvestDbContext>((sp, options) =>
            options.UseNpgsql(connectionString, npgsqlOptions =>
            {
                npgsqlOptions.MigrationsAssembly(typeof(InvestDbContext).Assembly.GetName().Name);
            })
            .AddInterceptors(sp.GetRequiredService<AnalyticsCacheInvalidationInterceptor>()));
        services.AddScoped<IInvestDbContext>(sp => sp.GetRequiredService<InvestDbContext>());

        services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy())
            .AddNpgSql(connectionString, name: "db", timeout: TimeSpan.FromSeconds(5));

        return services;
    }

    public static IServiceCollection AddApplicationDependencies(this IServiceCollection services)
    {
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IBillingCheckoutRepository, BillingCheckoutRepository>();
        services.AddScoped<IBillingWebhookEventRepository, BillingWebhookEventRepository>();
        services.AddScoped<IUserSubscriptionRepository, UserSubscriptionRepository>();
        services.AddScoped<IUserFeatureOverrideRepository, UserFeatureOverrideRepository>();
        services.AddScoped<IUserProfileRepository, UserProfileRepository>();
        services.AddScoped<ICardRepository, CardRepository>();
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ISpaceRepository, SpaceRepository>();
        services.AddScoped<IAccountTransactionRepository, AccountTransactionRepository>();
        services.AddScoped<ICardBrandRepository, CardBrandRepository>();
        services.AddScoped<IPaymentMethodRepository, PaymentMethodRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<IGoalContributionRepository, GoalContributionRepository>();
        services.AddScoped<IMoneyPlanRepository, MoneyPlanRepository>();
        services.AddScoped<IMoneyInstallmentRepository, MoneyInstallmentRepository>();
        services.AddScoped<IMoneyPaymentRepository, MoneyPaymentRepository>();
        services.AddScoped<IInvestmentGoalRepository, InvestmentGoalRepository>();
        services.AddScoped<IInvestmentAllocationTargetRepository, InvestmentAllocationTargetRepository>();
        services.AddScoped<IInvestmentPositionRepository, InvestmentPositionRepository>();
        services.AddScoped<ILoanContractRepository, LoanContractRepository>();
        services.AddScoped<ILoanInstallmentRepository, LoanInstallmentRepository>();
        services.AddScoped<ILoanPaymentRepository, LoanPaymentRepository>();
        services.AddScoped<ILoanPaymentService, LoanPaymentService>();
        services.AddScoped<ILoanAmortizationRepository, LoanAmortizationRepository>();
        services.AddScoped<ILoanAmortizationService, LoanAmortizationService>();
        services.AddScoped<ILoanTimelineService, LoanTimelineService>();
        services.AddScoped<IMonthlyFinancialSnapshotRepository, MonthlyFinancialSnapshotRepository>();
        services.AddScoped<IUserOnboardingRepository, UserOnboardingRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();
        services.AddScoped<IEmailConfirmationTokenRepository, EmailConfirmationTokenRepository>();
        services.AddScoped<IAuditLogRepository, AuditLogRepository>();
        services.AddScoped<IInstitutionRepository, InstitutionRepository>();
        services.AddScoped<IUserNotificationRepository, UserNotificationRepository>();
        services.AddScoped<INotificationSettingsRepository, NotificationSettingsRepository>();
        services.AddScoped<IRobotSettingsRepository, RobotSettingsRepository>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddScoped<CurrentSpaceAccessor>();
        services.AddScoped<ICurrentSpaceAccessor>(sp => sp.GetRequiredService<CurrentSpaceAccessor>());
        services.AddScoped<ISpaceExecutionScope>(sp => sp.GetRequiredService<CurrentSpaceAccessor>());
        services.AddScoped<IAuthCookieService, AuthCookieService>();
        services.AddScoped<IAuthRegistrationService, AuthRegistrationService>();
        services.AddScoped<IAuthAvailabilityService, AuthAvailabilityService>();
        services.AddScoped<IAuthAccessService, AuthAccessService>();
        services.AddScoped<IAuthPasswordService, AuthPasswordService>();
        services.AddScoped<IEmailConfirmationApplicationService, EmailConfirmationApplicationService>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<IImportIdentityEngine, ImportIdentityEngine>();
        services.AddScoped<IBankStatementImportEngine, BankStatementImportEngine>();
        services.AddScoped<IMonthlyBudgetRepository, MonthlyBudgetRepository>();
        services.AddScoped<IRobotTask, DailyMarketPriceRobotTask>();
        services.AddScoped<IRobotTask, ReminderRobotTask>();
        services.AddScoped<IRobotTask, SubscriptionExpirationRobotTask>();
        services.AddScoped<IRobotTask, MonthlySnapshotRobotTask>();
        services.AddScoped<IRobotTask, AiFinancialHealthRobotTask>();
        services.AddScoped<IRobotRunner, RobotRunner>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IProfileQueryService, ProfileQueryService>();
        services.AddScoped<IProfileCommandService, ProfileCommandService>();
        services.AddScoped<IInvestmentGoalQueryService, InvestmentPlanningService>();
        services.AddScoped<IInvestmentGoalCommandService, InvestmentPlanningService>();
        services.AddScoped<IInvestmentAllocationQueryService, InvestmentPlanningService>();
        services.AddScoped<IInvestmentAllocationCommandService, InvestmentPlanningService>();
        services.AddScoped<IInvestmentPositionQueryService, InvestmentPositionService>();
        services.AddScoped<IInvestmentPositionCommandService, InvestmentPositionService>();
        services.AddScoped<IInvestmentMarketEnrichmentService, InvestmentMarketEnrichmentService>();
        services.AddScoped<IInvestmentsService, InvestmentsService>();
        services.AddScoped<IInvestmentPortfolioCommandService, InvestmentPortfolioCommandService>();
        services.AddScoped<IInvestmentMarketIntegrationService, InvestmentMarketIntegrationService>();
        services.AddScoped<IInvestmentsApplicationService, InvestmentsApplicationService>();
        services.AddScoped<IOnboardingQueryService, OnboardingService>();
        services.AddScoped<IOnboardingCommandService, OnboardingService>();
        services.AddScoped<ICardsService, CardsService>();
        services.AddScoped<ICashflowProjectionEngine, CashflowProjectionEngine>();
        services.AddScoped<IRiskBotService, RiskBotService>();
        services.AddScoped<IInsightEngineService, InsightEngineService>();
        services.AddScoped<IRecommendationEngineService, RecommendationEngineService>();
        services.AddScoped<IAccountQueryService, AccountQueryService>();
        services.AddScoped<IAccountCommandService, AccountCommandService>();
        services.AddScoped<IAccountTransactionQueryService, AccountTransactionQueryService>();
        services.AddScoped<IAccountTransferService, AccountTransferService>();
        services.AddScoped<IAccountsService, AccountsService>();
        services.AddScoped<IAccountAnalyticsService, AccountAnalyticsService>();
        services.AddScoped<ILoansService, LoansService>();
        services.AddScoped<IBudgetService, BudgetService>();
        services.AddScoped<IScenariosService, ScenariosService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IMonthlyFinancialSnapshotService, MonthlyFinancialSnapshotService>();
        services.AddScoped<IFinancialAssistantService, FinancialAssistantService>();
        services.AddScoped<IAiFinancialHealthService, AiFinancialHealthService>();
        services.AddScoped<IUserAccountBootstrapService, UserAccountBootstrapService>();
        services.AddScoped<ISpaceBootstrapService, SpaceBootstrapService>();
        services.AddScoped<IOfxImportService, OfxImportService>();
        services.AddScoped<ICsvImportService, CsvImportService>();
        services.AddScoped<ICategoriesService, CategoriesService>();
        services.AddScoped<ICategorizationService, CategorizationService>();
        services.AddScoped<IRecurrenceDetectorService, RecurrenceDetectorService>();
        services.AddScoped<IGoalsService, GoalsService>();
        services.AddScoped<IGoalRealizedReader, GoalRealizedReader>();
        services.AddScoped<IGoalProgressService, GoalProgressService>();
        services.AddScoped<IGoalOccurrenceService, GoalOccurrenceService>();
        services.AddScoped<IGoalContributionsService, GoalContributionsService>();
        services.AddScoped<IInstallmentsService, InstallmentsService>();
        services.AddScoped<ILookupPaymentMethodService, LookupsService>();
        services.AddScoped<ILookupCardBrandService, LookupsService>();
        services.AddScoped<ILookupInstitutionService, LookupsService>();
        services.AddScoped<IPlansService, PlansService>();
        services.AddScoped<IPlanHistoryService, PlanHistoryService>();
        services.AddScoped<IPlanHistoryRepository, PlanHistoryRepository>();
        services.AddScoped<IIncomeSummaryService, IncomeSummaryService>();
        services.AddScoped<IPreferenceSettingsService, PreferenceSettingsService>();
        services.AddScoped<IUserPrivacyCenterService, UserPrivacyCenterService>();
        services.AddScoped<IUserSessionService, UserSessionService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<IEmailConfirmationService, EmailConfirmationService>();
        services.AddScoped<IBillingNotificationService, BillingNotificationService>();
        services.AddScoped<IOpenObligationsReader, OpenObligationsReader>();
        services.AddHttpClient<MercadoPagoBillingGateway>((sp, client) =>
        {
            var mpOptions = sp.GetRequiredService<IOptions<MercadoPagoOptions>>().Value;
            client.BaseAddress = new Uri(mpOptions.ApiBaseUrl);
        });
        services.AddScoped<IMercadoPagoBillingGateway>(sp => sp.GetRequiredService<MercadoPagoBillingGateway>());
        // Único gateway desde 2026-11-23 (DEC-2): reconciliação de assinatura (sync, robô) usa o MP.
        services.AddScoped<IPaymentProvider>(sp => sp.GetRequiredService<MercadoPagoBillingGateway>());
        services.AddHttpClient<AnthropicClient>((sp, client) =>
        {
            var anthropicOptions = sp.GetRequiredService<IOptions<AnthropicOptions>>().Value;
            client.BaseAddress = new Uri(anthropicOptions.ApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IAnthropicClient>(sp => sp.GetRequiredService<AnthropicClient>());
        services.AddScoped<IBillingCheckoutCommandService, BillingCheckoutCommandService>();
        services.AddScoped<IBillingCheckoutQueryService, BillingCheckoutQueryService>();
        services.AddScoped<IBillingPortalService, BillingPortalService>();
        services.AddScoped<IBillingSubscriptionSyncService, BillingSubscriptionSyncService>();
        services.AddScoped<IMercadoPagoBillingWebhookService, MercadoPagoBillingWebhookService>();
        services.AddScoped<ISubscriptionCatalogService, SubscriptionCatalogService>();
        services.AddScoped<ISubscriptionManagementService, SubscriptionManagementService>();
        services.AddScoped<INotificationQueryService, NotificationQueryService>();
        services.AddScoped<INotificationGenerationService, NotificationGenerationService>();
        services.AddScoped<INotificationCommandService, NotificationCommandService>();
        services.AddScoped<IAdminUsersService, AdminUsersService>();
        services.AddScoped<IAdminPaymentMethodsService, AdminPaymentMethodsService>();
        services.AddScoped<IAdminCardBrandsService, AdminCardBrandsService>();
        services.AddScoped<IAdminInstitutionsService, AdminInstitutionsService>();
        services.AddScoped<IAdminNotificationSettingsService, AdminNotificationSettingsService>();
        services.AddScoped<IAdminRobotSettingsService, AdminRobotSettingsService>();
        services.AddScoped<IAdminEmailDiagnosticsService, AdminEmailDiagnosticsService>();
        services.AddScoped<IAdminParametersService, AdminParametersService>();
        services.AddScoped<IAdminCategoriesService, AdminCategoriesService>();
        services.AddScoped<IAdminRobotMonitorService, AdminRobotsService>();
        services.AddScoped<IAdminRobotExecutionService, AdminRobotsService>();
        services.AddScoped<IAdminRuntimeInfoService, AdminRuntimeInfoService>();
        services.AddSingleton<InvoiceParserFactory>();
        services.AddScoped<IInvoiceImportService, InvoiceImportService>();
        services.AddScoped<IB3ImportService, B3ImportService>();
        services.AddScoped<IMarketDataService, MarketDataService>();
        services.AddScoped<IMarketDataProvider, FreeMarketDataProvider>();
        services.AddScoped<IMarketDataProvider, B3MarketDataProvider>();
        services.AddScoped<IMarketDataProvider, DailyMarketDataProvider>();
        services.AddScoped<IDailyMarketPriceRepository, DailyMarketPriceRepository>();
        services.AddScoped<IDailyMarketDataSource, B3DailyMarketDataSource>();
        services.AddScoped<IDailyMarketDataSource, CvmDailyMarketDataSource>();
        services.AddScoped<IDailyMarketDataSource, TreasuryDailyMarketDataSource>();
        services.AddScoped<IDailyMarketDataSource, CryptoDailyMarketDataSource>();
        services.AddHttpClient("MarketDaily", client =>
        {
            client.Timeout = TimeSpan.FromMinutes(2);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("InvestindoEmNegocio/1.0 (+daily-market-data)");
        });
        services.AddScoped<IAvatarStorageService, AvatarStorageService>();
        services.AddScoped<IReceiptStorageService, ReceiptStorageService>();
        services.AddScoped<IReceiptAccessService, ReceiptAccessService>();
        services.AddScoped<IUserFileCleanupService, UserFileCleanupService>();

        services.AddHttpClient<IInvestmentBenchmarksService, InvestmentBenchmarksService>(client =>
        {
            client.BaseAddress = new Uri("https://api.bcb.gov.br/");
            client.Timeout = TimeSpan.FromSeconds(20);
        })
        .AddExternalApiResilience(
            timeoutPerTry: TimeSpan.FromSeconds(8),
            retryCount: 3,
            baseDelay: TimeSpan.FromMilliseconds(200),
            breakerHandledEventsAllowedBeforeBreaking: 5,
            breakerDuration: TimeSpan.FromSeconds(30));

        services.AddHttpClient("MarketBrapi", client =>
        {
            client.BaseAddress = new Uri("https://brapi.dev/");
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("InvestindoEmNegocio/1.0 (+market-data)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        })
        .AddExternalApiResilience(
            timeoutPerTry: TimeSpan.FromSeconds(8),
            retryCount: 3,
            baseDelay: TimeSpan.FromMilliseconds(250),
            breakerHandledEventsAllowedBeforeBreaking: 5,
            breakerDuration: TimeSpan.FromSeconds(30));
        services.AddScoped<IDataPortabilityExportService, DataPortabilityExportService>();
        services.AddScoped<IDataPortabilityImportService, DataPortabilityImportService>();
        services.AddScoped<IDataPortabilityService, DataPortabilityService>();
        services.AddScoped<IDataPortabilityGuardService, DataPortabilityGuardService>();
        services.AddScoped<IDataPortabilityApplicationService, DataPortabilityApplicationService>();
        services.AddScoped<IClaimsTransformation, UserFeatureClaimsTransformation>();
        services.AddHostedService<RobotsHostedService>();

        return services;
    }

    public static IServiceCollection AddValidation(this IServiceCollection services)
    {
        services.AddFluentValidationAutoValidation();
        services.AddValidatorsFromAssemblyContaining<InvestindoEmNegocio.Application.Validation.RegisterUserRequestValidator>();
        return services;
    }

    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwtOptions = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
                         ?? throw new InvalidOperationException("Configuração JWT não encontrada.");

        if (string.IsNullOrWhiteSpace(jwtOptions.SecretKey) || jwtOptions.SecretKey.StartsWith("CHANGE_ME"))
            throw new InvalidOperationException("JWT SecretKey não configurada ou usa valor placeholder. Configure via variável de ambiente.");

        services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwtOptions.Issuer,
                    ValidAudience = jwtOptions.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SecretKey))
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (string.IsNullOrEmpty(context.Token)
                            && context.Request.Cookies.TryGetValue(AuthCookieService.AccessTokenCookie, out var accessToken)
                            && !string.IsNullOrEmpty(accessToken))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    },
                    // Revogação imediata de sessão: sem isso, desativar um usuário ou trocar a
                    // senha não tem efeito sobre tokens já emitidos até eles expirarem (15 min).
                    // Deliberadamente sem cache aqui — é o trade-off "correção > micro-otimização"
                    // para a revogação ser de fato imediata, não "imediata em até N segundos".
                    OnTokenValidated = async context =>
                    {
                        var userIdClaim = context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
                        var tokenVersionClaim = context.Principal?.FindFirst(JwtTokenGenerator.TokenVersionClaim)?.Value;

                        if (!Guid.TryParse(userIdClaim, out var userId))
                        {
                            context.Fail("Token inválido.");
                            return;
                        }

                        var userRepository = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                        var user = await userRepository.GetByIdAsync(userId, context.HttpContext.RequestAborted);

                        if (user is null || !user.IsActive || user.TokenVersion.ToString() != tokenVersionClaim)
                        {
                            context.Fail("Sessão revogada.");
                        }
                    }
                };
            });

        return services;
    }
}
