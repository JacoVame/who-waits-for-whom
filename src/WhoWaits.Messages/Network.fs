namespace WhoWaits.Messages

open System.Threading
open System.Threading.Channels

/// Point-to-point messages between processes that share nothing else.
/// One queue for each ordered pair, so messages from the same sender arrive in order.
type Network(size: int, cancellation: CancellationToken) =
    let queues =
        Array.init (size * size) (fun _ ->
            Channel.CreateUnbounded<float32[]>(UnboundedChannelOptions(SingleReader = true, SingleWriter = true)))

    let queue source target = queues[source * size + target]

    /// The array now belongs to the receiver: the sender must not touch it again.
    member _.Send(source, target, values: float32[]) =
        if not ((queue source target).Writer.TryWrite values) then
            invalidOp "the network is closed"

    member _.Receive(source, target) =
        (queue source target).Reader.ReadAsync cancellation

module Exchange =
    /// Turns needed for all the neighbours in a row to talk, when a process handles one call at a time.
    let turns processes firstCall =
        let calls rank =
            let left = if rank > 0 then [ rank - 1 ] else []
            let right = if rank < processes - 1 then [ rank + 1 ] else []

            match firstCall with
            | Alternate when rank % 2 = 0 -> right @ left
            | _ -> left @ right

        let rec play turn (pending: int list[]) =
            if pending |> Array.forall List.isEmpty then
                turn
            else
                // Two processes talk in this turn when each is first in the other's list.
                let next rank =
                    match pending[rank] with
                    | partner :: rest when List.tryHead pending[partner] = Some rank -> rest
                    | waiting -> waiting

                play (turn + 1) (Array.init processes next)

        play 0 (Array.init processes calls)
