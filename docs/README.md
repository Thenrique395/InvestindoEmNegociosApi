# Documentação do Backend

Este diretório concentra os documentos normativos e operacionais da API.

## Objetivo deste índice

Este arquivo existe para:

- apontar a fonte de verdade técnica do backend
- separar documentação central de produto da documentação específica da API
- reduzir duplicação entre código, playbooks e contratos
- deixar claro quando consultar cada documento deste diretório

## Leitura rápida

Use este diretório quando a dúvida for sobre:

- contrato HTTP, payload e comportamento de erro
- autorização real por role, feature ou policy
- padrão de implementação do backend
- playbooks operacionais e documentação técnica específica da API
- operação técnica da API, incluindo billing e assinatura

Não use este diretório como fonte principal para:

- oferta comercial
- ICP, planos e copy
- regra transversal de produto fora do escopo técnico da API
- documentação do frontend

## Visão rápida da API

Esta aplicação é a API principal do produto `Investindo em Negócios`.

Ela cobre:

- autenticação, sessão e autorização
- onboarding, perfil, preferências e LGPD
- despesas, receitas, orçamento mensal, metas, contas, cartões e ledger
- importações financeiras e portabilidade
- investimentos, patrimônio, empréstimos, simulador de cenários, relatórios mensais e snapshots
- billing, assinatura e integração com Mercado Pago
- área administrativa, parâmetros e robôs

## Visão resumida da solução

Componentes principais da solução:

- backend API: `InvestindoEmNegociosApi/InvestindoEmNegocio`
- frontend web consumidor: `../../InvestindoEmNegociosWeb/investindoEmNegociosWeb`
- banco principal: PostgreSQL

Fluxo principal:

1. o frontend autentica e consome a API
2. a API aplica autorização, regra de negócio e integrações externas
3. a persistência principal acontece no PostgreSQL

## Stack principal

- ASP.NET Core 9
- EF Core + Npgsql
- JWT + refresh token
- OpenAPI/Scalar
- Serilog + OpenTelemetry
- Mercado Pago para billing (único gateway desde 2026-11-23)
- Docker Compose para ambiente local

## Relação com a documentação central

- o mapa principal da documentação compartilhada desta pasta de trabalho está em [Documentacao/README.md](</Users/henriquesantos/Documents/my second brain/Investindo em Negocio/Documentacao/README.md>)
- estratégia de produto, oferta, planos e regras comerciais vivem no Obsidian em [01-produto/](</Users/henriquesantos/Documents/my second brain/Investindo em Negocio/Documentacao/01-produto>)
- este diretório deve conter apenas documentação técnica e operacional específica da API
- quando houver conflito, contratos e padrões do backend continuam sendo fonte final para comportamento técnico da API

Regra prática:

- use o mapa do Obsidian para descobrir qual documento humano consultar
- use este diretório quando a dúvida for específica da API
- se a dúvida for de produto ou oferta, volte para a documentação central

## Quando consultar este diretório

- ao mudar contrato HTTP, status code ou payload de erro
- ao mexer em policies, roles, features ou autorização efetiva
- ao revisar padrões de implementação do backend
- ao validar cobertura, smoke tests ou playbooks operacionais
- ao operar billing, saldo/transações ou fluxos críticos específicos da API

## Agente local

Este diretório possui um agente operacional específico para o backend:

- [Agent.md](./Agent.md)

Regra:

- este arquivo orienta a execução do Codex no escopo da API
- a documentação deste diretório continua sendo a fonte de verdade técnica do backend
- quando houver conflito de execução, `../../Agent.md` prevalece como regra geral da pasta de trabalho

## Documentos principais

### Normativos

- [BACKEND_PADROES_IMPLEMENTACAO.md](./BACKEND_PADROES_IMPLEMENTACAO.md)
  - usar para padrões de código, limites de camada e expectativas mínimas por mudança
- [AUTHORIZATION_MATRIX.md](./AUTHORIZATION_MATRIX.md)
  - usar para acesso real por endpoint, role, feature e policy
- [API_CONTRATO_ERROS.md](./API_CONTRATO_ERROS.md)
  - usar para formato, consistência e comportamento de erros da API

### Playbooks operacionais

- [DEPLOY_GITHUB_ENVIRONMENTS.md](./DEPLOY_GITHUB_ENVIRONMENTS.md)
  - usar para configurar `development` e `production` no GitHub sem `.env` versionado

### Backlog técnico específico

- [BILLING_COMMUNICATION_BACKLOG.md](./BILLING_COMMUNICATION_BACKLOG.md)
  - usar para backlog de e-mails/notificações de billing por evento de assinatura, com status atual de implementação
  - direção de produto (tom, janela de recuperação, downgrade) continua em [regras-de-negocio.md](</Users/henriquesantos/Documents/my second brain/Investindo em Negocio/Documentacao/01-produto/regras/regras-de-negocio.md>) e [03-decisoes/](</Users/henriquesantos/Documents/my second brain/Investindo em Negocio/Documentacao/03-decisoes>)

### Cotações diárias

- [DAILY_MARKET_DATA.md](./DAILY_MARKET_DATA.md): fontes, identificadores, configuração do robô, persistência, contrato de datas, evidências e limites de cobertura.

### Schema e persistência versionada

- o schema versionado do backend são as migrations EF em `InvestindoEmNegocio/Migrations/`
- esse arquivo é a referência SQL única para evolução persistente do banco neste repositório
- no fluxo Docker, o banco deve ficar saudável primeiro; a própria API aplica as migrations no boot (`Migrate()`), sem bootstrap SQL separado
- nesse fluxo, a API principal sobe com bootstrap de schema desabilitado

## Como validar

- build: `dotnet build InvestindoEmNegociosApi/InvestindoEmNegocio/InvestindoEmNegocio.csproj`
- testes: `dotnet test InvestindoEmNegociosApi/InvestindoEmNegocio.sln /p:UseAppHost=false`
- compose: `docker compose -f InvestindoEmNegociosApi/docker-compose.yml config`

## Operação e ambiente

Informações de endpoint público e credenciais podem variar por ambiente e não devem ser tratadas como fonte fixa neste arquivo.

Use:

- `appsettings` e variáveis de ambiente para configuração
- `docker-compose.yml` para bootstrap local
- health checks e OpenAPI do ambiente ativo para validação operacional
- documentação central no Obsidian para direção de produto e regras transversais

## Pipeline de deploy

O detalhe operacional de deploy nao deve ficar duplicado neste indice.

Use:

- [DEPLOY_GITHUB_ENVIRONMENTS.md](./DEPLOY_GITHUB_ENVIRONMENTS.md)
  - para configuracao de `development` e `production`
  - para secrets/vars e aprovacao manual no GitHub
  - para o fluxo de promocao `DEV -> PRD`

## Atalho por tipo de dúvida

- como implementar no backend: `BACKEND_PADROES_IMPLEMENTACAO.md`
- quem pode acessar o quê: `AUTHORIZATION_MATRIX.md`
- como a API deve responder erro: `API_CONTRATO_ERROS.md`
- como configurar deploy `DEV -> PRD`: `DEPLOY_GITHUB_ENVIRONMENTS.md`
- o que falta implementar nas comunicações de billing: `BILLING_COMMUNICATION_BACKLOG.md`

## O que não deve viver aqui

- copy comercial
- definição de oferta, planos e ICP
- regra comercial transversal já consolidada no `docs/` central
- documentação do frontend web

Regra prática:

- se a dúvida for sobre comportamento do produto como oferta, comece em [visao-e-oferta-do-produto.md](</Users/henriquesantos/Documents/my second brain/Investindo em Negocio/Documentacao/01-produto/estrategia/visao-e-oferta-do-produto.md>)
- se a dúvida for sobre regra funcional transversal, comece em [regras-de-negocio.md](</Users/henriquesantos/Documents/my second brain/Investindo em Negocio/Documentacao/01-produto/regras/regras-de-negocio.md>)
- se a dúvida for sobre estrutura técnica da API, contratos ou operação backend, use este diretório

## Regra de manutenção

- padrões técnicos do backend vivem apenas aqui
- mudança de policy ou acesso exige atualização simultânea de código e `AUTHORIZATION_MATRIX.md`
- mudança relevante em comportamento de erro exige atualização de `API_CONTRATO_ERROS.md`
- mudança em playbook operacional exige atualização do documento correspondente neste diretório
- se um novo documento técnico do backend passar a ser consultado com frequência, ele deve ser listado neste índice

## Quando atualizar este README

- quando surgir um novo documento normativo do backend
- quando a função de um documento existente mudar
- quando o fluxo principal de consulta do diretório deixar de refletir a realidade
