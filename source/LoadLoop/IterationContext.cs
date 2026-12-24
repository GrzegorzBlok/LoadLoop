namespace LoadLoop;

/// <summary>Information about one iteration of a worker.</summary>
/// <typeparam name="TRunData">The type of the data that all workers of a run share.</typeparam>
public sealed class IterationContext<TRunData> : WorkerContext<TRunData>
{
    /// <summary>Creates a context. The engine creates the contexts of a run. The constructor is public for the tests of scenarios.</summary>
    public IterationContext(
        int workerId,
        int workerCount,
        TRunData runData,
        CancellationToken stopToken,
        long iterationId,
        long workerIterationId,
        bool isWarmUp)
        : base(workerId, workerCount, runData, stopToken)
    {
        IterationId = iterationId;
        WorkerIterationId = workerIterationId;
        IsWarmUp = isWarmUp;
    }

    /// <summary>
    /// The number of the iteration. It starts at zero and is unique in the run for all workers.
    /// Warm-up iterations also use numbers. Thus the numbers of the recorded iterations can have gaps.
    /// </summary>
    public long IterationId { get; }

    /// <summary>The number of the iteration on this worker. It starts at zero and includes the warm-up iterations.</summary>
    public long WorkerIterationId { get; }

    /// <summary>
    /// True for a warm-up iteration. A warm-up iteration occurs before the measurement starts.
    /// The run does not record it.
    /// </summary>
    public bool IsWarmUp { get; }
}
