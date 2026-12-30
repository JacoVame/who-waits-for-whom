namespace WhoWaits.Messages

open System
open System.Runtime.ExceptionServices
open System.Threading
open System.Threading.Tasks
open WhoWaits.Core

/// The wave solved by processes that own a piece of the grid and exchange borders by message.
/// It follows the method of the 2005 report. It is a new program, not a transcription of the old one.
module Simulation =

    /// Interior rows and columns owned by a process, bounds included.
    [<Struct>]
    type private Block = { Top: int; Bottom: int; Left: int; Right: int }

    let private blockOf (layout: Layout) interior rank =
        let struct (top, bottom) = Solver.Split(interior, layout.Rows, layout.RowOf rank)
        let struct (left, right) = Solver.Split(interior, layout.Columns, layout.ColumnOf rank)
        { Top = top + 1; Bottom = bottom; Left = left + 1; Right = right }

    /// Everything a process knows. Like in 2005, it allocates the whole grid even if it owns a part of it.
    type private State(problem: WaveProblem, block: Block) =
        let points = problem.Cells + 1
        let grid () : float32[] = Array.zeroCreate (points * points)

        member val Yesterday = grid () with get, set
        member val Today = grid () with get, set
        member val Tomorrow = grid () with get, set
        member _.Points = points
        member _.Block = block

    let private start (problem: WaveProblem) (state: State) =
        let b, n = state.Block, state.Points
        let sin = Array.init n (fun i -> MathF.Sin(MathF.PI * (problem.Dx * float32 i)))

        for i in b.Top .. b.Bottom do
            for j in b.Left .. b.Right do
                state.Yesterday[i * n + j] <- sin[i] * sin[j]
                state.Today[i * n + j] <- sin[i] * sin[j]

    /// tomorrow = 2 * today - yesterday + pull of the four neighbours
    let private advance walk (lambda2: float32) (state: State) =
        let b, n = state.Block, state.Points
        let y, c, t = state.Yesterday, state.Today, state.Tomorrow

        let inline update k =
            t[k] <- 2f * c[k] - y[k] + lambda2 * (c[k + n] + c[k + 1] + c[k - n] + c[k - 1] - 4f * c[k])

        match walk with
        | AlongTheRows ->
            for i in b.Top .. b.Bottom do
                for j in b.Left .. b.Right do
                    update (i * n + j)
        | AgainstTheGrain ->
            for j in b.Left .. b.Right do
                for i in b.Top .. b.Bottom do
                    update (i * n + j)

    let private turnPage how (state: State) =
        let b, n = state.Block, state.Points

        let copy (source: float32[]) (target: float32[]) =
            match how with
            | CopyWholeGrid -> Array.Copy(source, target, source.Length)
            | _ ->
                for i in b.Top .. b.Bottom do
                    Array.Copy(source, i * n + b.Left, target, i * n + b.Left, b.Right - b.Left + 1)

        match how with
        | SwapGrids ->
            let old = state.Yesterday
            state.Yesterday <- state.Today
            state.Today <- state.Tomorrow
            state.Tomorrow <- old
        | CopyWholeGrid
        | CopyOwnPart ->
            copy state.Today state.Yesterday
            copy state.Tomorrow state.Today

    /// Red and black: in every pair one speaks first and the other listens first.
    let private talk (network: Network) me speaksFirst partner (mine: unit -> float32[]) (store: float32[] -> unit) =
        task {
            match partner with
            | None -> () // The edge of the drum: the border stays at zero.
            | Some other ->
                if speaksFirst then
                    network.Send(me, other, mine ())

                let! theirs = network.Receive(other, me)
                store theirs

                if not speaksFirst then
                    network.Send(me, other, mine ())
        }

    let private exchangeBorders (network: Network) (layout: Layout) me firstCall (state: State) =
        let b, n, c = state.Block, state.Points, state.Today
        let row i () = c[i * n + b.Left .. i * n + b.Right]
        let column j () = Array.init (b.Bottom - b.Top + 1) (fun k -> c[(b.Top + k) * n + j])
        let storeRow i (values: float32[]) = values.CopyTo(c, i * n + b.Left)
        let storeColumn j (values: float32[]) = values |> Array.iteri (fun k v -> c[(b.Top + k) * n + j] <- v)

        task {
            let oddColumn = layout.ColumnOf me % 2 = 1
            let oddRow = layout.RowOf me % 2 = 1
            let left () = talk network me oddColumn (layout.Left me) (column b.Left) (storeColumn (b.Left - 1))
            let right () = talk network me oddColumn (layout.Right me) (column b.Right) (storeColumn (b.Right + 1))
            let up () = talk network me oddRow (layout.Up me) (row b.Top) (storeRow (b.Top - 1))
            let down () = talk network me oddRow (layout.Down me) (row b.Bottom) (storeRow (b.Bottom + 1))

            let ordered odd first second =
                match firstCall with
                | Alternate when not odd -> second, first
                | _ -> first, second

            let a, z = ordered oddColumn left right
            do! a ()
            do! z ()
            let a, z = ordered oddRow up down
            do! a ()
            do! z ()
        }

    let private runProcess (problem: WaveProblem) choices layout (network: Network) (stop: CancellationToken) me =
        task {
            let state = State(problem, blockOf layout (problem.Cells - 1) me)
            start problem state

            for _ in 1 .. problem.Steps do
                stop.ThrowIfCancellationRequested()
                do! exchangeBorders network layout me choices.FirstCall state
                advance choices.Walk problem.Lambda2 state
                turnPage choices.TurnPage state

            return state
        }

    /// Runs one task for each process and puts the pieces together. The result has Cells + 1 points per side.
    let run (problem: WaveProblem) (choices: Choices) (layout: Layout) (cancellation: CancellationToken) : Task<float32[]> =
        if layout.Rows < 1 || layout.Columns < 1 || max layout.Rows layout.Columns > problem.Cells - 1 then
            invalidArg (nameof layout) "every process needs at least one interior point"

        if problem.FirstStep <> FirstStep.Copy2005 then
            invalidArg (nameof problem) "the 2005 method starts from two equal levels: use FirstStep.Copy2005"

        task {
            use stop = CancellationTokenSource.CreateLinkedTokenSource cancellation
            let network = Network(layout.Size, stop.Token)

            let guarded rank =
                task {
                    try
                        return! runProcess problem choices layout network stop.Token rank
                    with error ->
                        // The others may be waiting for a message that will never arrive.
                        stop.Cancel()
                        ExceptionDispatchInfo.Throw error
                        return Unchecked.defaultof<State>
                }

            let! states = Task.WhenAll [| for rank in 0 .. layout.Size - 1 -> Task.Run<State>(fun () -> guarded rank) |]
            let n = problem.Cells + 1
            let whole: float32[] = Array.zeroCreate (n * n)

            for state in states do
                let b = state.Block

                for i in b.Top .. b.Bottom do
                    Array.Copy(state.Today, i * n + b.Left, whole, i * n + b.Left, b.Right - b.Left + 1)

            return whole
        }
