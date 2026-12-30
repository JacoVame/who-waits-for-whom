namespace WhoWaits.Messages

/// How the inner loop walks through memory.
type Walk =
    /// The inner loop jumps one whole row at every iteration.
    | AgainstTheGrain
    /// The inner loop reads neighbouring numbers.
    | AlongTheRows

/// How "today" becomes "yesterday" at the end of a step.
type TurnPage =
    /// Every process copies the whole grid, including the parts it does not own.
    | CopyWholeGrid
    /// Every process copies only the rows and columns it owns.
    | CopyOwnPart
    /// Nobody copies: the three grids swap roles.
    | SwapGrids

/// Which neighbour a process talks to first.
type FirstCall =
    /// Everybody starts from the left: the exchanges of a row happen one after another.
    | EverybodyLeft
    /// Odd processes start from the left, even ones from the right.
    | Alternate

type Choices =
    { Walk: Walk
      TurnPage: TurnPage
      FirstCall: FirstCall }

    /// What we did in 2005.
    static member Of2005 =
        { Walk = AgainstTheGrain
          TurnPage = CopyWholeGrid
          FirstCall = EverybodyLeft }

    /// The same algorithm, without the three mistakes.
    static member Repaired =
        { Walk = AlongTheRows
          TurnPage = SwapGrids
          FirstCall = Alternate }

/// Processes laid out in rows and columns. Rank 0 is top left, ranks grow along the row.
type Layout =
    { Rows: int
      Columns: int }

    member this.Size = this.Rows * this.Columns
    member this.RowOf rank = rank / this.Columns
    member this.ColumnOf rank = rank % this.Columns

    member this.Left rank = if this.ColumnOf rank = 0 then None else Some(rank - 1)
    member this.Right rank = if this.ColumnOf rank = this.Columns - 1 then None else Some(rank + 1)
    member this.Up rank = if this.RowOf rank = 0 then None else Some(rank - this.Columns)
    member this.Down rank = if this.RowOf rank = this.Rows - 1 then None else Some(rank + this.Columns)
