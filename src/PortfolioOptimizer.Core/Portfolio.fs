module PortfolioOptimizer.Portfolio

open System
open PortfolioOptimizer.Types
open PortfolioOptimizer.MarketData

// ── Constantes financeiras ────────────────────────────────────────────────────

[<Literal>]
let TradingDaysPerYear = 252.0

// ── Operações sobre pesos (puras) ─────────────────────────────────────────────

/// Verifica se todos os pesos são não-negativos e somam aproximadamente 1.
let areValidWeights (tolerance: float) (ws: Weights) : bool =
    let allNonNegative = ws |> List.forall (fun w -> w >= 0.0)
    let sumToOne       = abs (List.sum ws - 1.0) <= tolerance
    allNonNegative && sumToOne

/// Normaliza uma lista de pesos para que somem 1.
/// Retorna None se qualquer peso for NaN, infinito ou negativo, ou se a soma for zero.
/// Pura: sem efeitos colaterais; a validação é feita inteiramente por transformação da lista.
let normalizeWeights (ws: float list) : Weights option =
    let isFiniteNonNegative w = not (Double.IsNaN w) && not (Double.IsInfinity w) && w >= 0.0
    if ws |> List.exists (fun w -> not (isFiniteNonNegative w)) then None
    else
        let total = List.sum ws
        // total pode ser Infinity se os pesos forem próximos de Double.MaxValue (overflow)
        if total <= 0.0 || Double.IsInfinity total then None
        else ws |> List.map (fun w -> w / total) |> Some

// ── Retorno diário da carteira (pura) ─────────────────────────────────────────

/// Calcula o retorno diário da carteira no dia i como produto escalar pesos · retornos[i].
/// Pura: combina listas com fold, sem mutação.
let portfolioDailyReturn (weights: Weights) (assetsOnDay: float list) : float =
    List.map2 (*) weights assetsOnDay |> List.sum

/// Constrói a série de retornos diários da carteira.
/// List.transpose gira a matriz de (ativos × dias) para (dias × ativos),
/// eliminando indexação de lista e expressando a transposição de forma declarativa.
/// Pré-condição: todas as séries em portfolio.Assets têm o mesmo comprimento
/// (garantido por alignReturns antes da simulação).
let portfolioReturnSeries (portfolio: Portfolio) : float list =
    portfolio.Assets
    |> List.map (fun a -> a.Returns)               // [[r_A0;r_A1;...]; [r_B0;r_B1;...]; ...]
    |> List.transpose                               // [[r_A0;r_B0;...]; [r_A1;r_B1;...]; ...]
    |> List.map (portfolioDailyReturn portfolio.Weights)

// ── Estatísticas anualizadas (puras) ─────────────────────────────────────────

/// Calcula retorno anualizado: média_diária * 252.
let annualReturn (dailyReturns: float list) : float =
    mean dailyReturns * TradingDaysPerYear

/// Calcula volatilidade anualizada: σ_diária * √252.
let annualVolatility (dailyReturns: float list) : float =
    stdDev dailyReturns * sqrt TradingDaysPerYear

/// Calcula o Sharpe Ratio (taxa livre de risco = 0 para comparação relativa).
/// Retorna -infinity se a volatilidade for zero.
let sharpeRatio (ret: float) (vol: float) : float =
    if vol <= 0.0 then Double.NegativeInfinity
    else ret / vol

/// Calcula todas as estatísticas de uma carteira a partir da série de retornos.
/// Pura: só transforma dados.
let computeStats (dailyReturns: float list) : PortfolioStats =
    let ret = annualReturn    dailyReturns
    let vol = annualVolatility dailyReturns
    { AnnualReturn     = ret
      AnnualVolatility = vol
      SharpeRatio      = sharpeRatio ret vol }

/// Avalia uma carteira: gera a série de retornos e calcula as estatísticas.
/// Pura: composição de funções puras.
let evaluatePortfolio (portfolio: Portfolio) : EvaluationResult =
    let returns = portfolioReturnSeries portfolio
    let stats   = computeStats returns
    { Portfolio = portfolio; Stats = stats }

// ── Seleção da melhor carteira (pura) ─────────────────────────────────────────

/// Compara dois resultados pelo Sharpe Ratio, retornando o melhor.
/// NaN é tratado como pior valor possível: qualquer valor finito vence sobre NaN.
/// Pura e sem efeitos colaterais — segura como acumulador em List.fold.
let betterOf (a: EvaluationResult) (b: EvaluationResult) : EvaluationResult =
    let sa = a.Stats.SharpeRatio
    let sb = b.Stats.SharpeRatio
    if   Double.IsNaN sa then b
    elif Double.IsNaN sb then a
    elif sb > sa         then b
    else a

/// Encontra a carteira com o maior Sharpe Ratio em uma lista de resultados.
/// Retorna None para lista vazia.
let findBestPortfolio (results: EvaluationResult list) : EvaluationResult option =
    match results with
    | []     -> None
    | h :: t -> t |> List.fold betterOf h |> Some
