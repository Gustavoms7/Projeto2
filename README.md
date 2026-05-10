# Otimização de Carteira com Sharpe Ratio em F#

**Disciplina:** Programação Funcional  
**Integrantes:**
- Gustavo Mendes da Silva
- Lucas Novais de Oliveira

---

## Descrição do Projeto

Este projeto implementa um **otimizador de carteiras de investimento** baseado no **Índice de Sharpe**, escrito inteiramente em **F#** e aplicando os princípios da programação funcional.

### O que é uma carteira de investimentos?

Uma carteira é um conjunto de ativos financeiros (ações, fundos, etc.) com pesos de alocação que determinam quanto do capital total é investido em cada ativo. O desafio é escolher quais ativos incluir e em quais proporções para maximizar o desempenho ajustado ao risco.

### O que é o Índice de Sharpe?

O Índice de Sharpe mede a relação entre o retorno e o risco de uma carteira. Quanto maior o Sharpe, melhor a carteira compensa o investidor pelo risco assumido:

```
Sharpe Ratio = Retorno Anualizado / Volatilidade Anualizada
```

onde:

```
Retorno Anualizado  = média(retornos diários) × 252
Volatilidade Anual  = desvio_padrão(retornos diários) × √252
```

O fator 252 representa o número convencional de pregões por ano. A taxa livre de risco é ignorada pois é constante para todas as carteiras — não afeta a comparação relativa.

---

## Dados de Entrada

**Arquivo:** `data/dow30_returns.csv`  
**Incluído no repositório:** sim

O arquivo contém retornos diários reais dos **30 ativos do Dow Jones Industrial Average (DJIA)**:

| Campo | Descrição |
|-------|-----------|
| Linha 1 | Nomes dos ativos (tickers): AAPL, AMGN, AMZN... |
| Linhas 2+ | Retornos diários de cada ativo, um dia por linha |
| Colunas | Uma por ativo (30 colunas) |
| Linhas de dados | 126 observações (≈ 6 meses de pregões) |

```
AAPL,AMGN,AMZN,AXP,BA,...
0.02223,0.02178,-0.00244,...
0.00522,0.00468,0.01586,...
```

> O arquivo **não possui coluna de data**. A ordem cronológica é determinada pela posição das linhas. Os retornos já estão calculados — o programa não converte preços em retornos.

---

## Metodologia

### 1. Escolha de subconjuntos de ativos

O espaço de busca é formado por todas as combinações possíveis de `k` ativos dentre os 30 disponíveis. Para cada combinação, geramos vetores de pesos aleatórios e calculamos o Sharpe Ratio de cada carteira resultante.

### 2. Simulação de pesos por Monte Carlo

Os pesos são amostrados usando a **distribuição uniforme no simplex unitário**: todos os pesos são positivos e somam exatamente 1, sem viés para nenhuma região do espaço de alocação. A técnica utilizada é a normalização de variáveis exponenciais independentes:

```fsharp
let weightsFromUniformSamples (samples: float[]) : Weights =
    let exponentials = samples |> Array.map (fun u -> -Math.Log(max u 1e-15))
    let total        = Array.sum exponentials
    exponentials |> Array.map (fun e -> e / total) |> Array.toList
```

Isso garante amostragem uniforme real no simplex, superior ao método ingênuo de normalizar valores uniformes diretamente.

### 3. O problema combinatório original

O enunciado propõe selecionar 20 ativos de 30 e testar 1 milhão de pesos por combinação:

| Cenário | Combinações C(N,k) | Pesos/combo | Total de carteiras |
|---------|--------------------|-------------|--------------------|
| Enunciado original | C(30,20) = **30.045.015** | 1.000.000 | ~**30 trilhões** |
| Adaptação (usado) | C(30,25) = **142.506** | 50 | **7.125.300** |

Nota: C(30,20) = C(30,10) pelo complemento. Com 1 milhão de pesos por combinação, o custo total é intratável em hardware doméstico.

### 4. Adaptação adotada

Utilizamos subconjuntos de **25 ativos** com **50 vetores de pesos** por combinação (valores padrão recomendados). Isso resulta em:

- **142.506 combinações** de ativos (C(30,25) = C(30,5))
- **7.125.300 carteiras avaliadas** no total
- Tempo de execução: poucos minutos com paralelismo

A redução de 30 trilhões para ~7 milhões mantém carteiras bem diversificadas (25 de 30 ativos disponíveis) e qualidade estatística suficiente para a amostragem Monte Carlo.

---

## Programação Funcional

### Funções puras

Todas as funções de cálculo financeiro são **puras**: sem efeitos colaterais, sem estado global, mesmo input sempre produz mesmo output.

```fsharp
// MarketData.fs
let mean (xs: float list) : float =
    match xs with
    | [] -> 0.0
    | _  -> List.sum xs / float xs.Length

// Portfolio.fs
let sharpeRatio (ret: float) (vol: float) : float =
    if vol <= 0.0 then System.Double.NegativeInfinity
    else ret / vol
```

### Imutabilidade

Todos os tipos (`AssetReturns`, `Portfolio`, `PortfolioStats`, `EvaluationResult`) são records F# imutáveis. Nenhum valor é modificado após a criação. A única exceção explicitamente justificada é o contador de progresso da simulação paralela (`Interlocked.Increment`), que pertence ao domínio de I/O e não afeta os cálculos.

### Funções de ordem superior

| Função | Onde é usada |
|--------|-------------|
| `List.map` | Extração de séries, cálculo de pesos, normalização |
| `List.map2` | Produto escalar pesos × retornos do dia |
| `List.fold` | Variância amostral, seleção da melhor carteira |
| `List.filter` | Filtragem de ativos com séries inválidas |
| `List.transpose` | Transposição da matriz ativos×dias para dias×ativos |
| `Array.Parallel.mapi` | Simulação paralela das combinações |
| `Array.choose` | Extração de valores de `Result` sem exceções |
| `Array.tryPick` | Coleta do primeiro erro de parsing |

### Pipeline (`|>`)

O fluxo de dados é expresso como uma cadeia de transformações, sem variáveis intermediárias desnecessárias:

```fsharp
// Program.fs — pipeline principal de preparação dos dados
toAssetReturns table
|> Array.toList
|> alignReturns
|> filterValidAssets cfg.MinDays

// Portfolio.fs — série de retornos da carteira sem indexação de lista
portfolio.Assets
|> List.map (fun a -> a.Returns)
|> List.transpose
|> List.map (portfolioDailyReturn portfolio.Weights)
```

### Tratamento de erros sem exceções

Erros são encapsulados em `Result` e `Option`, propagados com `Result.bind`:

```fsharp
parseHeader lines.[0]
|> Result.bind (fun tickers -> ...)
```

### Separação entre código puro e impuro

| Módulo | Pureza | Justificativa |
|--------|--------|---------------|
| `Types.fs` | **Puro** | Apenas definições de tipos |
| `MarketData.fs` | **Puro** | Funções matemáticas sem I/O |
| `Portfolio.fs` | **Puro** | Cálculos financeiros determinísticos |
| `Simulation.fs` | **Puro*** | *Cálculo puro; progresso é I/O isolado no nível mais externo |
| `CsvReader.fs` | **Misto** | Parsing é puro; leitura de arquivo é impura |
| `Program.fs` | **Impuro** | Orquestra I/O, leitura, escrita e exibição |

### Paralelismo seguro

A simulação usa `Array.Parallel.mapi` para processar combinações de ativos em paralelo. Isso é seguro porque:

- Cada combinação é **completamente independente**
- Não há **estado compartilhado** entre threads
- Cada thread recebe seu próprio `Random(seed + i)` — resultados **reproduzíveis**
- As funções de cálculo (`evaluatePortfolio`, `computeStats`) são **puras**

```fsharp
combosArr
|> Array.Parallel.mapi (fun i combo ->
    let localRng = Random(seed + i)   // RNG isolado por thread
    simulateCombination localRng weightsPerSub combo)
```

---

## Estrutura do Projeto

```
Projeto2/
├── src/
│   ├── PortfolioOptimizer.Core/        ← biblioteca (usada pelos testes)
│   │   ├── Types.fs                    tipos do domínio
│   │   ├── CsvReader.fs                leitura e parsing do CSV
│   │   ├── MarketData.fs               estatísticas descritivas e filtros
│   │   ├── Portfolio.fs                cálculo de Sharpe e avaliação
│   │   └── Simulation.fs              combinações, pesos e Monte Carlo
│   └── PortfolioOptimizer/             ← executável
│       └── Program.fs                  configuração e pipeline principal
│
├── tests/
│   └── PortfolioOptimizer.Tests/
│       └── Tests.fs                    testes unitários e property-based
│
├── data/
│   └── dow30_returns.csv               retornos diários reais (Dow Jones 30)
│
├── output/                             ← criada automaticamente na execução
│   └── results.txt
│
├── PortfolioOptimizer.sln
├── .gitignore
└── README.md
```

### Módulo `Types.fs`

Define todos os tipos do domínio com records e discriminated unions F#:
- `AssetReturns` — série temporal de retornos de um ativo
- `Portfolio` — subconjunto de ativos com pesos de alocação
- `PortfolioStats` — retorno anual, volatilidade e Sharpe calculados
- `EvaluationResult` — carteira + estatísticas
- `ParseError` / `DataError` — erros de domínio para tratamento sem exceções

### Módulo `CsvReader.fs`

Lê o CSV linha a linha e transpõe a matriz `[dias × ativos]` para séries por ativo `[ativo × dias]`. O parsing usa `Result.bind` para propagar erros sem lançar exceções. A leitura de arquivo é o único efeito colateral; todas as funções de parsing são puras.

### Módulo `MarketData.fs`

Implementa estatísticas descritivas puras com `List.fold`:
- `mean` — média aritmética
- `sampleVariance` — variância amostral (divisor n−1)
- `stdDev` — desvio padrão amostral
- `alignReturns` — trunca séries para o comprimento mínimo
- `filterValidAssets` — remove ativos com séries inválidas ou sem variação

### Módulo `Portfolio.fs`

Cálculos financeiros puros e compostos:
- `portfolioDailyReturn` — produto escalar pesos × retornos via `List.map2`
- `portfolioReturnSeries` — transposição via `List.transpose` + `List.map`
- `annualReturn` / `annualVolatility` — anualização por escala
- `computeStats` — composição das funções acima em um único resultado
- `evaluatePortfolio` — avalia uma carteira completa
- `findBestPortfolio` — seleciona o melhor resultado via `List.fold`

### Módulo `Simulation.fs`

- `combinations` — gera C(N,k) subconjuntos via recursão pura com pattern matching
- `weightsFromUniformSamples` — amostragem uniforme no simplex
- `generateWeightSamples` — gera n vetores de pesos usando RNG como parâmetro
- `simulateCombination` — avalia todas as carteiras de uma combinação
- `runSimulation` — execução paralela com progresso em tempo real
- `topN` — ranking por Sharpe com `List.sortByDescending`

### Módulo `Program.fs`

Ponto de entrada impuro. Lê argumentos da linha de comando, orquestra o pipeline de leitura → filtragem → simulação → ranking → saída, e grava o relatório em arquivo.

---

## Como Executar

### Pré-requisitos

- [.NET 8 SDK](https://dotnet.microsoft.com/download)

### Execução rápida (segundos)

```bash
dotnet run --project src/PortfolioOptimizer -- --subset 28 --weights 100
```

Avalia **43.500 carteiras** (C(30,28) = 435 combinações × 100 pesos).

### Execução padrão do trabalho

```bash
dotnet run --project src/PortfolioOptimizer -- --subset 25 --weights 50
```

Avalia **7.125.300 carteiras** (142.506 combinações × 50 pesos).

### Parâmetros disponíveis

| Parâmetro | Padrão | Descrição |
|-----------|--------|-----------|
| `--csv` | `data/dow30_returns.csv` | Caminho do arquivo de retornos |
| `--output` | `output/results.txt` | Caminho do arquivo de saída |
| `--subset` | `25` | Número de ativos por carteira |
| `--weights` | `500` | Vetores de pesos por combinação |
| `--seed` | `42` | Semente para reprodutibilidade |
| `--top` | `5` | Número de carteiras no ranking final |

---

## Testes

Os testes cobrem funções puras com casos unitários e property-based tests (FsCheck):

```bash
dotnet run --project tests/PortfolioOptimizer.Tests
```

**Cobertura:**
- `MarketData`: média, variância, desvio padrão, alinhamento, filtragem
- `Portfolio`: normalização de pesos, produto escalar, anualização, Sharpe, ranking
- `Simulation`: combinações C(n,k), amostragem no simplex, geração de pesos, topN
- `CsvReader`: transposição de retornos, integração com CSV real
- **Property-based:** normalização sempre soma 1, C(n,k) satisfaz fórmula binomial, `betterOf` é comutativo no máximo

---

## Saída

### No terminal

```
=== Otimizador de Carteira por Sharpe Ratio ===
Lendo: data/dow30_returns.csv
  Observações lidas: 126 | Ativos encontrados: 30
  Ativos válidos após filtro: 30

Iniciando simulação...
  Combinações de ativos : 142506
  Pesos por combinação  : 50
  Total de carteiras    : 7125300

  [  5.00%]  7126/142506 combinações | 3.2s decorridos | ETA ~58s
  [ 10.00%] 14251/142506 combinações | 6.4s decorridos | ETA ~58s
  ...
  [100.00%] 142506/142506 combinações | 64.1s decorridos | ETA ~0s

  Carteiras avaliadas: 7125300
```

### Em `output/results.txt`

```
================================================================
      OTIMIZAÇÃO DE CARTEIRA — SHARPE RATIO
================================================================
CSV:              data/dow30_returns.csv
Ativos por carteira: 25
Vetores de pesos: 50 por subconjunto
Semente aleatória: 42
================================================================

------------------------------------------------------------
Rank #1 | Sharpe: X.XXXX | Retorno Anual: XX.XX% | Volatilidade: XX.XX%
  AAPL       XX.XX%
  MSFT       XX.XX%
  UNH        XX.XX%
  ...
```

---

## Observações e Decisões de Projeto

### Adaptação de viabilidade computacional

O enunciado original é computacionalmente inviável: C(30,20) × 1.000.000 pesos resulta em ~30 trilhões de carteiras. A adaptação para C(30,25) × 50 pesos reduz esse número para 7.125.300 carteiras — uma redução de ~4 milhões de vezes — mantendo:

- Carteiras com alta diversificação (25 dos 30 ativos disponíveis)
- Qualidade estatística adequada para Monte Carlo
- Tempo de execução viável (minutos, não anos)

### Variância amostral (divisor n−1)

Usamos `n−1` no denominador da variância para obter um estimador não-viesado. Usar `n` subestimaria a volatilidade real em séries curtas como as nossas (126 observações).

### Separação Core/Exe

Os módulos de cálculo estão em `PortfolioOptimizer.Core` (biblioteca), e somente `Program.fs` está no executável. Isso permite que os testes referenciem a biblioteca sem conflito de `[<EntryPoint>]`, além de promover reutilização e testabilidade.

### `List.transpose` em vez de indexação

A transposição da matriz de retornos usa `List.transpose` em vez de acesso por índice (`a.Returns.[day]`). Acesso a listas por índice é O(n) em F#, tornando-se custoso quando repetido para cada dia e ativo. `List.transpose` é declarativo, sem indexação, e expressa a intenção com clareza.

### Reprodutibilidade com paralelismo

Cada thread recebe `Random(seed + i)`, onde `i` é o índice da combinação. Isso garante que o resultado é idêntico independentemente do número de cores disponíveis, tornando a simulação **determinística e reproduzível** para qualquer hardware.
