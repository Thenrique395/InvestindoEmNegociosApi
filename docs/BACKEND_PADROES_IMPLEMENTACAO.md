# Backend — Padrões de Implementação

Documento normativo para implementação e revisão técnica do backend real deste projeto.

## Objetivo

Este arquivo define o padrão obrigatório para:

- implementação de novas features
- correções de bugs
- refactors no backend
- revisão técnica e code review
- mudanças de contrato, persistência, autorização, billing e integrações

## O que este documento governa

Este documento deve responder:

- onde cada mudança deve ser implementada
- quando uma mudança exige revisão de contrato, autorização ou schema
- quais validações mínimas são obrigatórias
- quando a mudança deve ser bloqueada até ajuste adicional

Este documento não existe para repetir direção de produto ou arquitetura central.

Use também:

- `./API_CONTRATO_ERROS.md`
- `./AUTHORIZATION_MATRIX.md`

## Quando consultar este documento

- ao criar ou alterar controller, service, entidade, integração ou fluxo persistente
- ao revisar se uma mudança respeita a separação entre camadas
- ao decidir onde uma regra de negócio deve morar
- ao mudar contrato HTTP, autorização, comportamento de erro ou billing
- ao validar se a mudança tem testes e cuidados mínimos de persistência e segurança

## Regras obrigatórias de implementação

### Camadas e dependência

- `Domain` não depende de `Application`, `Infrastructure` ou `Controllers`
- `Application` não depende de `Infrastructure` diretamente por detalhe concreto
- `Controllers` não acessam `DbContext` diretamente
- integrações externas e persistência concreta ficam em `Infrastructure`
- regra de negócio relevante não deve ser empurrada para controller nem para detalhe de infraestrutura

### Responsabilidade por camada

- `Controllers`
  - recebem HTTP
  - traduzem request/response
  - aplicam autenticação, autorização e validação de entrada compatíveis com o contrato
  - delegam para serviço, fluxo ou caso de uso
- `Application`
  - orquestra casos de uso
  - concentra regra de aplicação, fluxo e coordenação entre dependências
  - decide o comportamento funcional da operação
- `Domain`
  - guarda conceitos de negócio mais estáveis
  - não conhece framework, banco, transporte ou detalhe operacional
- `Infrastructure`
  - implementa persistência
  - integra serviços externos
  - executa detalhes concretos de banco, auth, logging e integração

### Regras práticas de código

- controller fino: valida entrada, delega e retorna HTTP coerente
- métodos devem ser coesos, com nomes explícitos e sem duplicação evitável
- não espalhar acesso a banco em pontos arbitrários da aplicação
- não criar retorno de erro ad hoc fora do contrato normativo da API
- respostas de erro devem permanecer consistentes com `traceId`

## Regras obrigatórias de contrato HTTP

Toda mudança que tocar endpoint, DTO, payload, status code, policy ou erro deve revisar:

- `API_CONTRATO_ERROS.md`
- `AUTHORIZATION_MATRIX.md`
- consumidores impactados

Regras:

- não mudar comportamento HTTP crítico sem revisar documentação normativa
- não introduzir resposta nova fora de `application/problem+json` por conveniência local
- não usar exceção genérica como atalho para semântica de erro que a aplicação já conhece
- não mudar rota, payload ou status de endpoint consumido sem avaliar impacto em frontend, testes e documentação

### Paginação de listas

Existem duas convenções no código por razões históricas. Padronize as **novas** listas na convenção de envelope; não reescreva as existentes sem necessidade real (é mudança breaking de contrato).

- **Padrão para listas novas com paginação de servidor — envelope no corpo:**
  `PagedResult<T>(Items, TotalCount, Page, PageSize)` (ver `AccountDtos.cs` e `AccountTransactionsController`). O frontend consome `totalCount`/`page`/`pageSize`/`totalPages`/`hasNextPage` (ver `accounts.store.ts` como referência). Toda tela nova que precise paginar de fato **deve** usar este envelope.
- **Legado — array no corpo + paginação em headers:** a maioria das listas retorna `T[]` e escreve `X-Total-Count`/`X-Page`/`X-Page-Size` via `ListQueryHelper.WritePaginationHeaders`. Essas telas do frontend **não paginam** (buscam tudo) e não leem os headers. Mantidas como estão.

Regras:

- não adicionar endpoint de lista novo dependendo apenas de paginação por header
- só migrar um endpoint legado para `PagedResult` quando houver consumidor real de paginação no frontend (avaliar impacto em frontend, testes e documentação)
- não misturar as duas convenções no mesmo endpoint

## Regras obrigatórias de autorização

Toda mudança funcional sensível deve avaliar:

- policy usada
- role mínima efetiva
- feature gate
- impacto na matriz de autorização

Regras:

- backend continua sendo a fonte final de autorização
- mudança de `[Authorize]`, policy, feature ou proteção equivalente exige atualização da matriz normativa
- frontend pode refletir UX, mas não substitui a proteção real
- não liberar funcionalidade premium apenas por ocultação ou exibição em cliente

### Isolamento por proprietário (multi-tenant)

Todo endpoint que lê ou muta recurso de usuário deve garantir que o dado pertence ao usuário autenticado (`GetUserId()`), nunca a um id arbitrário do request. Padrões aceitos:

- carregar já escopado no banco: `repo.GetByIdAsync(id, userId, ...)` (ou equivalente, incluindo `SpaceId` no multi-tenant)
- ou carregar por id e verificar no serviço: `if (entity.UserId != userId) return null/false`
- recurso-filho (contribuição, fatura, pagamento) só depois de verificar o dono do recurso-pai
- carregar `User` sempre pelo `userId` do token (ou de token validado), nunca por id vindo do request

Regras:

- não retornar nem mutar recurso de usuário sem escopo por proprietário
- acesso cross-user apenas em endpoints de admin com policy de admin
- webhooks/integrações sem sessão operam por id do gateway e validam a origem por assinatura

## Regras obrigatórias de persistência e schema

> **O schema é EF Migrations, não SQL escrito à mão.** O `Infrastructure/Data/schema.sql` que
> as versões anteriores deste documento exigiam **não existe mais**: o schema virou migrations
> versionadas em `InvestindoEmNegocio/Migrations/`, aplicadas por `Migrate()` no boot.
> Corrigido em 2026-08-27, depois de a doc ficar apontando para um arquivo inexistente — e
> ainda como critério de bloqueio.

Toda mudança persistente exige revisão explícita de:

- a migration correspondente em `InvestindoEmNegocio/Migrations/` (EF Core)
- impacto em dados existentes
- impacto em bootstrap local e Docker
- impacto em testes de integração

Regras:

- mudança de modelo não pode ficar só em configuração local: precisa de migration gerada e versionada
- as migrations devem continuar suficientes para criar a base do zero (`Migrate()` roda no boot da API)
- inserts de parâmetros e dados-base devem permanecer idempotentes
- mudança destrutiva ou sensível exige estratégia explícita, não edição silenciosa
- se o dado já existir, o script deve inserir apenas o que ainda não existe ou complementar com segurança

## Regras obrigatórias de billing, auth e integrações

Mudanças nesses domínios exigem cuidado adicional.

### Billing

- não alterar fluxo de cobrança sem revisar estados, retry, downgrade, reconciliação e documentação
- não permitir ativação de premium sem base real de pagamento confirmado
- mudança em checkout, portal, webhook ou sincronização exige validação além de teste manual simples

### Auth e segurança

- não relaxar validação, autorização ou proteção de dados para destravar entrega
- não usar `UnauthorizedAccessException` como atalho genérico de regra de negócio
- não expor segredo, token, senha ou dado sensível em log

### Integrações externas

- falha de dependência externa deve manter semântica de erro coerente
- integração crítica exige caminho de erro explícito e observável
- integrações HTTP diretas (sem SDK oficial maduro, ex. Mercado Pago, Anthropic) seguem o mesmo
  molde: classe única injetando `HttpClient` + `IOptions<TOptions>`, `EnsureXConfigured()` lançando
  `AppProblemException` 503 quando a credencial está vazia, `EnsureSuccessAsync()` lançando 502 em
  erro do upstream — ver `MercadoPagoBillingGateway.cs` e `AnthropicClient.cs`
- `FinancialAssistantService.ChatAsync` chama a API da Anthropic (`IAnthropicClient.CompleteAsync`)
  pra gerar a resposta do assistente financeiro a partir do contexto já agregado do usuário
  (`FinancialAssistantPromptContextResponse` — sem extrato bruto, só agregados via
  `IAccountAnalyticsService`); se a chamada falhar (`AppProblemException`, `HttpRequestException`,
  `TaskCanceledException` — inclui chave não configurada e timeout), cai em fallback pro motor de
  regras local antigo (`BuildAnswer`, mantido no código de propósito), marcando
  `ReasonCode = "ok_fallback"` na resposta; a tela nunca quebra por falha do provedor externo
  nem por ambiente sem `Anthropic:ApiKey` configurada
- esse mesmo padrão de "IA com fallback determinístico" deve ser repetido em qualquer feature
  futura que chame um LLM externo — nunca deixar uma dependência de IA externa ser ponto único
  de falha de uma feature já existente

### Robôs (`IRobotTask`)

- robôs de automação implementam `IRobotTask` (`Application/Interfaces/IRobotTask.cs`) e retornam `RobotTaskExecutionResult`
- exemplos atuais: `MonthlySnapshotRobotTask`, `SubscriptionExpirationRobotTask`, `ReminderRobotTask`, `AiFinancialHealthRobotTask`
- `AiFinancialHealthRobotTask` roda no mesmo ciclo diário (`RobotsHostedService`), filtra só usuários com a feature `financial-assistant.access` (`AppFeatureMatrix.HasRoleFeature`) e chama o mesmo `IAiFinancialHealthService` que o endpoint on-demand usa — o cache de 20h é compartilhado entre o robô e o acesso do próprio usuário, então o que rodar primeiro no dia "paga" pelos dois; só cria notificação (`NotificationKind.AiHealthAlert`) quando o veredito não é "ok", evitando ruído quando está tudo bem
- quando um robô decide aplicar um efeito penalizador ou irreversível (ex.: downgrade de assinatura por `PastDue`) com base em estado que pode estar desatualizado, ele deve consultar a fonte externa autoritativa antes de agir (`GetSubscriptionAsync` do gateway resolvido via `IPaymentProviderResolver`/`UserSubscription.Provider` — o gateway de pagamento ou Mercado Pago, conforme a assinatura)
- se a fonte externa estiver indisponível, o robô deve degradar graciosamente e decidir pelo estado local, registrando log de aviso — nunca falhar silenciosamente nem travar a execução agendada
- robôs são administráveis via `/admin/robots` (execução manual, monitor de execução)

### LGPD e exclusão de conta

- exclusão de conta self-service usa anonimização (`User.Anonymize`), não exclusão física do registro de `users` — preserva auditoria e estatísticas sem manter PII
- `UserSubscriptions`, `BillingCheckouts` e `AuditLogs` são retidos pós-exclusão por exigência de retenção fiscal/trilha de segurança; não devem ser apagados em `RemoveUserDataAsync`
- qualquer nova entidade vinculada ao usuário precisa decidir explicitamente entre anonimização, retenção ou remoção — não assumir remoção física por padrão

### Multi-tenancy (Spaces)

O usuário pode ter mais de uma área/`Space` (ex.: finanças pessoais separadas de um negócio), cada uma opcionalmente protegida por senha. A área ativa da sessão viaja como claim `space_id` no JWT (mesma mecânica do `token_version`, ver `JwtTokenGenerator`), nunca como parâmetro de request — `RefreshToken` também guarda `SpaceId` para que um refresh silencioso preserve a área daquele dispositivo/sessão.

- 13 entidades financeiras têm `SpaceId` (as 9 originais + `LoanContract`, `LoanPayment`, `LoanAmortization` e `PlanHistoryEntry`, acrescentadas depois): `Account`, `Card`, `MoneyPlan`, `MoneyInstallment`, `MoneyPayment`, `AccountTransaction`, `InvestmentPosition`, `Goal`, `GoalContribution`. As demais ~17 entidades de configuração/usuário (perfil, preferências, assinatura etc.) permanecem globais por usuário, sem `SpaceId` — não adicionar `SpaceId` a uma entidade nova sem decidir explicitamente se ela é "por área" ou "por usuário"
- entidades "donas" (criadas diretamente por ação do usuário com uma área ativa: as 5 listadas no parágrafo anterior, exceto `MoneyInstallment`/`MoneyPayment`/`AccountTransaction`/`GoalContribution`) recebem o `SpaceId` via `ICurrentSpaceAccessor.RequireSpaceId()` no serviço de comando, no momento da criação
- entidades "derivadas" (`MoneyInstallment` nasce de `MoneyPlan`, `MoneyPayment` de `MoneyInstallment`, `AccountTransaction` de `Account`, `GoalContribution` de `Goal`) **herdam o `SpaceId` do pai já carregado** no construtor — nunca recebem um valor independente do contexto de request, mesmo tendo a própria coluna `SpaceId` para leitura/índice
- o isolamento por área é feito injetando `ICurrentSpaceAccessor` (`Application/Interfaces/ICurrentSpaceAccessor.cs`, registrado `Scoped`, lê a claim via `IHttpContextAccessor`) diretamente nos **repositórios** das 9 entidades — eles filtram `&& x.SpaceId == accessor.SpaceId` internamente nos métodos de listagem/busca, sem expor `spaceId` na assinatura pública da interface. Não threadar `spaceId` como parâmetro explícito por controllers/serviços consumidores — isso já foi tentado e descartado por multiplicar o raio de mudança em serviços que nada têm a ver com a entidade afetada (analytics, projeção de fluxo de caixa, importação, etc.)
- `ICurrentSpaceAccessor.SpaceId` é `Guid?` (nullable) e **nunca lança exceção** — fora de uma requisição HTTP autenticada (jobs em segundo plano como `MonthlySnapshotRobotTask`, ou o fluxo de login/registro antes do token existir) não há claim disponível, e o repositório trata `null` como "não filtrar por área" em vez de quebrar. Use `RequireSpaceId()` (lança `UnauthorizedAccessException` se ausente) só no ponto de criação de uma entidade "dona" dentro de uma requisição autenticada, nunca em código que também pode rodar fora de uma requisição
- toda entidade nova com `SpaceId` precisa: (1) coluna `NOT NULL` com backfill idempotente na migration, (2) `ICurrentSpaceAccessor` injetado no repositório, (3) se for unique index por `(UserId, X)`, avaliar se deve virar `(UserId, SpaceId, X)` — depende se a unicidade deveria valer por área ou globalmente por usuário (decisão de produto, não default automático)

## Regras mínimas de testes por tipo de mudança

### Regra ou fluxo interno

- teste unitário para a regra alterada
- cenário feliz e erro esperado

### Endpoint, banco ou fluxo crítico

- teste de integração para fluxo com banco ou endpoint crítico
- cobertura mínima do caminho principal e da rejeição esperada

### Billing, auth ou autorização

- não depender só de teste manual
- validar ao menos comportamento protegido, status esperado e erro coerente

Regra prática:

- mudança pequena ainda precisa proteger a regra tocada
- mudança crítica não deve sair só com confiança implícita

## Critérios de bloqueio

A mudança deve ser considerada incompleta quando ocorrer qualquer um destes casos:

- mudança de contrato sem revisão de consumidores ou docs normativas
- mudança de autorização sem revisão da matriz
- mudança persistente sem a migration correspondente
- mudança de billing sem revisão dos estados e impactos operacionais
- fluxo crítico alterado sem testes proporcionais
- controller recebendo regra de negócio relevante ou acesso direto indevido a banco

## Checklist de PR

- [ ] Respeita regras de camada.
- [ ] Sem acesso direto a `DbContext` no controller.
- [ ] Sem dependência indevida para detalhe concreto de `Infrastructure`.
- [ ] Contrato HTTP revisado quando a mudança tocar endpoint, DTO, status ou erro.
- [ ] Matriz de autorização revisada quando a mudança tocar policy, role ou feature.
- [ ] Migration gerada e versionada quando houver mudança persistente.
- [ ] Inserts idempotentes revisados para tabelas de parâmetros e dados-base.
- [ ] Testes adicionados ou atualizados de forma proporcional ao risco.
- [ ] Logs e segredos revisados.

## Sinais de implementação ruim

- controller com regra de negócio relevante
- serviço de aplicação acoplado a detalhe concreto sem necessidade
- acesso a banco espalhado em pontos errados
- falta de teste em fluxo crítico alterado
- mudança persistente sem atualização do SQL versionado ou sem considerar impacto em dados
- mudança de contrato ou autorização sem revisão documental correspondente

## Persistência e segurança: complemento de 2026-11-15

- Runtime e SDK do projeto: .NET 10; respeitar `global.json`. Para migrations usar a factory de design time, com `IEN_MIGRATIONS_CONNECTION` explícita quando necessário.
- Dados financeiros por espaço incluem `MonthlyBudgetItem` e `MonthlyFinancialSnapshot`. Toda leitura/escrita usa o espaço ativo; tarefas agendadas percorrem os espaços com `ISpaceExecutionScope`, restaurando o contexto ao sair.
- Atualizações EF usam entidades rastreadas; consultas somente leitura usam `AsNoTracking`. Status derivados não devem depender de reconsulta que ignore alterações ainda não salvas. Exclusão de lançamentos inclui pagamentos e seus estornos.
- Comprovantes ficam em armazenamento privado persistido em `/app/storage`; acesso via controller autorizado e escopo do pagamento. Arquivos legados exigem backup e migração de volume antes de substituir containers antigos.
- Executar autenticação antes do rate limiter. Cabeçalhos encaminhados só são aceitos dos proxies/redes explicitamente confiáveis; não ler IP diretamente de cabeçalhos enviados pelo cliente.
- Testes de migrations PostgreSQL exigem `IEN_TEST_POSTGRES` apontando para banco descartável. Não executar contra bases reais. CI configura o serviço isolado.
