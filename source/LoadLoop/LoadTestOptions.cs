namespace LoadLoop;

/// <summary>The settings of one load test run.</summary>
public sealed class LoadTestOptions
{
    /// <summary>The number of workers. Each worker is one dedicated thread with its own scenario instance.</summary>
    public required int WorkerCount { get; init; }

    /// <summary>
    /// The length of the measurement. The measurement starts after all workers complete the set-up and the warm-up.
    /// After this time, a worker does not start a new iteration. An iteration that is in progress continues to its end.
    /// </summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>The number of iterations that each worker does before the measurement starts. The run does not record them.</summary>
    public int WarmUpIterationsPerWorker { get; init; }

    /// <summary>
    /// The maximum time that the run waits for all workers to complete the set-up and the warm-up.
    /// After this time the run does not measure, and its status is <see cref="LoadTestStatus.SetUpTimedOut"/>.
    /// <see cref="Timeout.InfiniteTimeSpan"/> removes the limit.
    /// </summary>
    public TimeSpan SetUpTimeout { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The maximum time that the run waits for the workers after it stops them.
    /// <see cref="LoadTestResult.UnfinishedWorkerIds"/> shows the workers that are busy after this time.
    /// </summary>
    public TimeSpan StopTimeout { get; init; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The maximum number of failed iterations for which <see cref="LoadTestResult.IterationErrors"/> keeps the exception.
    /// The summary counts all failed iterations, also those above this limit.
    /// </summary>
    public int MaxErrorDetails { get; init; } = 100;

    internal void Validate()
    {
        if (WorkerCount < 1)
        {
            throw new ArgumentException($"{nameof(WorkerCount)} must be 1 or more, but is {WorkerCount}.");
        }

        if (Duration <= TimeSpan.Zero || Duration > MaxWait)
        {
            throw new ArgumentException($"{nameof(Duration)} must be more than zero and not more than {MaxWait}, but is {Duration}.");
        }

        if (WarmUpIterationsPerWorker < 0)
        {
            throw new ArgumentException($"{nameof(WarmUpIterationsPerWorker)} must be 0 or more, but is {WarmUpIterationsPerWorker}.");
        }

        if (SetUpTimeout != Timeout.InfiniteTimeSpan && (SetUpTimeout <= TimeSpan.Zero || SetUpTimeout > MaxWait))
        {
            throw new ArgumentException($"{nameof(SetUpTimeout)} must be {nameof(Timeout)}.{nameof(Timeout.InfiniteTimeSpan)}, or more than zero and not more than {MaxWait}, but is {SetUpTimeout}.");
        }

        // Zero is not a permitted value. The workers must have some time to return from their last step, even if all of them operate correctly.
        if (StopTimeout <= TimeSpan.Zero || StopTimeout > MaxWait)
        {
            throw new ArgumentException($"{nameof(StopTimeout)} must be more than zero and not more than {MaxWait}, but is {StopTimeout}.");
        }

        if (MaxErrorDetails < 0)
        {
            throw new ArgumentException($"{nameof(MaxErrorDetails)} must be 0 or more, but is {MaxErrorDetails}.");
        }
    }

    // The wait methods of threads and wait handles accept a maximum of int.MaxValue milliseconds.
    private static readonly TimeSpan MaxWait = TimeSpan.FromMilliseconds(int.MaxValue);
}
