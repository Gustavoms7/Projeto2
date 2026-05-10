module PortfolioOptimizer.CsvReader

open System
open System.IO
open PortfolioOptimizer.Types

// ── Parsing helpers (puras) ───────────────────────────────────────────────────

/// Tenta converter uma string em float, retornando Result.
/// Usa InvariantCulture para garantir que o ponto decimal seja lido corretamente
/// independente do locale do sistema operacional.
let private tryParseFloat (s: string) : Result<float, ParseError> =
    match Double.TryParse(s.Trim(), Globalization.NumberStyles.Float,
                          Globalization.CultureInfo.InvariantCulture) with
    | true,  v -> Ok v
    | false, _ -> Error (InvalidNumber s)

/// Divide uma linha CSV em campos, removendo espaços e aspas extras.
let private splitCsvLine (line: string) : string[] =
    line.Split(',') |> Array.map (fun s -> s.Trim().Trim('"'))

// ── Tipo de parsing (puro) ────────────────────────────────────────────────────

/// Tabela de retornos diários crus extraída do CSV.
/// O CSV real (dow30_returns.csv) não possui coluna de data:
/// - linha 1  : nomes dos ativos (tickers)
/// - linhas 2+: retornos diários já calculados, na ordem cronológica das linhas
///
/// Rows.(i).(j) = retorno do ativo j no dia i
/// Usar float[][] elimina conversões intermediárias e torna os tipos unívocos.
type RawReturnTable = {
    Tickers : Ticker[]   // shape: [nTickers]
    Rows    : float[][]  // shape: [nDays][nTickers]
}

// ── Parsing estrutural (puro) ─────────────────────────────────────────────────

/// Parseia o cabeçalho: todas as colunas são tickers (sem coluna de data).
let private parseHeader (line: string) : Result<Ticker[], ParseError> =
    let cols = splitCsvLine line
    if cols.Length < 1 then Error (MissingColumn "tickers")
    else Ok cols

/// Parseia uma linha de dados num array de retornos.
/// Falha com o primeiro erro de conversão encontrado na linha.
let private parseDataRow (nTickers: int) (line: string) : Result<float[], ParseError> =
    let cols = splitCsvLine line
    if cols.Length < nTickers then
        Error (MissingColumn (sprintf "esperado %d campos, encontrado %d" nTickers cols.Length))
    else
        let results = cols.[..nTickers - 1] |> Array.map tryParseFloat
        let firstError = results |> Array.tryPick (function Error e -> Some e | Ok _ -> None)
        match firstError with
        | Some e -> Error e
        | None   -> Ok (results |> Array.choose (function Ok v -> Some v | Error _ -> None))

// ── Leitura do arquivo (impura) ───────────────────────────────────────────────

/// Lê e parseia o CSV de retornos diários (dow30_returns.csv).
/// IMPURA: acessa o sistema de arquivos.
/// Todas as funções auxiliares chamadas aqui são puras.
let readReturnCsv (path: string) : Result<RawReturnTable, ParseError> =
    let lines =
        File.ReadAllLines(path)
        |> Array.filter (fun l -> not (String.IsNullOrWhiteSpace l))
    if lines.Length < 2 then
        Error (TooFewRows lines.Length)
    else
        parseHeader lines.[0]
        |> Result.bind (fun tickers ->
            let dataLines = lines.[1..]
            let rowResults = dataLines |> Array.map (parseDataRow tickers.Length)
            let firstError = rowResults |> Array.tryPick (function Error e -> Some e | Ok _ -> None)
            match firstError with
            | Some e -> Error e
            | None   ->
                // Array.choose extrai float[] de cada Ok → resulta em float[][]
                let rows = rowResults |> Array.choose (function Ok r -> Some r | Error _ -> None)
                Ok { Tickers = tickers; Rows = rows })

// ── Conversão para séries por ativo (pura) ────────────────────────────────────

/// Transpõe a matriz (dias × ativos) em uma série por ativo (ativo × dias).
/// Os retornos são usados diretamente — o CSV já os contém calculados.
/// Pura: sem mutação, sem I/O, apenas transformação estrutural.
let toAssetReturns (table: RawReturnTable) : AssetReturns[] =
    // table.Rows : float[][]  →  Rows.(day).(ticker)
    // Para cada ticker i, extrai a coluna i de cada linha.
    table.Tickers
    |> Array.mapi (fun i ticker ->
        let returns = table.Rows |> Array.map (fun row -> row.[i]) |> Array.toList
        { Ticker = ticker; Returns = returns })
