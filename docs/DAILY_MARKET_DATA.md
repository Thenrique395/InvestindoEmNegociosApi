# Cotações diárias

Implementação de 2026-11-26. Fonte técnica para configuração, cobertura e validação.

## Comportamento

`MarketData:Provider=daily` usa a tabela compartilhada `daily_market_prices`, sem consultar provedores na requisição do usuário. `RoboCotacoesDiarias` coleta apenas os instrumentos das posições com quantidade positiva de usuários ativos, deduplicados entre usuários/espaços. Não envia identidade, posição ou quantidade aos provedores. Cotações são públicas e globais; posições continuam isoladas pelos repositórios existentes.

A migration `AddDailyMarketPrices` cria a tabela. A chave `(Symbol, Date)` evita duplicidade; upsert atômico aceita retificações, preserva precisão de 12 casas e funciona com execuções concorrentes. Cada fonte grava em uma transação própria. Erros não apagam o histórico nem substituem preço por zero. Falhas, inclusive após sucesso de outra fonte, chegam ao monitor como execução com falha; nova execução é idempotente. Ativos sem mapeamento e preços ausentes são registrados em log.

O robô participa do agendamento já existente (`RobotsHostedService` / parâmetros de robôs), não cria outro scheduler. Respeita o interruptor `Modules:Disabled`: enquanto contiver `investments`, não consulta fontes nem percorre posições. O horário é o configurado em UTC nos parâmetros de robôs (padrão 08:00 UTC = 05:00 em Recife). Robôs automáticos também precisam estar habilitados. Execução manual: selecionar `RoboCotacoesDiarias` no monitor administrativo existente.

## Cobertura

| Fonte | Identificação | Preço / janela reprocessada |
|---|---|---|
| B3 COTAHIST | ticker brasileiro, extraído de posições ACOES/FUNDOS em BRL | fechamento do mercado à vista (010), convertido pelo fator de cotação; até 10 dias corridos anteriores por padrão |
| CVM | CNPJ do fundo/classe; subclasse explícita quando existir | VL_QUOTA; arquivos de M e M-1 para receber retificações |
| Tesouro Transparente | tipo exato do título e data exata de vencimento | PU Venda Manha; últimos dois meses |
| Binance Spot pública | par exato e moeda de cotação verificada no exchangeInfo | fechamento das últimas 60 velas diárias, em UTC |

Não importa a data corrente em nenhuma fonte. A primeira carga não cria cinco anos de histórico: os períodos maiores retornam somente os dados disponíveis desde a janela inicial e as coletas posteriores. Interrupções maiores que essas janelas exigem backfill separado. Retificações anteriores a M-1 da CVM não são reprocessadas automaticamente.

COTAHIST não é ajustado por proventos, desdobramentos ou inflação; histórico de preços não equivale a rentabilidade total. O PU do Tesouro é uma referência da manhã, não fechamento nem garantia de preço de execução. A CVM pode publicar com atraso. Uma cota de fundo fechado negociado em bolsa e a cota patrimonial não são intercambiáveis: FIIs/ETFs pelo ticker usam B3; um mapeamento CVM é explícito.

CDB, LCI, LCA, imóveis e veículos permanecem com valores manuais/preço médio; não se inventa saldo nem se aplica CDI sem contrato, datas e regras do investimento. Bolsas estrangeiras e conversão cambial automática ainda não têm importador. Cripto depende da existência do par naquela bolsa; USDT não é USD. Não há cobertura universal gratuita garantida.

## Contrato consumido pelo frontend

Rotas de market data, status e policies permanecem iguais (`feature.investments.access`). `MarketQuoteResponse.LastUpdatedUtc` identifica a **data de referência** à meia-noite UTC para o provider diário, não a hora da coleta. Sem dados, preço e data são nulos. Perfil/fundamentos não são fornecidos pela base diária.

`InvestmentPositionDto` ganhou o campo opcional `marketAsOf` (`yyyy-MM-dd`). A lista mostra essa data ao lado do preço e a fonte no título do valor. O enriquecimento só aplica preços na mesma moeda da posição. Sem preço, a UI mantém o fallback explicitamente rotulado como preço médio. Cache de apresentação existente pode levar até `QuoteCacheMinutes` (5 minutos) para refletir uma coleta.

## Configuração

Configuração versionada: provider `daily`, coleta habilitada, instrumentos manuais vazios. O módulo continua congelado conforme a configuração anterior. B3 e cripto começam desligadas separadamente: B3 exige acompanhar a estabilidade do acesso e as regras de uso no produto; dados da bolsa cripto também dependem das condições de utilização dessa fonte. Não houve ativação em produção.

Exemplo de mapeamentos (identificadores para demonstrar configuração, não recomendações de investimento):

```json
{
  "MarketData": {
    "Provider": "daily",
    "Daily": {
      "Enabled": true,
      "B3Enabled": false,
      "CryptoEnabled": false,
      "B3LookbackDays": 10,
      "Instruments": [
        {
          "Asset": "Meu fundo",
          "Symbol": "CVM:00017024000153",
          "Source": "cvm",
          "ExternalId": "00017024000153",
          "Currency": "BRL"
        },
        {
          "Asset": "Meu Tesouro Selic 2027",
          "Symbol": "TD:SELIC:2027-03-01",
          "Source": "treasury",
          "ExternalId": "Tesouro Selic|2027-03-01",
          "Currency": "BRL"
        },
        {
          "Asset": "Bitcoin",
          "Symbol": "BTCBRL",
          "Source": "crypto",
          "ExternalId": "BTCBRL",
          "Currency": "BRL"
        }
      ]
    }
  }
}
```

`Asset` é o texto exato cadastrado na posição (comparação sem diferenciar caixa), junto com a moeda. Não reutilizar um `Symbol` para outro instrumento ou moeda: ele é a identidade histórica. Configurações duplicadas/conflitantes falham no startup. Mapeamentos explícitos têm precedência. CNPJ no nome de uma posição FUNDOS em BRL é reconhecido automaticamente; esse CNPJ é do fundo, não exige uma empresa do usuário. Se houver subclasses, usar ExternalId `CNPJ|ID_SUBCLASSE`, com Symbol próprio: nunca se escolhe uma subclasse arbitrariamente. Posições CRIPTO chamadas `BTC`, `ETH` etc. usam automaticamente o par símbolo+moeda da posição, condicionado à habilitação da fonte e existência do par.

Para operação, configurar os mapeamentos necessários, remover somente `investments` da lista de módulos desativados quando esse módulo for liberado e habilitar as fontes pretendidas nas condições aplicáveis. A coleta CVM/Tesouro não exige token ou cadastro de pessoa jurídica. `BrapiToken` continua compatível com o provider legado `free`, selecionável explicitamente; não é usado pelo provider `daily`.

## Fontes oficiais

- [B3: cotações históricas](https://www.b3.com.br/pt_br/market-data-e-indices/servicos-de-dados/market-data/historico/mercado-a-vista/cotacoes-historicas/)
- [B3: layout COTAHIST](https://www.b3.com.br/data/files/33/67/B9/50/D84057102C784E47AC094EA8/SeriesHistoricas_Layout.pdf)
- [CVM: Informe Diário e licença ODbL](https://dados.cvm.gov.br/dataset/fi-doc-inf_diario)
- [Tesouro: preços, taxas e licença ODbL](https://www.tesourotransparente.gov.br/ckan/dataset/taxas-dos-titulos-ofertados-pelo-tesouro-direto)
- [Binance: documentação oficial da API pública](https://github.com/binance/binance-spot-api-docs/blob/master/rest-api.md)

Acesso público não confirma direito irrestrito de redistribuição. Manter atribuição das fontes; condições ODbL e uso de dados B3/cripto precisam ser consideradas antes da liberação do produto. O importador não contorna captcha, autenticação ou HTTP 403.

## Validação em 2026-11-26

- Testes com SQLite real: idempotência, correção de preço, data de referência, leitura do histórico.
- PostgreSQL 16 descartável: cadeia de migrations aplicada duas vezes, upserts concorrentes e precisão de cota da CVM.
- Testes determinísticos: layout/fator/mercado B3; CNPJ/subclasse CVM; título/vencimento/PU Tesouro; exclusão de vela cripto aberta e validação de moeda; interrupção pelo módulo; falha parcial; enriquecimento sem mistura de moedas.
- Testes externos explícitos: CVM, Tesouro e BTCBRL passaram usando os importadores .NET reais. Rodar com `IEN_TEST_MARKET_LIVE=1 dotnet test --filter FullyQualifiedName~DailyMarketDataLiveTests`. A suíte normal os ignora para não depender da rede.
- B3: a primeira tentativa retornou HTTP 403. Na revalidação completa do robô em 2026-11-26, o download respondeu HTTP 200 e importou duas cotações reais de PETR4, com data mais recente em 2026-11-25. Acesso externo confirmado nessa execução; a oscilação anterior continua sendo um risco operacional.
- Web: typecheck, handoff, testes unitários, build de produção e audits; Playwright com resposta interceptada validou data/fonte e ausência de overflow em 1440, 1024 e 390 px. Evidências em `InvestindoEmNegociosWeb/docs/capturas-visuais/cotacoes-diarias-*.png`. Essa interceptação valida a UI, não acesso real à B3.
- Não houve implantação nem alteração de parâmetros de ambientes reais.


## Execução completa do robô com fontes reais — 2026-11-26

Novo teste reproduzível em `InvestindoEmNegocio.Tests/DailyMarketRobotLiveTests.cs`. Usa as inscrições reais de dependências da API, `IRobotRunner`, `RoboCotacoesDiarias`, importadores HTTP reais, PostgreSQL 16 descartável, migrations, serviços de consulta e enriquecimento de posições. O módulo é habilitado somente na configuração isolada do teste. Apenas este robô é instanciado; nenhum outro robô de billing/IA ou serviço hospedado é iniciado.

| Fonte / instrumento de amostra | Linhas reais gravadas | Última data de referência |
|---|---:|---|
| CVM / CNPJ 00.017.024/0001-53 | 36 | 2026-11-24 |
| Tesouro / Selic com vencimento 2027-03-01 | 40 | 2026-11-25 |
| Binance / BTCBRL | 59 | 2026-11-25 |
| B3 / PETR4 (execução separada) | 2 | 2026-11-25 |

- Primeira execução CVM/Tesouro/BTCBRL: sucesso, 135 linhas gravadas, cerca de 77 segundos.
- Leitura por `IMarketDataService` e enriquecimento: os três instrumentos retornaram o preço do último registro, a fonte e a data corretos; histórico conferido com o banco.
- Segunda execução das mesmas três fontes: sucesso, **0 alterações**, **135 linhas**, nenhuma chave duplicada; dois registros de sucesso no monitor.
- Execução B3: sucesso, duas linhas reais de PETR4 importadas. A fixture de preço anterior presente nesse cenário serve apenas à verificação de retenção em caso de indisponibilidade; não entra na contagem de preços reais. O ramo de indisponibilidade não foi acionado nessa revalidação.
- Resultado: dois testes externos completos aprovados em aproximadamente 2 min 45 s. Regressão backend com PostgreSQL descartável: 726 aprovados e cinco testes externos ignorados na suíte normal.

Para reproduzir, configurar `IEN_TEST_POSTGRES` para PostgreSQL **descartável** e executar na API:

```sh
IEN_TEST_MARKET_LIVE=1 dotnet test InvestindoEmNegocio.Tests/InvestindoEmNegocio.Tests.csproj --filter FullyQualifiedName~DailyMarketRobotLiveTests --logger 'console;verbosity=detailed'
```

Os testes criam e removem schemas próprios e imprimem quantidades, preços e datas nos resultados. O cenário B3 é diagnóstico: em caso de falha externa, exige log de falha no monitor e retenção do preço de fixture; seu resultado detalhado distingue acesso bem-sucedido de indisponibilidade. Aprovação desse cenário isoladamente não significa que o acesso externo funcionou: conferir `B3 ACCESS: success=true` no relatório.

O executor e a coleta foram validados. Não houve espera pelo horário diário do `RobotsHostedService`, deploy ou habilitação de módulo em ambiente real. Essa validação não comprova cobertura de outros instrumentos nem permissão comercial de redistribuição dos dados.
