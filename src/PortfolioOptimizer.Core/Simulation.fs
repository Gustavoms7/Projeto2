module PortfolioOptimizer.Simulation

open System
open PortfolioOptimizer.Types
open PortfolioOptimizer.Portfolio

// ── Geração de combinações (pura) ─────────────────────────────────────────────

/// Gera todas as combinações de tamanho k de uma lista.
/// Pura: usa recursão com acumulador — sem mutação.
let rec combinations (k: int) (items: 'a list) : 'a list list =
    match k, items with
    | 0, _      -> [[]]
    | _, []     -> []
    | n, h :: t ->
        let withH    = combinations (n - 1) t |> List.map (fun combo -> h :: combo)
        let withoutH = combinations n t
        withH @ withoutH

// ── Geração de pesos aleatórios (pura dado um RNG) ───────────────────────────

/// Gera um vetor de pesos normalizado usando distribuição Dirichlet uniforme.
/// Técnica: exponenciais i.i.d. normalizadas → distribuição uniforme no simplex.
/// Pura dado o array de doubles pré-gerados (sem acesso ao RNG dentro da função).
let weightsFromUniformSamples (samples: float[]) : Weights =
    let exponentials = samples |> Array.map (fun u -> -Math.Log(max u 1e-15))
    let total        = Array.sum exponentials
    exponentials |> Array.map (fun e -> e / total) |> Array.toList

/// Gera n vetores de pesos aleatórios para um ativo de tamanho assetCount.
/// O RNG é passado como parâmetro → função pura em relação ao estado externo.
let generateWeightSamples (rng: Random) (assetCount: int) (n: int) : Weights list =
    [ 1 .. n ]
    |> List.map (fun _ ->
        let samples = Array.init assetCount (fun _ -> rng.NextDouble())
        weightsFromUniformSamples samples)

// ── Simulação de carteiras (paralelizável) ────────────────────────────────────

/// Avalia todas as carteiras candidatas geradas a partir de uma combinação de ativos.
/// Cada avaliação é independente → seguro para paralelismo.
/// A função de avaliação (evaluatePortfolio) é pura — sem estado compartilhado.
let simulateCombination
    (rng         : Random)
    (weightsPerSub: int)
    (assets      : AssetReturns list)
    : EvaluationResult list =

    let nAssets = assets.Length
    generateWeightSamples rng nAssets weightsPerSub
    |> List.map (fun weights ->
        evaluatePortfolio { Assets = assets; Weights = weights })

/// Executa a simulação completa em paralelo sobre todas as combinações de ativos.
/// Paralelismo aplicado apenas aqui, no nível de combinações independentes.
/// As funções internas (evaluatePortfolio, generateWeightSamples) permanecem puras.
/// O contador de progresso usa Interlocked.Increment — thread-safe, sem lock.
let runSimulation
    (allAssets    : AssetReturns list)
    (subsetSize   : int)
    (weightsPerSub: int)
    (seed         : int)
    : EvaluationResult list =

    let combosArr = combinations subsetSize allAssets |> Array.ofList
    let total     = combosArr.Length
    let totalPort = total * weightsPerSub

    printfn "  Combinações de ativos : %d" total
    printfn "  Pesos por combinação  : %d" weightsPerSub
    printfn "  Total de carteiras    : %d" totalPort
    printfn ""

    // mutable justificado: contador de I/O exclusivamente, não afeta o cálculo.
    let mutable completed = 0
    let sw = Diagnostics.Stopwatch.StartNew()

    // Intervalo de report: a cada 5% ou no mínimo a cada 200 combinações.
    let reportEvery = max 1 (min 200 (total / 20))

    let results =
        combosArr
        |> Array.Parallel.mapi (fun i combo ->
            let localRng = Random(seed + i)
            let result   = simulateCombination localRng weightsPerSub combo

            let current = Threading.Interlocked.Increment(&completed)
            if current % reportEvery = 0 || current = total then
                let pct     = float current / float total * 100.0
                let elapsed = sw.Elapsed.TotalSeconds
                let eta =
                    if current > 0 then
                        let remaining = float (total - current) * elapsed / float current
                        sprintf "ETA ~%.0fs" remaining
                    else "ETA --"
                printfn "  [%6.2f%%] %d/%d combinações | %.1fs decorridos | %s"
                    pct current total elapsed eta
            result)

    printfn ""
    results |> Array.toList |> List.concat

// ── Ranking (pura) ────────────────────────────────────────────────────────────

/// Ordena resultados por Sharpe Ratio decrescente e retorna os top-n.
let topN (n: int) (results: EvaluationResult list) : EvaluationResult list =
    results
    |> List.sortByDescending (fun r -> r.Stats.SharpeRatio)
    |> List.truncate n
