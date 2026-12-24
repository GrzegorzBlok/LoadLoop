using Xunit;

namespace LoadLoop.Tests;

/// <summary>
/// Does a load test that stops at a count of iterations, not at a time.
/// Thus the speed of the machine has no effect on the result of a test.
/// </summary>
internal static class TestRun
{
    public const string RunData = "data of the run";

    /// <summary>The upper limit of a run that stops at a count of iterations. A test that passes does not get to this limit.</summary>
    public static readonly TimeSpan LongDuration = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Continues the run until each worker completes the given number of measured iterations as a minimum.
    /// Then cancels the run. Thus the status of a run without problems is <see cref="LoadTestStatus.Cancelled"/>.
    /// </summary>
    public static LoadTestResult RunIterations(
        LoadTestOptions options,
        int iterationsPerWorker,
        Func<ILoadScenario<string>> createScenario)
    {
        using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var limit = new IterationLimit(options.WorkerCount, iterationsPerWorker, cancellationSource);

        return LoadTest.Run(
            options,
            RunData,
            () => new LimitedScenario(createScenario(), limit),
            cancellationSource.Token);
    }

    /// <summary>
    /// Continues the run until the scenario objects reported the given number of iterations for each worker, as a total.
    /// Then cancels the run. This method is for scenario classes with step attributes.
    /// Such a class reports the end of each measured step to the counter that it gets.
    /// </summary>
    public static LoadTestResult RunCountedIterations<TScenario>(
        LoadTestOptions options,
        int iterationsPerWorker,
        Func<IterationCounter, TScenario> createScenario)
        where TScenario : class
    {
        using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var counter = new IterationCounter(options.WorkerCount * iterationsPerWorker, cancellationSource);

        return LoadTest.Run(options, RunData, () => createScenario(counter), cancellationSource.Token);
    }

    public static LoadTestOptions CreateOptions(int workerCount)
    {
        return new LoadTestOptions
        {
            WorkerCount = workerCount,
            Duration = LongDuration
        };
    }

    /// <summary>Cancels the run when the scenario objects reported the given total number of iterations.</summary>
    public sealed class IterationCounter(int iterationLimit, CancellationTokenSource cancellationSource)
    {
        private int _iterationCount;

        public void IterationEnded()
        {
            if (Interlocked.Increment(ref _iterationCount) == iterationLimit)
            {
                cancellationSource.Cancel();
            }
        }
    }

    private sealed class IterationLimit(int workerCount, int iterationsPerWorker, CancellationTokenSource cancellationSource)
    {
        // Only one worker thread uses each element.
        private readonly int[] _iterationCounts = new int[workerCount];
        private int _workersAtLimit;

        public void IterationEnded(int workerId)
        {
            if (++_iterationCounts[workerId] == iterationsPerWorker
                && Interlocked.Increment(ref _workersAtLimit) == workerCount)
            {
                cancellationSource.Cancel();
            }
        }
    }

    private sealed class LimitedScenario(ILoadScenario<string> inner, IterationLimit limit) : ILoadScenario<string>
    {
        public void SetUpWorker(WorkerContext<string> context)
        {
            inner.SetUpWorker(context);
        }

        public void BeforeIteration(IterationContext<string> context)
        {
            inner.BeforeIteration(context);
        }

        public void Execute(IterationContext<string> context)
        {
            inner.Execute(context);
        }

        public void AfterIteration(IterationContext<string> context)
        {
            try
            {
                inner.AfterIteration(context);
            }
            finally
            {
                if (!context.IsWarmUp)
                {
                    limit.IterationEnded(context.WorkerId);
                }
            }
        }

        public void TearDownWorker(WorkerContext<string> context)
        {
            inner.TearDownWorker(context);
        }
    }
}
