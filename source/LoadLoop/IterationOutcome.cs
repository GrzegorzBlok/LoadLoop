namespace LoadLoop;

/// <summary>The outcome of an iteration.</summary>
public enum IterationOutcome
{
    /// <summary>No step threw an exception.</summary>
    Succeeded,

    /// <summary>A step threw an exception.</summary>
    Failed,

    /// <summary>
    /// The stop of the run cancelled the iteration before its measured step completed.
    /// The step threw <see cref="OperationCanceledException"/> after the run cancelled
    /// <see cref="WorkerContext{TRunData}.StopToken"/>.
    /// Such an iteration does not show the result of the call. It shows only that the call was in progress at the stop.
    /// HttpClient reports its own time-out as a cancellation with an inner <see cref="TimeoutException"/>.
    /// Such a cancellation gives <see cref="Failed"/>, not this value.
    /// </summary>
    Interrupted
}
