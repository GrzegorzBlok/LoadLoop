namespace LoadLoop;

/// <summary>Information about the worker that calls a scenario step.</summary>
/// <typeparam name="TRunData">The type of the data that all workers of a run share.</typeparam>
public class WorkerContext<TRunData>
{
    /// <summary>Creates a context. The engine creates the contexts of a run. The constructor is public for the tests of scenarios.</summary>
    public WorkerContext(int workerId, int workerCount, TRunData runData, CancellationToken stopToken)
    {
        WorkerId = workerId;
        WorkerCount = workerCount;
        RunData = runData;
        StopToken = stopToken;
    }

    /// <summary>The number of the worker. It starts at zero and is less than <see cref="WorkerCount"/>.</summary>
    public int WorkerId { get; }

    /// <summary>The number of workers in this run, that is, in this call of <see cref="LoadTest"/>.Run.</summary>
    public int WorkerCount { get; }

    /// <summary>The data that the caller gave to the run. All workers get the same instance.</summary>
    public TRunData RunData { get; }

    /// <summary>
    /// The run cancels this token when it stops. The run stops for one of these causes: the end of the duration,
    /// a cancellation by the caller, a set-up failure, or the end of the set-up time-out.
    /// Give this token to long calls. Then the worker can stop on time.
    /// Callbacks that you register on the token before the stop run on a thread-pool thread, one after the other.
    /// The run ignores their exceptions. Thus a callback that blocks delays the cancellation of the calls of all workers.
    /// A callback that you register after the stop runs immediately on the thread that registers it.
    /// </summary>
    public CancellationToken StopToken { get; }
}
