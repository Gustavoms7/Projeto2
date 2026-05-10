module PortfolioOptimizer.Program

open System
open System.IO
open PortfolioOptimizer.Types
open PortfolioOptimizer.CsvReader
open PortfolioOptimizer.MarketData
open PortfolioOptimizer.Portfolio
open PortfolioOptimizer.Simulation

// ── Configuração ──────────────────────────────────────────────────────────────

[<Literal>]
let DefaultCsvPath    = "data/dow30_returns.csv"
[<Literal>]
let DefaultOutputPath = "output/results.txt"

/// Parâmetros de simulação centralizados em um record imutável.
type SimConfig = {
    CsvPath      : string
    OutputPath   : string
    SubsetSize   : int   // ativos por carteira (≥ 25 para viabilidade computacional)
    WeightsPerSub: int   // vetores de pesos por subconjunto
    MinDays      : int   // mínimo de dias de dados para aceitar um ativo
    TopN         : int   // top carteiras reportadas
    Seed         : int
}

let defaultConfig = {
    CsvPath       = DefaultCsvPath
    OutputPath    = DefaultOutputPath
    SubsetSize    = 25
    WeightsPerSub = 500
    MinDays       = 60
    TopN          = 5
    Seed          = 42
}

/// Sobrescreve campos do config via argumentos de linha de comando (opcional).
let parseArgs (argv: string[]) (cfg: SimConfig) : SimConfig =
    let pairs =
        argv
        |> Array.chunkBySize 2
        |> Array.choose (function
            | [| k; v |] -> Some (k, v)
            | _           -> None)
    pairs |> Array.fold (fun c (k, v) ->
        match k with
        | "--csv"     -> { c with CsvPath       = v }
        | "--output"  -> { c with OutputPath    = v }
        | "--subset"  -> { c with SubsetSize    = int v }
        | "--weights" -> { c with WeightsPerSub = int v }
        | "--seed"    -> { c with Seed          = int v }
        | "--top"     -> { c with TopN          = int v }
        | _           -> c) cfg

// ── Formatação de saída (impura — I/O) ───────────────────────────────────────

let private formatWeight (ticker: string) (weight: float) =
    sprintf "  %-10s %.2f%%" ticker (weight * 100.0)

let private formatResult (rank: int) (r: EvaluationResult) =
    let header =
        sprintf "Rank #%d | Sharpe: %.4f | Retorno Anual: %.2f%% | Volatilidade: %.2f%%"
            rank
            r.Stats.SharpeRatio
            (r.Stats.AnnualReturn     * 100.0)
            (r.Stats.AnnualVolatility * 100.0)
    let weights =
        List.map2 formatWeight
            (r.Portfolio.Assets |> List.map (fun a -> a.Ticker))
            r.Portfolio.Weights
        |> String.concat "\n"
    header + "\n" + weights

let private buildReport (cfg: SimConfig) (top: EvaluationResult list) : string =
    let separator = String.replicate 60 "-"
    let header =
        [ "================================================================"
          "      OTIMIZAÇÃO DE CARTEIRA — SHARPE RATIO"
          "================================================================"
          sprintf "CSV:              %s" cfg.CsvPath
          sprintf "Ativos por carteira: %d" cfg.SubsetSize
          sprintf "Vetores de pesos: %d por subconjunto" cfg.WeightsPerSub
          sprintf "Semente aleatória: %d" cfg.Seed
          "================================================================" ]
        |> String.concat "\n"
    let body =
        top
        |> List.mapi (fun i r -> separator + "\n" + formatResult (i + 1) r)
        |> String.concat "\n\n"
    header + "\n\n" + body + "\n\n" + separator

/// Escreve o relatório em arquivo e também exibe no console.
/// IMPURA: efeitos de I/O encapsulados aqui.
let private writeReport (path: string) (content: string) : unit =
    let dir =
        path |> Path.GetFullPath |> Path.GetDirectoryName |> Option.ofObj |> Option.defaultValue "."
    Directory.CreateDirectory(dir) |> ignore
    File.WriteAllText(path, content)
    printfn "\n%s" content
    printfn "\nResultado salvo em: %s" path

// ── Pipeline principal (impuro — orquestra I/O e cálculo) ────────────────────

[<EntryPoint>]
let main argv =
    let cfg = parseArgs argv defaultConfig

    printfn "=== Otimizador de Carteira por Sharpe Ratio ==="
    printfn "Lendo: %s" cfg.CsvPath

    // 1. Leitura do CSV (impura)
    // O CSV não tem coluna de data: linha 1 = tickers, demais = retornos diários.
    let result =
        readReturnCsv cfg.CsvPath
        |> Result.mapError ParseFailed

    match result with
    | Error err ->
        eprintfn "Erro ao ler CSV: %A" err
        1

    | Ok table ->
        printfn "  Observações lidas: %d | Ativos encontrados: %d" table.Rows.Length table.Tickers.Length

        // 2. Os retornos já estão no CSV — apenas transpõe e filtra (puro).
        let assets =
            toAssetReturns table
            |> Array.toList
            |> alignReturns
            |> filterValidAssets cfg.MinDays

        printfn "  Ativos válidos após filtro: %d" assets.Length

        // 3. Validação de dados (pura)
        match validateAssetCount cfg.SubsetSize assets with
        | Error (InsufficientAssets n) ->
            eprintfn "Ativos insuficientes: %d disponíveis, %d necessários." n cfg.SubsetSize
            1
        | Error _ ->
            eprintfn "Erro inesperado na validação."
            1
        | Ok validAssets ->
            printfn "\nIniciando simulação..."

            // 4. Simulação (paralelizada no nível das combinações)
            let allResults = runSimulation validAssets cfg.SubsetSize cfg.WeightsPerSub cfg.Seed

            printfn "  Carteiras avaliadas: %d" allResults.Length

            // 5. Seleção das melhores (pura)
            let top = topN cfg.TopN allResults

            // 6. Saída (impura)
            let report = buildReport cfg top
            writeReport cfg.OutputPath report
            0
