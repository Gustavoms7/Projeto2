module PortfolioOptimizer.Tests

open System
open Expecto
open FsCheck
open PortfolioOptimizer.Types
open PortfolioOptimizer.MarketData
open PortfolioOptimizer.Portfolio
open PortfolioOptimizer.Simulation
open PortfolioOptimizer.CsvReader

// ── Helpers de teste ─────────────────────────────────────────────────────────

let approxEq (eps: float) (a: float) (b: float) = abs (a - b) < eps
let approxEq4 = approxEq 1e-4
let approxEq9 = approxEq 1e-9

let makeAsset ticker returns = { Ticker = ticker; Returns = returns }

// ── Testes de MarketData ──────────────────────────────────────────────────────

let marketDataTests =
    testList "MarketData" [
        test "mean de lista vazia retorna 0" {
            Expect.equal (mean []) 0.0 "mean [] deve ser 0"
        }

        test "mean de [1;2;3] é 2" {
            Expect.isTrue (approxEq9 (mean [1.0; 2.0; 3.0]) 2.0) "mean [1;2;3]"
        }

        test "mean de singleton retorna o próprio valor" {
            Expect.isTrue (approxEq9 (mean [7.5]) 7.5) "mean [7.5]"
        }

        test "sampleVariance de lista com um elemento retorna 0" {
            Expect.equal (sampleVariance [5.0]) 0.0 "variância de singleton"
        }

        test "sampleVariance de [2;4;4;4;5;5;7;9] ≈ 4.571" {
            // Variância conhecida: 32/7 ≈ 4.5714
            let xs = [2.0; 4.0; 4.0; 4.0; 5.0; 5.0; 7.0; 9.0]
            Expect.isTrue (approxEq4 (sampleVariance xs) (32.0/7.0)) "variância amostral"
        }

        test "stdDev é raiz da variância" {
            let xs = [1.0; 2.0; 3.0; 4.0; 5.0]
            Expect.isTrue (approxEq9 (stdDev xs) (sqrt (sampleVariance xs))) "stdDev = sqrt(var)"
        }

        test "alignReturns trunca para o comprimento mínimo" {
            let a1 = makeAsset "A" [0.1; 0.2; 0.3]
            let a2 = makeAsset "B" [0.1; 0.2]
            let aligned = alignReturns [a1; a2]
            let lengths = aligned |> List.map (fun a -> a.Returns.Length)
            Expect.equal lengths [2; 2] "ambos truncados para 2"
        }

        test "filterValidAssets remove ativos com retornos constantes" {
            let flat    = makeAsset "FLAT" (List.replicate 100 0.0)
            let normal  = makeAsset "NORM" [ for i in 1..100 -> float i * 0.001 ]
            let result  = filterValidAssets 10 [flat; normal]
            Expect.equal (result |> List.map (fun a -> a.Ticker)) ["NORM"] "apenas NORM sobrevive"
        }

        test "filterValidAssets remove ativos com poucos dias" {
            // LONG precisa de retornos variados (não constantes) para sobreviver ao filtro de stdDev.
            let short  = makeAsset "SHORT" [0.1; 0.2]
            let long_  = makeAsset "LONG"  [ for i in 1..100 -> float i * 0.001 ]
            let result = filterValidAssets 50 [short; long_]
            Expect.equal (result |> List.map (fun a -> a.Ticker)) ["LONG"] "apenas LONG sobrevive"
        }
    ]

// ── Testes de Portfolio ───────────────────────────────────────────────────────

let portfolioTests =
    testList "Portfolio" [
        test "normalizeWeights normaliza para somar 1" {
            match normalizeWeights [1.0; 2.0; 3.0] with
            | None   -> failtest "não deveria retornar None"
            | Some w ->
                Expect.isTrue (approxEq9 (List.sum w) 1.0) "soma dos pesos = 1"
        }

        test "normalizeWeights retorna None para lista de zeros" {
            Expect.equal (normalizeWeights [0.0; 0.0]) None "zeros → None"
        }

        test "normalizeWeights rejeita pesos com NaN" {
            Expect.equal (normalizeWeights [1.0; nan]) None "NaN → None"
        }

        test "normalizeWeights rejeita pesos infinitos" {
            Expect.equal (normalizeWeights [1.0; infinity]) None "infinity → None"
        }

        test "normalizeWeights rejeita pesos negativos" {
            Expect.equal (normalizeWeights [-1.0; 2.0]) None "peso negativo → None"
        }

        test "areValidWeights aceita pesos normalizados" {
            Expect.isTrue (areValidWeights 1e-9 [0.5; 0.3; 0.2]) "pesos válidos"
        }

        test "areValidWeights rejeita pesos negativos" {
            Expect.isFalse (areValidWeights 1e-9 [-0.1; 1.1]) "pesos negativos inválidos"
        }

        test "areValidWeights rejeita pesos que não somam 1" {
            Expect.isFalse (areValidWeights 1e-9 [0.3; 0.3]) "soma ≠ 1 inválido"
        }

        test "portfolioDailyReturn com pesos iguais retorna média dos retornos" {
            let weights = [0.5; 0.5]
            let dayReturns = [0.02; 0.04]
            let result = portfolioDailyReturn weights dayReturns
            Expect.isTrue (approxEq9 result 0.03) "retorno = média ponderada"
        }

        test "portfolioDailyReturn com peso 100% em um ativo retorna o retorno desse ativo" {
            let weights = [1.0; 0.0]
            let dayReturns = [0.05; 0.02]
            Expect.isTrue (approxEq9 (portfolioDailyReturn weights dayReturns) 0.05) "100% em A"
        }

        test "annualReturn anualiza corretamente" {
            // média diária = 0.001, retorno anual esperado = 0.001 * 252
            let daily = List.replicate 252 0.001
            Expect.isTrue (approxEq9 (annualReturn daily) 0.252) "retorno anualizado"
        }

        test "annualVolatility anualiza corretamente" {
            // σ diária conhecida → deve ser multiplicada por sqrt(252)
            let xs = [0.01; -0.01; 0.02; -0.02; 0.0]
            let sigma = stdDev xs
            Expect.isTrue (approxEq9 (annualVolatility xs) (sigma * sqrt 252.0)) "vol anualizada"
        }

        test "sharpeRatio retorna -inf para volatilidade zero" {
            Expect.equal (sharpeRatio 0.1 0.0) Double.NegativeInfinity "vol=0 → -inf"
        }

        test "sharpeRatio calcula corretamente" {
            Expect.isTrue (approxEq9 (sharpeRatio 0.12 0.15) 0.8) "Sharpe = 0.12/0.15"
        }

        test "betterOf seleciona resultado com maior Sharpe" {
            let stats s = { AnnualReturn = 0.1; AnnualVolatility = 0.1; SharpeRatio = s }
            let r1 = { Portfolio = { Assets = []; Weights = [] }; Stats = stats 0.5 }
            let r2 = { Portfolio = { Assets = []; Weights = [] }; Stats = stats 1.2 }
            Expect.equal (betterOf r1 r2) r2 "r2 tem Sharpe maior"
        }

        test "betterOf trata NaN como pior valor possível" {
            let stats s = { AnnualReturn = 0.1; AnnualVolatility = 0.1; SharpeRatio = s }
            let rNaN  = { Portfolio = { Assets = []; Weights = [] }; Stats = stats nan }
            let rGood = { Portfolio = { Assets = []; Weights = [] }; Stats = stats 1.0 }
            // NaN deve perder independentemente da ordem dos argumentos.
            Expect.equal (betterOf rNaN rGood).Stats.SharpeRatio 1.0 "NaN perde (a=NaN)"
            Expect.equal (betterOf rGood rNaN).Stats.SharpeRatio 1.0 "NaN perde (b=NaN)"
        }

        test "findBestPortfolio retorna None para lista vazia" {
            Expect.equal (findBestPortfolio []) None "lista vazia → None"
        }

        test "findBestPortfolio encontra o melhor entre vários" {
            let stats s = { AnnualReturn = 0.1; AnnualVolatility = 0.1; SharpeRatio = s }
            let mkResult s = { Portfolio = { Assets = []; Weights = [] }; Stats = stats s }
            let results = [mkResult 0.3; mkResult 1.5; mkResult 0.7]
            match findBestPortfolio results with
            | None   -> failtest "não deveria retornar None"
            | Some r -> Expect.isTrue (approxEq9 r.Stats.SharpeRatio 1.5) "melhor Sharpe = 1.5"
        }
    ]

// ── Testes de Simulation ──────────────────────────────────────────────────────

let simulationTests =
    testList "Simulation" [
        test "combinations de tamanho 0 retorna [[]]" {
            Expect.equal (combinations 0 [1;2;3]) [[]] "C(n,0) = 1 combinação vazia"
        }

        test "combinations de tamanho > lista retorna []" {
            Expect.equal (combinations 5 [1;2;3]) [] "k > n → vazio"
        }

        test "combinations C(4,2) retorna 6 combinações" {
            let result = combinations 2 [1;2;3;4]
            Expect.equal result.Length 6 "C(4,2) = 6"
        }

        test "combinations C(5,3) retorna 10 combinações" {
            let result = combinations 3 [1;2;3;4;5]
            Expect.equal result.Length 10 "C(5,3) = 10"
        }

        test "combinations não repete elementos dentro de uma combinação" {
            let result = combinations 2 [1;2;3]
            let hasDuplicate combo = List.length combo <> List.length (List.distinct combo)
            Expect.isFalse (result |> List.exists hasDuplicate) "sem duplicatas"
        }

        test "weightsFromUniformSamples retorna pesos que somam 1" {
            let samples = [| 0.3; 0.5; 0.2; 0.8; 0.1 |]
            let weights = weightsFromUniformSamples samples
            Expect.isTrue (approxEq9 (List.sum weights) 1.0) "soma = 1"
        }

        test "weightsFromUniformSamples todos os pesos são não-negativos" {
            let samples = [| 0.1; 0.9; 0.4; 0.6 |]
            let weights = weightsFromUniformSamples samples
            Expect.isTrue (weights |> List.forall (fun w -> w >= 0.0)) "todos ≥ 0"
        }

        test "generateWeightSamples gera n amostras" {
            let rng = Random(1)
            let samples = generateWeightSamples rng 5 100
            Expect.equal samples.Length 100 "100 amostras geradas"
        }

        test "topN retorna no máximo n resultados" {
            let stats s = { AnnualReturn = 0.1; AnnualVolatility = 0.1; SharpeRatio = s }
            let results = [ for i in 1..20 -> { Portfolio = { Assets = []; Weights = [] }; Stats = stats (float i) } ]
            Expect.equal (topN 5 results).Length 5 "top 5"
        }

        test "topN ordena por Sharpe decrescente" {
            let stats s = { AnnualReturn = 0.1; AnnualVolatility = 0.1; SharpeRatio = s }
            let results = [ for s in [0.5; 1.5; 0.8; 2.0; 0.3] -> { Portfolio = { Assets = []; Weights = [] }; Stats = stats s } ]
            let top = topN 3 results
            let sharpes = top |> List.map (fun r -> r.Stats.SharpeRatio)
            Expect.equal sharpes [2.0; 1.5; 0.8] "ordem decrescente"
        }
    ]

// ── Testes de CsvReader ───────────────────────────────────────────────────────
// O CSV real (dow30_returns.csv) não tem coluna de data e já contém retornos
// diários prontos — toAssetReturns apenas transpõe a matriz, sem transformação.

let csvTests =
    testList "CsvReader" [
        test "toAssetReturns preserva retornos sem transformação" {
            // CSV format: header = tickers, rows = retornos já calculados
            let table = {
                Tickers = [| "A"; "B" |]
                Rows    = [| [| 0.01; -0.02 |]
                             [| 0.03;  0.04 |]
                             [| -0.005; 0.01 |] |]
            }
            let assets = toAssetReturns table
            Expect.equal assets.Length 2 "2 ativos"
            // Ativo A: coluna 0 de cada linha
            Expect.equal assets.[0].Ticker "A" "ticker A"
            Expect.equal assets.[0].Returns [0.01; 0.03; -0.005] "retornos de A inalterados"
            // Ativo B: coluna 1 de cada linha
            Expect.equal assets.[1].Ticker "B" "ticker B"
            Expect.equal assets.[1].Returns [-0.02; 0.04; 0.01] "retornos de B inalterados"
        }

        test "toAssetReturns com 1 ativo produz série com nDias elementos" {
            let table = {
                Tickers = [| "X" |]
                Rows    = [| for r in [0.01; 0.02; -0.01; 0.005; -0.003] -> [| r |] |]
            }
            let assets = toAssetReturns table
            Expect.equal assets.[0].Returns.Length 5 "5 observações"
        }

        test "toAssetReturns com tabela vazia produz séries vazias" {
            let table = { Tickers = [| "A"; "B" |]; Rows = [||] }
            let assets = toAssetReturns table
            Expect.equal assets.[0].Returns [] "série vazia para A"
            Expect.equal assets.[1].Returns [] "série vazia para B"
        }

        test "parseDataRow via readReturnCsv — integração com arquivo real" {
            // Verifica que o CSV real é lido sem erro e produz a estrutura esperada.
            // Tenta os dois caminhos mais comuns dependendo do diretório de execução.
            let candidates =
                [ "data/dow30_returns.csv"            // chamado da raiz do projeto
                  "../../data/dow30_returns.csv" ]    // chamado de dentro do projeto de testes
            let csvPath = candidates |> List.tryFind System.IO.File.Exists
            match csvPath with
            | None ->
                skiptest "CSV real não encontrado — certifique-se de rodar da raiz do projeto"
            | Some path ->
                match readReturnCsv path with
                | Error e -> failtest (sprintf "Erro ao ler CSV real: %A" e)
                | Ok table ->
                    Expect.equal table.Tickers.Length 30 "30 ativos no Dow 30"
                    Expect.equal table.Rows.Length 126  "126 observações diárias"
                    let assets = toAssetReturns table
                    Expect.equal assets.Length 30 "30 séries de retornos"
                    Expect.isTrue (assets |> Array.forall (fun a -> a.Returns.Length = 126))
                        "todas as séries têm 126 retornos"
        }
    ]

// ── Property-based tests ──────────────────────────────────────────────────────

let propertyTests =
    testList "Properties" [
        testProperty "normalizeWeights: se retorna Some, os pesos somam 1" <|
            fun (NonEmptyArray (xs: float[])) ->
                // FsCheck pode gerar NaN, Infinity e valores próximos de Double.MaxValue.
                // Filtramos NaN e Infinity individualmente, mas a soma ainda pode
                // estourar para Infinity (ex: [Double.MaxValue; Double.MaxValue]).
                // Propriedade correta: SE a função retorna Some, ENTÃO a soma é 1.
                // None é sempre uma resposta válida (pesos inválidos ou soma que estoura).
                let finite =
                    xs
                    |> Array.choose (fun x ->
                        if Double.IsNaN x || Double.IsInfinity x then None
                        else Some (abs x + 1e-10))
                    |> Array.toList
                match finite with
                | [] -> true  // sem input válido: caso trivial, pula
                | ws ->
                    match normalizeWeights ws with
                    | None   -> true  // válido: soma zero ou overflow — None é correto
                    | Some w -> approxEq9 (List.sum w) 1.0

        testProperty "combinations: C(n,k) = n! / (k! * (n-k)!)" <|
            fun (n: int) ->
                // Testa apenas com valores pequenos para evitar explosão
                let n' = (abs n % 8) + 2   // 2..9
                let k' = n' / 2
                let items = [ 1 .. n' ]
                let expected =
                    let rec fact m = if m <= 1 then 1L else int64 m * fact (m-1)
                    int (fact n' / (fact k' * fact (n' - k')))
                (combinations k' items).Length = expected

        testProperty "betterOf é comutativo no Sharpe máximo" <|
            fun (s1: float) (s2: float) ->
                let stats s = { AnnualReturn = 0.1; AnnualVolatility = 0.1; SharpeRatio = s }
                let r1 = { Portfolio = { Assets = []; Weights = [] }; Stats = stats s1 }
                let r2 = { Portfolio = { Assets = []; Weights = [] }; Stats = stats s2 }
                let w1 = (betterOf r1 r2).Stats.SharpeRatio
                let w2 = (betterOf r2 r1).Stats.SharpeRatio
                // O vencedor deve ser o mesmo independentemente da ordem.
                // Se ambos são NaN (ambas carteiras inválidas), a igualdade também vale.
                (Double.IsNaN w1 && Double.IsNaN w2) || w1 = w2
    ]

// ── Entry point ───────────────────────────────────────────────────────────────

[<EntryPoint>]
let main argv =
    let allTests =
        testList "PortfolioOptimizer" [
            marketDataTests
            portfolioTests
            simulationTests
            csvTests
            propertyTests
        ]
    runTestsWithCLIArgs [] argv allTests
