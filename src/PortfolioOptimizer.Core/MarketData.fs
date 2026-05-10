module PortfolioOptimizer.MarketData

open PortfolioOptimizer.Types

// ── Estatísticas descritivas (puras) ─────────────────────────────────────────

/// Média aritmética de uma lista. Retorna 0.0 para lista vazia.
let mean (xs: float list) : float =
    match xs with
    | [] -> 0.0
    | _  -> List.sum xs / float xs.Length

/// Variância amostral (divisor n-1). Retorna 0.0 para menos de 2 elementos.
let sampleVariance (xs: float list) : float =
    match xs with
    | [] | [_] -> 0.0
    | _ ->
        let mu  = mean xs
        let sse = xs |> List.fold (fun acc x -> acc + (x - mu) ** 2.0) 0.0
        sse / float (xs.Length - 1)

/// Desvio padrão amostral.
let stdDev (xs: float list) : float =
    sampleVariance xs |> sqrt

// ── Alinhamento de séries (pura) ──────────────────────────────────────────────

/// Trunca todas as séries de retornos ao comprimento da mais curta.
/// Garante que cálculos matriciais usem índices consistentes.
let alignReturns (assets: AssetReturns list) : AssetReturns list =
    match assets with
    | [] -> []
    | _  ->
        let minLen = assets |> List.map (fun a -> a.Returns.Length) |> List.min
        assets |> List.map (fun a -> { a with Returns = a.Returns |> List.truncate minLen })

// ── Filtragem de ativos (pura) ────────────────────────────────────────────────

/// Remove ativos com séries muito curtas ou com desvio padrão zero
/// (retornos constantes não contribuem para a diversificação da carteira).
let filterValidAssets (minDays: int) (assets: AssetReturns list) : AssetReturns list =
    assets
    |> List.filter (fun a ->
        a.Returns.Length >= minDays &&
        stdDev a.Returns > 1e-10)

// ── Validação de dados (pura) ─────────────────────────────────────────────────

/// Verifica se há ativos suficientes para formar carteiras do tamanho dado.
let validateAssetCount (minAssets: int) (assets: AssetReturns list) : Result<AssetReturns list, DataError> =
    if assets.Length >= minAssets then Ok assets
    else Error (InsufficientAssets assets.Length)
