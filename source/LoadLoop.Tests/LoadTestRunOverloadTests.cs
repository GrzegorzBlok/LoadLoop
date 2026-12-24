using Shouldly;
using Xunit;
using static LoadLoop.Tests.TestRun;

namespace LoadLoop.Tests;

/// <summary>
/// The calls in these tests have forms for which the compiler cannot find one scenario class.
/// The tests show that these forms compile and run with the overload for a factory of the interface type.
/// </summary>
public class LoadTestRunOverloadTests
{
    private static readonly LoadTestOptions ShortRun = new()
    {
        WorkerCount = 2,
        Duration = TimeSpan.FromMilliseconds(100)
    };

    [Fact]
    public void ShouldRunWhenFactoryReturnsOneOfTwoScenarioClasses()
    {
        var workerNumber = 0;

        var result = LoadTest.Run(
            ShortRun,
            RunData,
            () => Interlocked.Increment(ref workerNumber) % 2 == 0 ? new FirstScenario() : new SecondScenario(),
            TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
        result.WorkerFailures.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldRunWhenOnlyRunDataTypeIsGivenAsTypeArgument()
    {
        var result = LoadTest.Run<string>(ShortRun, RunData, () => new FirstScenario(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
    }

    [Fact]
    public void ShouldRunWhenRunDataIsNull()
    {
        var result = LoadTest.Run<string?>(ShortRun, null, () => new NullRunDataScenario(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
        result.WorkerFailures.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldReturnWorkerFailedWhenInterfaceFactoryReturnsScenarioWithAsyncVoidStep()
    {
        // The compiler does not know the scenario class here. Thus LoadLoop examines the class when a worker creates the object.
        var result = LoadTest.Run<string>(ShortRun, RunData, () => new AsyncVoidScenario(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.WorkerFailed);
        result.WorkerFailures.ShouldAllBe(f => f.Stage == WorkerStage.SetUp && f.Exception is ArgumentException);
        result.Records.ShouldBeEmpty();
    }

    private sealed class FirstScenario : LoadScenario<string>
    {
        public override void Execute(IterationContext<string> context)
        {
            Thread.Sleep(1);
        }
    }

    private sealed class SecondScenario : LoadScenario<string>
    {
        public override void Execute(IterationContext<string> context)
        {
            Thread.Sleep(1);
        }
    }

    private sealed class NullRunDataScenario : LoadScenario<string?>
    {
        public override void SetUpWorker(WorkerContext<string?> context)
        {
            context.RunData.ShouldBeNull();
        }

        public override void Execute(IterationContext<string?> context)
        {
            Thread.Sleep(1);
        }
    }

    private sealed class AsyncVoidScenario : LoadScenario<string>
    {
        public override async void Execute(IterationContext<string> context)
        {
            await Task.Yield();
        }
    }
}
