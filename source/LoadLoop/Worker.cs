using System.Diagnostics;

namespace LoadLoop;

/// <summary>One dedicated thread that runs one scenario instance.</summary>
internal sealed class Worker<TRunData>
{
    private readonly int _id;
    private readonly LoadTestOptions _options;
    private readonly TRunData _runData;
    private readonly Func<ILoadScenario<TRunData>> _createScenario;
    private readonly RunCoordinator _coordinator;
    private readonly Thread _thread;

    // This lock protects the result fields below. The run reads them while a worker that did not stop in time can write them.
    // The worker takes the lock outside the measured step. There is no contention for the lock during the measurement.
    private readonly Lock _resultLock = new();
    private readonly List<IterationRecord> _records = new(1024);
    private readonly List<IterationError> _iterationErrors = [];
    private readonly List<WorkerFailure> _failures = [];
    private long _failedWarmUpIterationCount;

    private long _nextWorkerIterationId;

    public Worker(
        int id,
        LoadTestOptions options,
        TRunData runData,
        Func<ILoadScenario<TRunData>> createScenario,
        RunCoordinator coordinator)
    {
        _id = id;
        _options = options;
        _runData = runData;
        _createScenario = createScenario;
        _coordinator = coordinator;

        // The thread is a background thread. Thus a worker that does not stop does not keep the process alive.
        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = $"LoadLoop worker {id}"
        };
    }

    public int Id => _id;

    public void Start()
    {
        _thread.Start();
    }

    public bool Join(TimeSpan timeout)
    {
        return _thread.Join(timeout);
    }

    public void CopyResultsTo(
        List<IterationRecord> records,
        List<IterationError> iterationErrors,
        List<WorkerFailure> failures,
        ref long failedWarmUpIterationCount)
    {
        lock (_resultLock)
        {
            records.AddRange(_records);
            iterationErrors.AddRange(_iterationErrors);
            failures.AddRange(_failures);
            failedWarmUpIterationCount += _failedWarmUpIterationCount;
        }
    }

    private void Run()
    {
        var context = new WorkerContext<TRunData>(_id, _options.WorkerCount, _runData, _coordinator.StopToken);
        var scenario = SetUp(context);

        // Always signal and wait, also after a failed set-up. The run starts only after each worker reports.
        _coordinator.SignalWorkerReady();
        _coordinator.WaitForRelease();

        if (scenario is null)
        {
            return;
        }

        if (_coordinator.Measure)
        {
            while (_coordinator.ShouldStartIteration)
            {
                RunIteration(scenario, isWarmUp: false);
            }
        }

        try
        {
            scenario.TearDownWorker(context);
        }
        catch (Exception e)
        {
            AddFailure(WorkerStage.TearDown, e);
        }
    }

    /// <summary>Returns null if the set-up did not complete.</summary>
    private ILoadScenario<TRunData>? SetUp(WorkerContext<TRunData> context)
    {
        ILoadScenario<TRunData> scenario;

        try
        {
            scenario = _createScenario();
            scenario.SetUpWorker(context);
        }
        catch (Exception e)
        {
            // If the stop cancelled the set-up, this is not a failure of this worker. The run was in its stop phase at that time.
            if (!_coordinator.IsStopInterruption(e))
            {
                AddFailure(WorkerStage.SetUp, e);

                // The run cannot measure now. Thus let the other workers stop their set-up.
                _coordinator.RequestStop();
            }

            return null;
        }

        for (var i = 0; i < _options.WarmUpIterationsPerWorker && !_coordinator.StopToken.IsCancellationRequested; i++)
        {
            RunIteration(scenario, isWarmUp: true);
        }

        return scenario;
    }

    private void RunIteration(ILoadScenario<TRunData> scenario, bool isWarmUp)
    {
        var context = new IterationContext<TRunData>(
            _id,
            _options.WorkerCount,
            _runData,
            _coordinator.StopToken,
            _coordinator.NextIterationId(),
            _nextWorkerIterationId++,
            isWarmUp);

        // The check for a stop interruption occurs at the moment of the exception. The stop can come during AfterIteration.
        // Thus a later check can incorrectly show a failure from before the stop as an interruption.
        Exception? measuredStepError = null;
        var measuredStepInterrupted = false;
        Exception? afterIterationError = null;
        var afterIterationInterrupted = false;

        // The two values stay equal if BeforeIteration fails. The record then has a zero duration.
        var executeStart = Stopwatch.GetTimestamp();
        var executeEnd = executeStart;

        try
        {
            scenario.BeforeIteration(context);

            executeStart = Stopwatch.GetTimestamp();
            try
            {
                scenario.Execute(context);
            }
            finally
            {
                executeEnd = Stopwatch.GetTimestamp();
            }
        }
        catch (Exception e)
        {
            measuredStepError = e;
            measuredStepInterrupted = _coordinator.IsStopInterruption(e);
        }

        try
        {
            scenario.AfterIteration(context);
        }
        catch (Exception e)
        {
            afterIterationError = e;
            afterIterationInterrupted = _coordinator.IsStopInterruption(e);
        }

        var (outcome, error) = Classify(measuredStepError, measuredStepInterrupted, afterIterationError, afterIterationInterrupted);

        lock (_resultLock)
        {
            if (isWarmUp)
            {
                if (outcome == IterationOutcome.Failed)
                {
                    _failedWarmUpIterationCount++;
                }

                return;
            }

            _records.Add(new IterationRecord
            {
                WorkerId = _id,
                IterationId = context.IterationId,
                StartOffset = _coordinator.OffsetFromStart(executeStart),
                Duration = Stopwatch.GetElapsedTime(executeStart, executeEnd),
                Outcome = outcome
            });

            if (error is not null && _coordinator.TryReserveErrorDetail())
            {
                _iterationErrors.Add(new IterationError
                {
                    WorkerId = _id,
                    IterationId = context.IterationId,
                    Exception = error
                });
            }
        }
    }

    /// <summary>Returns the outcome of an iteration. For a failed iteration, it also returns the exception to report.</summary>
    private static (IterationOutcome Outcome, Exception? Error) Classify(
        Exception? measuredStepError,
        bool measuredStepInterrupted,
        Exception? afterIterationError,
        bool afterIterationInterrupted)
    {
        if (measuredStepError is not null)
        {
            return measuredStepInterrupted
                ? (IterationOutcome.Interrupted, null)
                : (IterationOutcome.Failed, measuredStepError);
        }

        // The measured step completed. Thus a cancelled AfterIteration does not change the measurement.
        if (afterIterationError is not null && !afterIterationInterrupted)
        {
            return (IterationOutcome.Failed, afterIterationError);
        }

        return (IterationOutcome.Succeeded, null);
    }

    private void AddFailure(WorkerStage stage, Exception exception)
    {
        lock (_resultLock)
        {
            _failures.Add(new WorkerFailure
            {
                WorkerId = _id,
                Stage = stage,
                Exception = exception
            });
        }
    }
}
