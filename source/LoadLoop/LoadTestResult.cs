namespace LoadLoop;

/// <summary>The result of one load test run.</summary>
public sealed class LoadTestResult
{
    internal LoadTestResult(
        LoadTestStatus status,
        DateTimeOffset startedAt,
        LoadTestSummary summary,
        IReadOnlyList<IterationRecord> records,
        IReadOnlyList<IterationError> iterationErrors,
        IReadOnlyList<WorkerFailure> workerFailures,
        IReadOnlyList<int> unfinishedWorkerIds,
        long failedWarmUpIterationCount)
    {
        Status = status;
        StartedAt = startedAt;
        Summary = summary;
        Records = records;
        IterationErrors = iterationErrors;
        WorkerFailures = workerFailures;
        UnfinishedWorkerIds = unfinishedWorkerIds;
        FailedWarmUpIterationCount = failedWarmUpIterationCount;
    }

    /// <summary>The status at the end of the run.</summary>
    public LoadTestStatus Status { get; }

    /// <summary>
    /// The UTC time at which the run released the workers. This is the start of the measurement.
    /// If the run did not measure, this is the time of that decision.
    /// </summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>The statistics of <see cref="Records"/>.</summary>
    public LoadTestSummary Summary { get; }

    /// <summary>
    /// One record for each measured iteration. The records of one worker are together.
    /// They are in the sequence in which the worker did the iterations.
    /// An iteration that an unfinished worker did not complete has no record.
    /// </summary>
    public IReadOnlyList<IterationRecord> Records { get; }

    /// <summary>The exceptions of failed iterations. The maximum number is <see cref="LoadTestOptions.MaxErrorDetails"/>.</summary>
    public IReadOnlyList<IterationError> IterationErrors { get; }

    /// <summary>The exceptions that workers threw during the set-up or the tear-down.</summary>
    public IReadOnlyList<WorkerFailure> WorkerFailures { get; }

    /// <summary>
    /// The workers that were busy at the end of <see cref="LoadTestOptions.StopTimeout"/>.
    /// Their threads continue as background threads.
    /// The result includes the records that these workers made before that moment.
    /// </summary>
    public IReadOnlyList<int> UnfinishedWorkerIds { get; }

    /// <summary>The number of warm-up iterations in which a step threw an exception. Such iterations do not stop the run.</summary>
    public long FailedWarmUpIterationCount { get; }
}
