module PortfolioOptimizer.Types

// ── Domain types ──────────────────────────────────────────────────────────────

/// Identificador único de um ativo (ticker).
type Ticker = string

/// Série temporal de retornos diários de um ativo (ordenados cronologicamente).
type AssetReturns = {
    Ticker  : Ticker
    Returns : float list
}

/// Pesos de alocação normalizados (somam 1) para um subconjunto de ativos.
/// A lista é paralela a um subconjunto de AssetReturns, mantendo a mesma ordem.
type Weights = float list

/// Carteira candidata: ativos selecionados + pesos de alocação.
type Portfolio = {
    Assets  : AssetReturns list
    Weights : Weights
}

/// Estatísticas anualizadas calculadas para uma carteira.
type PortfolioStats = {
    AnnualReturn     : float   // retorno médio diário * 252
    AnnualVolatility : float   // desvio padrão diário * sqrt(252)
    SharpeRatio      : float   // retorno / volatilidade (risk-free = 0)
}

/// Resultado final de avaliação de uma carteira.
type EvaluationResult = {
    Portfolio : Portfolio
    Stats     : PortfolioStats
}

// ── Error / Option helpers ────────────────────────────────────────────────────

/// Erros possíveis durante o parsing do CSV.
type ParseError =
    | EmptyField    of string
    | InvalidNumber of string
    | MissingColumn of string
    | TooFewRows    of int

/// Erros possíveis durante o processamento de dados.
type DataError =
    | InsufficientAssets of int
    | InsufficientRows   of int
    | ParseFailed        of ParseError
