using System.Diagnostics;

namespace LoadLoop;

/// <summary>The entry point of the library.</summary>
public static class LoadTest
{
    /// <summary>
    /// Does a load test and returns after the test stops.
    /// Each worker creates its scenario, does the set-up and then does its warm-up iterations.
    /// When all workers are ready, they start the measured iterations at the same moment.
    /// They do iterations until the end of <see cref="LoadTestOptions.Duration"/>.
    /// Then each worker does the tear-down of its scenario.
    /// </summary>
    /// <param name="options">The settings of the run.</param>
    /// <param name="runData">The data that all workers share. Prepare it before the call. Clean it after the call.</param>
    /// <param name="createScenario">
    /// Each worker calls this function one time on the worker thread. The function returns a new scenario object.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops the run before the end of the duration. Each worker completes its current step.
    /// Thus the call returns after that step or after <see cref="LoadTestOptions.StopTimeout"/>.
    /// </param>
    /// <typeparam name="TScenario">
    /// The scenario class. It derives from <see cref="LoadScenario{TRunData}"/> or implements <see cref="ILoadScenario{TRunData}"/>.
    /// As an alternative, it is a class with step attributes, for example <see cref="ExecuteAttribute"/>.
    /// LoadLoop examines this class before the run starts. If the factory returns objects of a derived class,
    /// give that derived class here, or make this class abstract.
    /// </typeparam>
    /// <typeparam name="TRunData">The type of the data that all workers share.</typeparam>
    /// <exception cref="ArgumentException">
    /// A value in <paramref name="options"/> is out of range, or <typeparamref name="TScenario"/> is not a correct scenario class.
    /// The message gives the cause.
    /// </exception>
    public static LoadTestResult Run<TScenario, TRunData>(
        LoadTestOptions options,
        TRunData runData,
        Func<TScenario> createScenario,
        CancellationToken cancellationToken = default)
        where TScenario : class
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(createScenario);
        options.Validate();
        ScenarioBinder<TRunData>.Validate(typeof(TScenario));

        return RunWorkers(options, runData, createScenario, cancellationToken);
    }

    /// <summary>
    /// Does a load test and returns after the test stops. This overload is for a factory whose result has the type
    /// <see cref="ILoadScenario{TRunData}"/>, for example a factory that returns objects of different scenario classes.
    /// The compiler also uses it when it cannot find the scenario class.
    /// LoadLoop then examines the class of each scenario object when a worker creates the object.
    /// An incorrect class gives the status <see cref="LoadTestStatus.WorkerFailed"/>.
    /// </summary>
    /// <param name="options">The settings of the run.</param>
    /// <param name="runData">The data that all workers share. Prepare it before the call. Clean it after the call.</param>
    /// <param name="createScenario">
    /// Each worker calls this function one time on the worker thread. The function returns a new scenario object.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops the run before the end of the duration. Each worker completes its current step.
    /// Thus the call returns after that step or after <see cref="LoadTestOptions.StopTimeout"/>.
    /// </param>
    /// <typeparam name="TRunData">The type of the data that all workers share.</typeparam>
    /// <exception cref="ArgumentException">A value in <paramref name="options"/> is out of range.</exception>
    public static LoadTestResult Run<TRunData>(
        LoadTestOptions options,
        TRunData runData,
        Func<ILoadScenario<TRunData>> createScenario,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(createScenario);
        options.Validate();

        return RunWorkers(options, runData, createScenario, cancellationToken);
    }

    private static LoadTestResult RunWorkers<TRunData>(
        LoadTestOptions options,
        TRunData runData,
        Func<object> createScenario,
        CancellationToken cancellationToken)
    {
        ILoadScenario<TRunData> CreateBoundScenario()
        {
            var scenario = createScenario() ?? throw new InvalidOperationException("The scenario factory returned null.");

            return ScenarioBinder<TRunData>.Bind(scenario);
        }

        var coordinator = new RunCoordinator(options);

        // StopToken follows the token of the caller in each phase. This includes the time when this thread waits for the set-up.
        using var callerCancellation = cancellationToken.Register(coordinator.RequestStop);

        var workers = new Worker<TRunData>[options.WorkerCount];
        for (var i = 0; i < workers.Length; i++)
        {
            workers[i] = new Worker<TRunData>(i, options, runData, CreateBoundScenario, coordinator);
        }

        var readiness = WorkersReadiness.Stopped;
        var startedAt = DateTimeOffset.UtcNow;
        var measurementDuration = TimeSpan.Zero;
        var workersReleased = false;

        try
        {
            foreach (var worker in workers)
            {
                worker.Start();
            }

            readiness = coordinator.WaitUntilWorkersAreReady(options.SetUpTimeout);

            // A cancellation by the caller or a set-up failure cancels the stop token. Thus this one check is sufficient for the two conditions.
            var measure = readiness == WorkersReadiness.Ready && !coordinator.StopToken.IsCancellationRequested;

            startedAt = DateTimeOffset.UtcNow;
            coordinator.ReleaseWorkers(measure);
            workersReleased = true;

            if (measure)
            {
                // During the measurement, only the token of the caller can request the stop. Thus a signal here shows a cancellation.
                // The wait uses the stop token, not the token of the caller. The wait handle of a token throws if the source of the token is disposed.
                var cancelledDuringMeasurement = coordinator.StopToken.WaitHandle.WaitOne(options.Duration);
                var elapsed = coordinator.ElapsedSinceStart;

                measurementDuration = cancelledDuringMeasurement && elapsed < options.Duration
                    ? elapsed
                    : options.Duration;
            }
        }
        finally
        {
            // This also applies after an exception, for example if a thread cannot start.
            // No worker must continue to send load, and no worker must wait without an end.
            coordinator.RequestStop();

            if (!workersReleased)
            {
                coordinator.ReleaseWorkers(measure: false);
            }
        }

        var cancelled = cancellationToken.IsCancellationRequested && measurementDuration < options.Duration;

        var unfinishedWorkerIds = JoinWorkers(workers, options.StopTimeout);
        if (unfinishedWorkerIds.Count == 0)
        {
            coordinator.DisposeWaitObjects();
        }

        List<IterationRecord> records = [];
        List<IterationError> iterationErrors = [];
        List<WorkerFailure> workerFailures = [];
        long failedWarmUpIterationCount = 0;

        foreach (var worker in workers)
        {
            worker.CopyResultsTo(records, iterationErrors, workerFailures, ref failedWarmUpIterationCount);
        }

        var status = readiness == WorkersReadiness.TimedOut ? LoadTestStatus.SetUpTimedOut
            : unfinishedWorkerIds.Count != 0 ? LoadTestStatus.StopTimedOut
            : workerFailures.Count != 0 ? LoadTestStatus.WorkerFailed
            : cancelled ? LoadTestStatus.Cancelled
            : LoadTestStatus.Completed;

        return new LoadTestResult(
            status,
            startedAt,
            LoadTestSummary.FromRecords(records, measurementDuration),
            records,
            iterationErrors,
            workerFailures,
            unfinishedWorkerIds,
            failedWarmUpIterationCount);
    }

    /// <summary>Waits for all workers together, for the given time at most. Returns the numbers of the workers that did not stop.</summary>
    private static List<int> JoinWorkers<TRunData>(Worker<TRunData>[] workers, TimeSpan timeout)
    {
        var waitStart = Stopwatch.GetTimestamp();
        List<int> unfinishedWorkerIds = [];

        foreach (var worker in workers)
        {
            var remaining = timeout - Stopwatch.GetElapsedTime(waitStart);

            if (!worker.Join(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero))
            {
                unfinishedWorkerIds.Add(worker.Id);
            }
        }

        return unfinishedWorkerIds;
    }
}
