namespace LoadLoop;

/// <summary>
/// The work that one worker does again and again during a load test.
/// Each worker has its own instance. Thus only one thread uses an instance.
/// To write a scenario, derive from <see cref="LoadScenario{TRunData}"/> and override the necessary steps.
/// As an alternative, put step attributes on the methods of a class that does not derive from <see cref="LoadScenario{TRunData}"/>. Refer to <see cref="ExecuteAttribute"/>.
/// Implement this interface directly only if the scenario cannot use these two procedures.
/// All steps are synchronous. A step must return only after it completes its work.
/// Do not declare a step as <c>async void</c>. The run rejects a scenario class that has such a step.
/// Such a step returns at its first <c>await</c>, and the measured time is then incorrect.
/// An exception after the <c>await</c> stops the process.
/// To wait for an asynchronous call, use <c>GetAwaiter().GetResult()</c>.
/// </summary>
/// <typeparam name="TRunData">The type of the data that all workers of a run share.</typeparam>
public interface ILoadScenario<TRunData>
{
    /// <summary>
    /// The worker thread calls this step one time before the measurement starts.
    /// If this step throws an exception, the run stops and does not measure.
    /// </summary>
    void SetUpWorker(WorkerContext<TRunData> context);

    /// <summary>
    /// The worker calls this step before each <see cref="Execute"/>.
    /// The duration of the iteration does not include the time of this step.
    /// But this step uses time of the measurement. Thus a slow step decreases the number of iterations per second.
    /// If this step throws an exception, the iteration fails and the worker does not call <see cref="Execute"/>.
    /// </summary>
    void BeforeIteration(IterationContext<TRunData> context);

    /// <summary>
    /// The measured step. The duration of an iteration is the time that this method uses.
    /// If this step throws an exception, the iteration fails. The worker then continues with the next iteration.
    /// </summary>
    void Execute(IterationContext<TRunData> context);

    /// <summary>
    /// The worker calls this step at the end of each iteration.
    /// The worker also calls it after an exception in <see cref="BeforeIteration"/> or <see cref="Execute"/>.
    /// The duration of the iteration does not include the time of this step.
    /// But this step uses time of the measurement. Thus a slow step decreases the number of iterations per second.
    /// If this step throws an exception, the iteration fails.
    /// </summary>
    void AfterIteration(IterationContext<TRunData> context);

    /// <summary>
    /// The worker thread calls this step one time after the last iteration.
    /// The worker calls it only after a successful <see cref="SetUpWorker"/>.
    /// At this time <see cref="WorkerContext{TRunData}.StopToken"/> is in the cancelled state.
    /// Do not give that token to the calls of this step.
    /// </summary>
    void TearDownWorker(WorkerContext<TRunData> context);
}
