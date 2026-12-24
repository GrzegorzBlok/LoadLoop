namespace LoadLoop;

/// <summary>
/// The status at the end of a run. If more than one value applies, the result has the value that is later in this list.
/// Failed and interrupted iterations do not change the status. <see cref="LoadTestSummary"/> counts them.
/// </summary>
public enum LoadTestStatus
{
    /// <summary>The measurement continued for the full duration and all workers stopped.</summary>
    Completed,

    /// <summary>
    /// The caller cancelled the run before the end of the duration.
    /// The result has the records that the run made before that moment.
    /// </summary>
    Cancelled,

    /// <summary>
    /// A worker threw an exception during the set-up or the tear-down. Refer to <see cref="LoadTestResult.WorkerFailures"/>.
    /// After a set-up failure, the measurement does not start.
    /// </summary>
    WorkerFailed,

    /// <summary>
    /// One or more workers did not stop in <see cref="LoadTestOptions.StopTimeout"/>.
    /// Refer to <see cref="LoadTestResult.UnfinishedWorkerIds"/>.
    /// </summary>
    StopTimedOut,

    /// <summary>
    /// The workers did not complete the set-up and the warm-up in <see cref="LoadTestOptions.SetUpTimeout"/>.
    /// The measurement did not start.
    /// <see cref="LoadTestResult.UnfinishedWorkerIds"/> shows the workers that continue to do the set-up.
    /// </summary>
    SetUpTimedOut
}
