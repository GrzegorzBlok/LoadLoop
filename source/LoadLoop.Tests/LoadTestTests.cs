using System.Collections.Concurrent;
using Shouldly;
using Xunit;
using static LoadLoop.Tests.TestRun;

namespace LoadLoop.Tests;

public class LoadTestTests
{
    private const int WorkerCount = 3;
    private const int IterationsPerWorker = 3;

    /// <summary>This time is long enough for the run to report a blocked thread. It is short enough to keep the tests fast.</summary>
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(300);

    [Fact]
    public void ShouldReturnCompletedWhenDurationElapsed()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = WorkerCount,
            Duration = TimeSpan.FromMilliseconds(100)
        };

        var result = LoadTest.Run(options, RunData, () => new TestScenario(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
        result.Summary.MeasurementDuration.ShouldBe(options.Duration);
        result.WorkerFailures.ShouldBeEmpty();
        result.UnfinishedWorkerIds.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldCancelStopTokenWhenDurationElapsed()
    {
        // Without the cancellation of the token, the workers wait until the stop time-out. The status is then StopTimedOut.
        var options = new LoadTestOptions
        {
            WorkerCount = WorkerCount,
            Duration = TimeSpan.FromMilliseconds(100),
            StopTimeout = TimeSpan.FromSeconds(30)
        };

        var result = LoadTest.Run(
            options,
            RunData,
            () => new TestScenario
            {
                OnExecute = context =>
                {
                    context.StopToken.WaitHandle.WaitOne();
                    context.StopToken.ThrowIfCancellationRequested();
                }
            },
            TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
        result.UnfinishedWorkerIds.ShouldBeEmpty();
        result.Records.ShouldAllBe(r => r.Outcome == IterationOutcome.Interrupted);
    }

    [Fact]
    public void ShouldRunWhenSourceOfCallerTokenIsDisposed()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = TimeSpan.FromMilliseconds(100)
        };
        var cancellationSource = new CancellationTokenSource();
        var tokenOfDisposedSource = cancellationSource.Token;
        cancellationSource.Dispose();

        var result = LoadTest.Run(options, RunData, () => new TestScenario(), tokenOfDisposedSource);

        result.Status.ShouldBe(LoadTestStatus.Completed);
    }

    [Fact]
    public void ShouldRecordTimeOfExecuteAsDuration()
    {
        var executeTime = TimeSpan.FromMilliseconds(40);

        var result = RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnExecute = _ => Thread.Sleep(executeTime)
            });

        result.Records.Count.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        // The limit is half of the time, because a sleep can stop too early by a small quantity.
        // There is no upper limit, because an upper limit depends on the speed of the machine.
        result.Records.ShouldAllBe(r => r.Duration >= executeTime / 2);
    }

    [Fact]
    public void ShouldRecordIterationsOfOneWorkerInOrderWithoutOverlap()
    {
        var result = RunIterations(
            CreateOptions(workerCount: 1),
            iterationsPerWorker: 5,
            () => new TestScenario());

        result.Records[0].StartOffset.ShouldBeGreaterThanOrEqualTo(TimeSpan.Zero);
        result.Records
            .Zip(result.Records.Skip(1))
            .ShouldAllBe(pair => pair.Second.StartOffset >= pair.First.EndOffset);
        result.Records[^1].StartOffset.ShouldBeGreaterThan(TimeSpan.Zero);
    }

    [Fact]
    public void ShouldReturnRecordsOfEveryWorker()
    {
        var result = RunIterations(CreateOptions(WorkerCount), IterationsPerWorker, () => new TestScenario());

        result.Records
            .Select(r => r.WorkerId)
            .Distinct()
            .Order()
            .ShouldBe(Enumerable.Range(0, WorkerCount));
        result.Records.Count.ShouldBeGreaterThanOrEqualTo(WorkerCount * IterationsPerWorker);
        result.Summary.IterationCount.ShouldBe(result.Records.Count);
        result.Summary.SuccessfulIterationCount.ShouldBe(result.Records.Count);
    }

    [Fact]
    public void ShouldCreateOneScenarioForEachWorker()
    {
        var createdScenarios = new ConcurrentBag<TestScenario>();

        RunIterations(
            CreateOptions(WorkerCount),
            IterationsPerWorker,
            () =>
            {
                var scenario = new TestScenario();
                createdScenarios.Add(scenario);

                return scenario;
            });

        createdScenarios.Count.ShouldBe(WorkerCount);
    }

    [Fact]
    public void ShouldCallStepsInLifecycleOrder()
    {
        List<string> calls = [];
        var scenario = new TestScenario
        {
            OnSetUpWorker = _ => calls.Add(nameof(ILoadScenario<string>.SetUpWorker)),
            OnBeforeIteration = _ => calls.Add(nameof(ILoadScenario<string>.BeforeIteration)),
            OnExecute = _ => calls.Add(nameof(ILoadScenario<string>.Execute)),
            OnAfterIteration = _ => calls.Add(nameof(ILoadScenario<string>.AfterIteration)),
            OnTearDownWorker = _ => calls.Add(nameof(ILoadScenario<string>.TearDownWorker))
        };

        var result = RunIterations(CreateOptions(workerCount: 1), IterationsPerWorker, () => scenario);

        string[] iterationCalls =
        [
            nameof(ILoadScenario<string>.BeforeIteration),
            nameof(ILoadScenario<string>.Execute),
            nameof(ILoadScenario<string>.AfterIteration)
        ];
        string[] expectedCalls =
        [
            nameof(ILoadScenario<string>.SetUpWorker),
            .. Enumerable.Repeat(iterationCalls, result.Records.Count).SelectMany(c => c),
            nameof(ILoadScenario<string>.TearDownWorker)
        ];
        result.Records.Count.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        calls.ShouldBe(expectedCalls);
    }

    [Fact]
    public void ShouldRunScenarioThatOverridesOnlyExecute()
    {
        var result = RunIterations(CreateOptions(WorkerCount), IterationsPerWorker, () => new ExecuteOnlyScenario());

        result.WorkerFailures.ShouldBeEmpty();
        result.Summary.SuccessfulIterationCount.ShouldBeGreaterThanOrEqualTo(WorkerCount * IterationsPerWorker);
    }

    [Fact]
    public void ShouldCallOverriddenStepsOfLoadScenario()
    {
        var calls = new ConcurrentQueue<string>();

        RunIterations(CreateOptions(workerCount: 1), iterationsPerWorker: 1, () => new AllStepsScenario(calls));

        calls.Distinct().ShouldBe(
            [
                nameof(ILoadScenario<string>.SetUpWorker),
                nameof(ILoadScenario<string>.BeforeIteration),
                nameof(ILoadScenario<string>.Execute),
                nameof(ILoadScenario<string>.AfterIteration),
                nameof(ILoadScenario<string>.TearDownWorker)
            ]);
    }

    [Fact]
    public void ShouldGiveRunDataAndWorkerNumbersToScenario()
    {
        var workerContexts = new ConcurrentBag<WorkerContext<string>>();
        var iterationContexts = new ConcurrentBag<IterationContext<string>>();

        RunIterations(
            CreateOptions(WorkerCount),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnSetUpWorker = workerContexts.Add,
                OnExecute = iterationContexts.Add
            });

        workerContexts.Select(c => c.WorkerId).Order().ShouldBe(Enumerable.Range(0, WorkerCount));
        workerContexts.ShouldAllBe(c => c.RunData == RunData && c.WorkerCount == WorkerCount);
        iterationContexts.ShouldNotBeEmpty();
        iterationContexts.ShouldAllBe(c => c.RunData == RunData && c.WorkerCount == WorkerCount);
    }

    [Fact]
    public void ShouldGiveUniqueIterationIdsAcrossWorkers()
    {
        var result = RunIterations(CreateOptions(WorkerCount), IterationsPerWorker, () => new TestScenario());

        result.Records.Select(r => r.IterationId).Distinct().Count().ShouldBe(result.Records.Count);
    }

    [Fact]
    public void ShouldStartMeasurementWhenAllWorkersAreSetUp()
    {
        var setUpWorkerCount = 0;
        var executedBeforeAllWorkersWereSetUp = false;

        var result = RunIterations(
            CreateOptions(WorkerCount),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnSetUpWorker = context =>
                {
                    if (context.WorkerId == 0)
                    {
                        Thread.Sleep(150);
                    }

                    Interlocked.Increment(ref setUpWorkerCount);
                },
                OnExecute = context =>
                {
                    if (Volatile.Read(ref setUpWorkerCount) != context.WorkerCount)
                    {
                        Volatile.Write(ref executedBeforeAllWorkersWereSetUp, true);
                    }
                }
            });

        result.Records.ShouldNotBeEmpty();
        executedBeforeAllWorkersWereSetUp.ShouldBeFalse();
    }

    [Fact]
    public void ShouldNotIncludeBeforeIterationAndAfterIterationInIterationDuration()
    {
        var stepDuration = TimeSpan.FromMilliseconds(40);

        var result = RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnBeforeIteration = _ => Thread.Sleep(stepDuration),
                OnExecute = _ => { },
                OnAfterIteration = _ => Thread.Sleep(stepDuration)
            });

        // The test uses the median, because one slow thread switch must not cause a failure of the test.
        result.Summary.Percentile(50).ShouldBeLessThan(stepDuration / 2);
    }

    [Fact]
    public void ShouldNotRecordWarmUpIterations()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = WorkerCount,
            Duration = LongDuration,
            WarmUpIterationsPerWorker = 4
        };
        var warmUpIterationCount = 0;
        var measuredIterationCount = 0;

        var result = RunIterations(
            options,
            IterationsPerWorker,
            () => new TestScenario
            {
                OnExecute = context =>
                {
                    if (context.IsWarmUp)
                    {
                        Interlocked.Increment(ref warmUpIterationCount);
                    }
                    else
                    {
                        Interlocked.Increment(ref measuredIterationCount);
                    }
                }
            });

        warmUpIterationCount.ShouldBe(options.WorkerCount * options.WarmUpIterationsPerWorker);
        result.Records.Count.ShouldBe(measuredIterationCount);
    }

    [Fact]
    public void ShouldCountFailedWarmUpIterationsAndContinue()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = LongDuration,
            WarmUpIterationsPerWorker = 2
        };

        var result = RunIterations(
            options,
            IterationsPerWorker,
            () => new TestScenario
            {
                OnExecute = context =>
                {
                    if (context.IsWarmUp)
                    {
                        throw new InvalidOperationException();
                    }
                }
            });

        result.FailedWarmUpIterationCount.ShouldBe(options.WarmUpIterationsPerWorker);
        result.WorkerFailures.ShouldBeEmpty();
        result.Summary.SuccessfulIterationCount.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        result.Summary.FailedIterationCount.ShouldBe(0);
    }

    [Fact]
    public void ShouldRecordFailedIterationAndContinueWhenExecuteThrows()
    {
        var exception = new InvalidOperationException();

        var result = RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnExecute = context =>
                {
                    if (context.WorkerIterationId == 0)
                    {
                        throw exception;
                    }
                }
            });

        result.Summary.FailedIterationCount.ShouldBe(1);
        result.Summary.SuccessfulIterationCount.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker - 1);
        var failedRecord = result.Records.Single(r => r.Outcome == IterationOutcome.Failed);
        var error = result.IterationErrors.ShouldHaveSingleItem();
        error.Exception.ShouldBeSameAs(exception);
        error.IterationId.ShouldBe(failedRecord.IterationId);
        error.WorkerId.ShouldBe(failedRecord.WorkerId);
    }

    [Fact]
    public void ShouldRecordFailedIterationWhenExecuteThrowsCancellationBeforeStop()
    {
        var result = RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnExecute = _ => throw new OperationCanceledException()
            });

        // The first iteration occurred before the stop. Thus the stop did not cause its cancellation.
        result.Records[0].Outcome.ShouldBe(IterationOutcome.Failed);
        result.IterationErrors.ShouldNotBeEmpty();
    }

    [Fact]
    public void ShouldRecordFailedIterationWhenExecuteThrewBeforeStopAndStopCameDuringAfterIteration()
    {
        using var stopWhenWorkerWaits = new StopWhenAllWorkersWait(workerCount: 1);
        var exception = new OperationCanceledException();

        var result = LoadTest.Run(
            CreateOptions(workerCount: 1),
            RunData,
            () => new TestScenario
            {
                OnExecute = _ => throw exception,
                OnAfterIteration = context =>
                {
                    stopWhenWorkerWaits.WorkerWaits();
                    context.StopToken.WaitHandle.WaitOne();
                }
            },
            stopWhenWorkerWaits.Token);

        result.Records.ShouldHaveSingleItem().Outcome.ShouldBe(IterationOutcome.Failed);
        result.IterationErrors.ShouldHaveSingleItem().Exception.ShouldBeSameAs(exception);
    }

    [Fact]
    public void ShouldRecordFailedIterationWhenCallTimesOutAfterStop()
    {
        using var stopWhenWorkerWaits = new StopWhenAllWorkersWait(workerCount: 1);
        // HttpClient reports its own time-out with an exception of this structure.
        var exception = new TaskCanceledException("The request timed out.", new TimeoutException());

        var result = LoadTest.Run(
            CreateOptions(workerCount: 1),
            RunData,
            () => new TestScenario
            {
                OnExecute = context =>
                {
                    stopWhenWorkerWaits.WorkerWaits();
                    context.StopToken.WaitHandle.WaitOne();

                    throw exception;
                }
            },
            stopWhenWorkerWaits.Token);

        result.Records.ShouldHaveSingleItem().Outcome.ShouldBe(IterationOutcome.Failed);
        result.IterationErrors.ShouldHaveSingleItem().Exception.ShouldBeSameAs(exception);
    }

    [Fact]
    public void ShouldCallAfterIterationWhenExecuteThrows()
    {
        var executeCount = 0;
        var afterIterationCount = 0;

        RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnExecute = _ =>
                {
                    executeCount++;

                    throw new InvalidOperationException();
                },
                OnAfterIteration = _ => afterIterationCount++
            });

        executeCount.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        afterIterationCount.ShouldBe(executeCount);
    }

    [Fact]
    public void ShouldSkipExecuteAndCallAfterIterationWhenBeforeIterationThrows()
    {
        var executeCount = 0;
        var afterIterationCount = 0;

        var result = RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnBeforeIteration = _ => throw new InvalidOperationException(),
                OnExecute = _ => executeCount++,
                OnAfterIteration = _ => afterIterationCount++
            });

        executeCount.ShouldBe(0);
        afterIterationCount.ShouldBe(result.Records.Count);
        result.Records.Count.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        result.Records.ShouldAllBe(r => r.Outcome == IterationOutcome.Failed && r.Duration == TimeSpan.Zero);
    }

    [Fact]
    public void ShouldRecordFailedIterationWhenAfterIterationThrows()
    {
        var result = RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnAfterIteration = _ => throw new InvalidOperationException()
            });

        result.Records.Count.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        result.Summary.FailedIterationCount.ShouldBe(result.Records.Count);
    }

    [Fact]
    public void ShouldKeepErrorDetailsUpToTheLimit()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = WorkerCount,
            Duration = LongDuration,
            MaxErrorDetails = 2
        };

        var result = RunIterations(
            options,
            IterationsPerWorker,
            () => new TestScenario
            {
                OnExecute = _ => throw new InvalidOperationException()
            });

        result.Summary.FailedIterationCount.ShouldBeGreaterThan(options.MaxErrorDetails);
        result.IterationErrors.Count.ShouldBe(options.MaxErrorDetails);
    }

    [Fact]
    public void ShouldReturnWorkerFailedWithoutMeasurementWhenSetUpWorkerThrows()
    {
        const int failingWorkerId = 1;
        var exception = new InvalidOperationException();
        var executeCount = 0;
        var tornDownWorkerIds = new ConcurrentBag<int>();

        var result = LoadTest.Run(
            CreateOptions(WorkerCount),
            RunData,
            () => new TestScenario
            {
                OnSetUpWorker = context =>
                {
                    if (context.WorkerId == failingWorkerId)
                    {
                        throw exception;
                    }
                },
                OnExecute = _ => Interlocked.Increment(ref executeCount),
                OnTearDownWorker = context => tornDownWorkerIds.Add(context.WorkerId)
            },
            TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.WorkerFailed);
        var failure = result.WorkerFailures.ShouldHaveSingleItem();
        failure.WorkerId.ShouldBe(failingWorkerId);
        failure.Stage.ShouldBe(WorkerStage.SetUp);
        failure.Exception.ShouldBeSameAs(exception);
        executeCount.ShouldBe(0);
        result.Records.ShouldBeEmpty();
        result.Summary.MeasurementDuration.ShouldBe(TimeSpan.Zero);
        // Only the workers that completed the set-up do the tear-down.
        tornDownWorkerIds.Order().ShouldBe(Enumerable.Range(0, WorkerCount).Where(id => id != failingWorkerId));
    }

    [Fact]
    public void ShouldStopSetUpOfOtherWorkersWhenSetUpWorkerThrows()
    {
        const int failingWorkerId = 0;
        var stopObservedByOtherWorker = false;

        var result = LoadTest.Run(
            CreateOptions(workerCount: 2),
            RunData,
            () => new TestScenario
            {
                OnSetUpWorker = context =>
                {
                    if (context.WorkerId == failingWorkerId)
                    {
                        throw new InvalidOperationException();
                    }

                    stopObservedByOtherWorker = context.StopToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                    context.StopToken.ThrowIfCancellationRequested();
                }
            },
            TestContext.Current.CancellationToken);

        stopObservedByOtherWorker.ShouldBeTrue();
        result.Status.ShouldBe(LoadTestStatus.WorkerFailed);
        // The run does not report the set-up that the stop cancelled as a failure.
        result.WorkerFailures.ShouldHaveSingleItem().WorkerId.ShouldBe(failingWorkerId);
        result.UnfinishedWorkerIds.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldNotWaitForSetUpTimeoutWhenSetUpWorkerThrowsAndOtherWorkerIgnoresStopToken()
    {
        const int failingWorkerId = 0;
        const int blockedWorkerId = 1;
        var options = new LoadTestOptions
        {
            WorkerCount = 2,
            Duration = LongDuration,
            // There is no limit. The run must return because of the failure, not because of this time-out.
            SetUpTimeout = Timeout.InfiniteTimeSpan,
            StopTimeout = ShortTimeout
        };
        using var releaseWorker = new ManualResetEventSlim(false);
        using var workerEnded = new ManualResetEventSlim(false);

        try
        {
            var result = LoadTest.Run(
                options,
                RunData,
                () => new TestScenario
                {
                    OnSetUpWorker = context =>
                    {
                        if (context.WorkerId == failingWorkerId)
                        {
                            throw new InvalidOperationException();
                        }

                        releaseWorker.Wait();
                    },
                    OnTearDownWorker = _ => workerEnded.Set()
                },
                TestContext.Current.CancellationToken);

            // The blocked worker gives the status. The worker failures show the cause.
            result.Status.ShouldBe(LoadTestStatus.StopTimedOut);
            // The test does not check for "only the blocked worker".
            // On a busy machine, the thread of the failed worker can also stop after the short time-out.
            result.UnfinishedWorkerIds.ShouldContain(blockedWorkerId);
            result.WorkerFailures.ShouldHaveSingleItem().WorkerId.ShouldBe(failingWorkerId);
            result.Records.ShouldBeEmpty();
        }
        finally
        {
            ReleaseAndWait(releaseWorker, workerEnded);
        }
    }

    [Fact]
    public void ShouldReturnWorkerFailedWhenScenarioFactoryReturnsNull()
    {
        var result = LoadTest.Run<TestScenario, string>(CreateOptions(workerCount: 1), RunData, () => null!, TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.WorkerFailed);
        var failure = result.WorkerFailures.ShouldHaveSingleItem();
        failure.Stage.ShouldBe(WorkerStage.SetUp);
        failure.Exception.ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public void ShouldReturnWorkerFailedWithRecordsWhenTearDownWorkerThrows()
    {
        var exception = new InvalidOperationException();

        var result = RunIterations(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnTearDownWorker = _ => throw exception
            });

        result.Status.ShouldBe(LoadTestStatus.WorkerFailed);
        var failure = result.WorkerFailures.ShouldHaveSingleItem();
        failure.Stage.ShouldBe(WorkerStage.TearDown);
        failure.Exception.ShouldBeSameAs(exception);
        result.Records.Count.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
    }

    [Fact]
    public void ShouldReturnSetUpTimedOutWithoutMeasurementWhenSetUpWorkerDoesNotEnd()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = LongDuration,
            SetUpTimeout = ShortTimeout,
            StopTimeout = ShortTimeout
        };
        using var releaseWorker = new ManualResetEventSlim(false);
        using var workerEnded = new ManualResetEventSlim(false);
        var executeCount = 0;

        try
        {
            var result = LoadTest.Run(
                options,
                RunData,
                () => new TestScenario
                {
                    OnSetUpWorker = _ => releaseWorker.Wait(),
                    OnExecute = _ => executeCount++,
                    OnTearDownWorker = _ => workerEnded.Set()
                },
                TestContext.Current.CancellationToken);

            result.Status.ShouldBe(LoadTestStatus.SetUpTimedOut);
            result.UnfinishedWorkerIds.ShouldBe([0]);
            result.Records.ShouldBeEmpty();
            executeCount.ShouldBe(0);
        }
        finally
        {
            ReleaseAndWait(releaseWorker, workerEnded);
        }
    }

    [Fact]
    public void ShouldReturnSetUpTimedOutWithoutUnfinishedWorkersWhenSetUpWorkerObservesStopToken()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = WorkerCount,
            Duration = LongDuration,
            SetUpTimeout = ShortTimeout
        };

        var result = LoadTest.Run(
            options,
            RunData,
            () => new TestScenario
            {
                OnSetUpWorker = context =>
                {
                    context.StopToken.WaitHandle.WaitOne();
                    context.StopToken.ThrowIfCancellationRequested();
                }
            },
            TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.SetUpTimedOut);
        result.UnfinishedWorkerIds.ShouldBeEmpty();
        result.WorkerFailures.ShouldBeEmpty();
        result.Records.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReturnSetUpTimedOutWhenWarmUpIterationDoesNotEnd()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = LongDuration,
            WarmUpIterationsPerWorker = 1,
            SetUpTimeout = ShortTimeout,
            StopTimeout = ShortTimeout
        };
        using var releaseWorker = new ManualResetEventSlim(false);
        using var workerEnded = new ManualResetEventSlim(false);

        try
        {
            var result = LoadTest.Run(
                options,
                RunData,
                () => new TestScenario
                {
                    OnExecute = _ => releaseWorker.Wait(),
                    OnTearDownWorker = _ => workerEnded.Set()
                },
                TestContext.Current.CancellationToken);

            result.Status.ShouldBe(LoadTestStatus.SetUpTimedOut);
            result.UnfinishedWorkerIds.ShouldBe([0]);
            result.Records.ShouldBeEmpty();
        }
        finally
        {
            ReleaseAndWait(releaseWorker, workerEnded);
        }
    }

    [Fact]
    public void ShouldReturnStopTimedOutWhenExecuteDoesNotEnd()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = LongDuration,
            StopTimeout = ShortTimeout
        };
        using var stopWhenWorkerWaits = new StopWhenAllWorkersWait(options.WorkerCount);
        using var releaseWorker = new ManualResetEventSlim(false);
        using var workerEnded = new ManualResetEventSlim(false);

        try
        {
            var result = LoadTest.Run(
                options,
                RunData,
                () => new TestScenario
                {
                    OnExecute = _ =>
                    {
                        stopWhenWorkerWaits.WorkerWaits();
                        releaseWorker.Wait();
                    },
                    OnTearDownWorker = _ => workerEnded.Set()
                },
                stopWhenWorkerWaits.Token);

            result.Status.ShouldBe(LoadTestStatus.StopTimedOut);
            result.UnfinishedWorkerIds.ShouldBe([0]);
            result.Records.ShouldBeEmpty();
        }
        finally
        {
            ReleaseAndWait(releaseWorker, workerEnded);
        }
    }

    [Fact]
    public void ShouldReturnStopTimedOutWithRecordsWhenTearDownWorkerDoesNotEnd()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = LongDuration,
            StopTimeout = ShortTimeout
        };
        using var releaseWorker = new ManualResetEventSlim(false);
        using var workerEnded = new ManualResetEventSlim(false);

        try
        {
            var result = RunIterations(
                options,
                IterationsPerWorker,
                () => new TestScenario
                {
                    OnTearDownWorker = _ =>
                    {
                        releaseWorker.Wait();
                        workerEnded.Set();
                    }
                });

            result.Status.ShouldBe(LoadTestStatus.StopTimedOut);
            result.UnfinishedWorkerIds.ShouldBe([0]);
            result.Summary.SuccessfulIterationCount.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        }
        finally
        {
            ReleaseAndWait(releaseWorker, workerEnded);
        }
    }

    [Fact]
    public void ShouldReturnCancelledWithRecordsWhenCallerCancelsDuringMeasurement()
    {
        var tornDownWorkerCount = 0;

        var result = RunIterations(
            CreateOptions(WorkerCount),
            IterationsPerWorker,
            () => new TestScenario
            {
                OnTearDownWorker = _ => Interlocked.Increment(ref tornDownWorkerCount)
            });

        result.Status.ShouldBe(LoadTestStatus.Cancelled);
        result.Records.Count.ShouldBeGreaterThanOrEqualTo(WorkerCount * IterationsPerWorker);
        result.Summary.MeasurementDuration.ShouldBeGreaterThan(TimeSpan.Zero);
        result.Summary.MeasurementDuration.ShouldBeLessThan(LongDuration);
        tornDownWorkerCount.ShouldBe(WorkerCount);
    }

    [Fact]
    public void ShouldReturnCancelledWithoutMeasurementWhenCallerCancelledBeforeStart()
    {
        using var cancellationSource = new CancellationTokenSource();
        cancellationSource.Cancel();
        var executeCount = 0;

        var result = LoadTest.Run(
            CreateOptions(WorkerCount),
            RunData,
            () => new TestScenario
            {
                OnExecute = _ => Interlocked.Increment(ref executeCount)
            },
            cancellationSource.Token);

        result.Status.ShouldBe(LoadTestStatus.Cancelled);
        result.Records.ShouldBeEmpty();
        executeCount.ShouldBe(0);
    }

    [Fact]
    public void ShouldReturnCancelledWhenCallerCancelsDuringSetUp()
    {
        using var cancellationSource = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var workersInSetUp = 0;

        var result = LoadTest.Run(
            CreateOptions(WorkerCount),
            RunData,
            () => new TestScenario
            {
                OnSetUpWorker = context =>
                {
                    if (Interlocked.Increment(ref workersInSetUp) == context.WorkerCount)
                    {
                        cancellationSource.Cancel();
                    }

                    context.StopToken.WaitHandle.WaitOne();
                    context.StopToken.ThrowIfCancellationRequested();
                }
            },
            cancellationSource.Token);

        result.Status.ShouldBe(LoadTestStatus.Cancelled);
        result.WorkerFailures.ShouldBeEmpty();
        result.UnfinishedWorkerIds.ShouldBeEmpty();
        result.Records.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldRecordInterruptedIterationWhenStopCancelsExecute()
    {
        using var stopWhenAllWorkersWait = new StopWhenAllWorkersWait(WorkerCount);

        var result = LoadTest.Run(
            CreateOptions(WorkerCount),
            RunData,
            () => new TestScenario
            {
                OnExecute = stopWhenAllWorkersWait.WaitForStop
            },
            stopWhenAllWorkersWait.Token);

        result.Records.Count.ShouldBe(WorkerCount);
        result.Records.ShouldAllBe(r => r.Outcome == IterationOutcome.Interrupted);
        result.Summary.InterruptedIterationCount.ShouldBe(WorkerCount);
        result.Summary.FailedIterationCount.ShouldBe(0);
        result.Summary.SuccessfulIterationsPerSecond.ShouldBe(0);
        result.IterationErrors.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldRecordInterruptedIterationWhenCancellationIsWrappedInAggregateException()
    {
        using var stopWhenAllWorkersWait = new StopWhenAllWorkersWait(WorkerCount);

        var result = LoadTest.Run(
            CreateOptions(WorkerCount),
            RunData,
            () => new BlockingTaskWaitScenario(stopWhenAllWorkersWait),
            stopWhenAllWorkersWait.Token);

        result.Records.Count.ShouldBe(WorkerCount);
        result.Records.ShouldAllBe(r => r.Outcome == IterationOutcome.Interrupted);
        result.IterationErrors.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldRecordSuccessfulIterationWhenStopCancelsAfterIteration()
    {
        using var stopWhenAllWorkersWait = new StopWhenAllWorkersWait(WorkerCount);

        var result = LoadTest.Run(
            CreateOptions(WorkerCount),
            RunData,
            () => new TestScenario
            {
                OnExecute = _ => { },
                OnAfterIteration = stopWhenAllWorkersWait.WaitForStop
            },
            stopWhenAllWorkersWait.Token);

        result.Records.Count.ShouldBe(WorkerCount);
        result.Records.ShouldAllBe(r => r.Outcome == IterationOutcome.Succeeded);
    }

    [Fact]
    public void ShouldReturnResultWhenStopTokenCallbackThrows()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = WorkerCount,
            Duration = TimeSpan.FromMilliseconds(100)
        };

        var result = LoadTest.Run(
            options,
            RunData,
            () => new TestScenario
            {
                OnSetUpWorker = context => context.StopToken.Register(() => throw new InvalidOperationException())
            },
            TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
        result.WorkerFailures.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReturnResultWhenStopTokenCallbackDoesNotEnd()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = TimeSpan.FromMilliseconds(100),
            StopTimeout = TimeSpan.FromSeconds(30)
        };
        using var releaseCallback = new ManualResetEventSlim(false);
        using var callbackEnded = new ManualResetEventSlim(false);

        try
        {
            var result = LoadTest.Run(
                options,
                RunData,
                () => new TestScenario
                {
                    OnSetUpWorker = context => context.StopToken.Register(() =>
                    {
                        releaseCallback.Wait();
                        callbackEnded.Set();
                    })
                },
                TestContext.Current.CancellationToken);

            result.Status.ShouldBe(LoadTestStatus.Completed);
            callbackEnded.IsSet.ShouldBeFalse();
        }
        finally
        {
            ReleaseAndWait(releaseCallback, callbackEnded);
        }
    }

    [Fact]
    public void ShouldAcceptSetUpTimeoutWithoutLimit()
    {
        var options = new LoadTestOptions
        {
            WorkerCount = 1,
            Duration = LongDuration,
            SetUpTimeout = Timeout.InfiniteTimeSpan
        };

        var result = RunIterations(options, IterationsPerWorker, () => new TestScenario());

        result.Summary.SuccessfulIterationCount.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
    }

    [Theory]
    [InlineData(0, 100, 0, 1000, 100, 0)]
    [InlineData(-1, 100, 0, 1000, 100, 0)]
    [InlineData(1, 0, 0, 1000, 100, 0)]
    [InlineData(1, -100, 0, 1000, 100, 0)]
    [InlineData(1, 100, -1, 1000, 100, 0)]
    [InlineData(1, 100, 0, 0, 100, 0)]
    [InlineData(1, 100, 0, -5, 100, 0)]
    [InlineData(1, 100, 0, 1000, 0, 0)]
    [InlineData(1, 100, 0, 1000, -100, 0)]
    [InlineData(1, 100, 0, 1000, 100, -1)]
    public void ShouldThrowWhenOptionIsOutOfRange(
        int workerCount,
        int durationMilliseconds,
        int warmUpIterationsPerWorker,
        int setUpTimeoutMilliseconds,
        int stopTimeoutMilliseconds,
        int maxErrorDetails)
    {
        var options = new LoadTestOptions
        {
            WorkerCount = workerCount,
            Duration = TimeSpan.FromMilliseconds(durationMilliseconds),
            WarmUpIterationsPerWorker = warmUpIterationsPerWorker,
            SetUpTimeout = TimeSpan.FromMilliseconds(setUpTimeoutMilliseconds),
            StopTimeout = TimeSpan.FromMilliseconds(stopTimeoutMilliseconds),
            MaxErrorDetails = maxErrorDetails
        };
        var scenarioCreated = false;

        Should.Throw<ArgumentException>(() => LoadTest.Run(
            options,
            RunData,
            () =>
            {
                scenarioCreated = true;

                return new TestScenario();
            },
            TestContext.Current.CancellationToken));
        scenarioCreated.ShouldBeFalse();
    }

    /// <summary>Releases a blocked thread of the run. Then waits for its end, before the test disposes the events that the thread uses.</summary>
    private static void ReleaseAndWait(ManualResetEventSlim release, ManualResetEventSlim ended)
    {
        release.Set();
        ended.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
    }

    private sealed class ExecuteOnlyScenario : LoadScenario<string>
    {
        public override void Execute(IterationContext<string> context)
        {
        }
    }

    private sealed class AllStepsScenario(ConcurrentQueue<string> calls) : LoadScenario<string>
    {
        public override void SetUpWorker(WorkerContext<string> context)
        {
            calls.Enqueue(nameof(SetUpWorker));
        }

        public override void BeforeIteration(IterationContext<string> context)
        {
            calls.Enqueue(nameof(BeforeIteration));
        }

        public override void Execute(IterationContext<string> context)
        {
            calls.Enqueue(nameof(Execute));
        }

        public override void AfterIteration(IterationContext<string> context)
        {
            calls.Enqueue(nameof(AfterIteration));
        }

        public override void TearDownWorker(WorkerContext<string> context)
        {
            calls.Enqueue(nameof(TearDownWorker));
        }
    }

    /// <summary>Waits for a task with Wait(). Thus the cancellation comes in an AggregateException.</summary>
    private sealed class BlockingTaskWaitScenario(StopWhenAllWorkersWait stopWhenAllWorkersWait) : LoadScenario<string>
    {
        public override void Execute(IterationContext<string> context)
        {
            stopWhenAllWorkersWait.WorkerWaits();
            Task.Delay(Timeout.InfiniteTimeSpan, context.StopToken).Wait(CancellationToken.None);
        }
    }

    /// <summary>
    /// Cancels the run at the moment when all workers are in the same step.
    /// Thus the stop cancels one iteration of each worker, and the speed of the machine has no effect on this number.
    /// </summary>
    private sealed class StopWhenAllWorkersWait(int workerCount) : IDisposable
    {
        private readonly CancellationTokenSource _cancellationSource =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        private int _waitingWorkerCount;

        public CancellationToken Token => _cancellationSource.Token;

        public void WorkerWaits()
        {
            if (Interlocked.Increment(ref _waitingWorkerCount) == workerCount)
            {
                _cancellationSource.Cancel();
            }
        }

        public void WaitForStop(IterationContext<string> context)
        {
            WorkerWaits();
            context.StopToken.WaitHandle.WaitOne();
            context.StopToken.ThrowIfCancellationRequested();
        }

        public void Dispose()
        {
            _cancellationSource.Dispose();
        }
    }
}
