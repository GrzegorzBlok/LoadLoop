using System.Collections.Concurrent;
using Shouldly;
using Xunit;
using static LoadLoop.Tests.TestRun;

namespace LoadLoop.Tests;

public class AttributedScenarioTests
{
    private const int IterationsPerWorker = 3;

    [Fact]
    public void ShouldCallAttributedStepsInLifecycleOrder()
    {
        List<string> calls = [];

        var result = RunCountedIterations(CreateOptions(workerCount: 1), IterationsPerWorker, counter => new AllStepsScenario(calls, counter));

        string[] iterationCalls =
        [
            nameof(AllStepsScenario.PrepareIteration),
            nameof(AllStepsScenario.DoWork),
            nameof(AllStepsScenario.CleanIteration)
        ];
        string[] expectedCalls =
        [
            nameof(AllStepsScenario.Open),
            .. Enumerable.Repeat(iterationCalls, result.Records.Count).SelectMany(c => c),
            nameof(AllStepsScenario.Close)
        ];
        result.Records.Count.ShouldBeGreaterThanOrEqualTo(IterationsPerWorker);
        calls.ShouldBe(expectedCalls);
    }

    [Fact]
    public void ShouldRunScenarioThatHasOnlyExecuteAttribute()
    {
        var result = RunCountedIterations(CreateOptions(workerCount: 3), IterationsPerWorker, counter => new ExecuteOnlyScenario(counter));

        result.WorkerFailures.ShouldBeEmpty();
        result.Summary.SuccessfulIterationCount.ShouldBeGreaterThanOrEqualTo(3 * IterationsPerWorker);
    }

    [Fact]
    public void ShouldGiveContextsToAttributedSteps()
    {
        var contextsOfSteps = new ConcurrentBag<(string Step, WorkerContext<string> Context)>();

        RunCountedIterations(CreateOptions(workerCount: 2), IterationsPerWorker, counter => new ContextScenario(contextsOfSteps, counter));

        // Each step puts its context in the bag: the worker steps, and the iteration steps with the two permitted parameter types.
        contextsOfSteps.Select(c => c.Step).Distinct().Order().ShouldBe(
            new[]
            {
                nameof(ContextScenario.Open),
                nameof(ContextScenario.PrepareIteration),
                nameof(ContextScenario.DoWork),
                nameof(ContextScenario.Close)
            }.Order());
        contextsOfSteps.ShouldAllBe(c => c.Context.RunData == RunData && c.Context.WorkerCount == 2);
        contextsOfSteps
            .Where(c => c.Step is nameof(ContextScenario.PrepareIteration) or nameof(ContextScenario.DoWork))
            .ShouldAllBe(c => c.Context is IterationContext<string>);
    }

    [Fact]
    public void ShouldCallNonPublicStepsAndStepsOfBaseClass()
    {
        var calls = new ConcurrentQueue<string>();

        RunCountedIterations(CreateOptions(workerCount: 1), iterationsPerWorker: 1, counter => new DerivedScenario(calls, counter));

        calls.Distinct().ShouldBe(["private set-up of base class", "protected before-iteration of base class", "internal execute of derived class"]);
    }

    [Fact]
    public void ShouldCallOverrideOfAttributedVirtualStep()
    {
        var calls = new ConcurrentQueue<string>();

        var result = RunCountedIterations(CreateOptions(workerCount: 1), IterationsPerWorker, counter => new OverrideScenario(calls, counter));

        calls.Count.ShouldBe(result.Records.Count);
        calls.ShouldAllBe(call => call == "override");
    }

    [Fact]
    public void ShouldRecordOriginalExceptionWhenAttributedExecuteThrows()
    {
        var exception = new InvalidOperationException();

        var result = RunCountedIterations(CreateOptions(workerCount: 1), IterationsPerWorker, counter => new ThrowingScenario(exception, counter));

        result.Summary.FailedIterationCount.ShouldBe(result.Records.Count);
        result.IterationErrors.ShouldNotBeEmpty();
        result.IterationErrors.ShouldAllBe(e => ReferenceEquals(e.Exception, exception));
    }

    [Fact]
    public void ShouldExamineClassOfEachScenarioObjectWhenFactoryTypeIsObject()
    {
        var result = LoadTest.Run<object, string>(CreateOptions(workerCount: 1), RunData, () => new NoExecuteScenario(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.WorkerFailed);
        var failure = result.WorkerFailures.ShouldHaveSingleItem();
        failure.Stage.ShouldBe(WorkerStage.SetUp);
        failure.Exception.ShouldBeOfType<ArgumentException>().Message.ShouldContain(nameof(NoExecuteScenario));
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenClassHasNoExecuteStep()
    {
        ShouldRejectScenario(() => new NoExecuteScenario(), nameof(NoExecuteScenario), "[Execute]");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenClassHasNoStepAttributes()
    {
        ShouldRejectScenario(() => new PlainClass(), nameof(PlainClass), "[Execute]");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenClassHasTwoMethodsForOneStep()
    {
        ShouldRejectScenario(() => new TwoExecuteScenario(), nameof(TwoExecuteScenario.First), nameof(TwoExecuteScenario.Second));
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepReturnsTask()
    {
        ShouldRejectScenario(() => new TaskStepScenario(), nameof(TaskStepScenario.DoWorkAsync), "void");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenAttributedStepIsAsyncVoid()
    {
        ShouldRejectScenario(() => new AsyncVoidStepScenario(), nameof(AsyncVoidStepScenario.DoWork), "async void");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepOfLoadScenarioIsAsyncVoid()
    {
        ShouldRejectScenario(() => new AsyncVoidLoadScenario(), nameof(AsyncVoidLoadScenario.Execute), "async void");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepHasParameterOfOtherType()
    {
        // The class is correct for run data of the type int. Thus the message also tells the user to give the type arguments.
        ShouldRejectScenario(() => new WrongParameterScenario(), nameof(WrongParameterScenario.DoWork), "IterationContext<String>", "type arguments");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenWorkerStepHasIterationContextParameter()
    {
        ShouldRejectScenario(() => new IterationContextInSetUpScenario(), nameof(IterationContextInSetUpScenario.Open), "WorkerContext<String>");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepHasTwoParameters()
    {
        ShouldRejectScenario(() => new TwoParametersScenario(), nameof(TwoParametersScenario.DoWork), "no parameters");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepIsStatic()
    {
        ShouldRejectScenario(() => new StaticStepScenario(), nameof(StaticStepScenario.DoWork), "static");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenClassUsesBaseClassAndAttributes()
    {
        ShouldRejectScenario(() => new MixedStyleScenario(), nameof(MixedStyleScenario), "one of the two styles");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenScenarioUsesOtherRunDataType()
    {
        ShouldRejectScenario(() => new OtherRunDataScenario(), nameof(OtherRunDataScenario), "run data");
    }

    [Fact]
    public void ShouldCallOverrideOfAbstractAttributedStepWhenFactoryResultIsAbstractClass()
    {
        var calls = new ConcurrentQueue<string>();

        var result = RunCountedIterations<AbstractStepScenario>(
            CreateOptions(workerCount: 1),
            IterationsPerWorker,
            counter => new ImplementedStepScenario(calls, counter));

        result.WorkerFailures.ShouldBeEmpty();
        calls.Count.ShouldBe(result.Records.Count);
    }

    [Fact]
    public void ShouldRunAttributedScenarioWithRunDataOfValueType()
    {
        const int runData = 5;
        var options = new LoadTestOptions { WorkerCount = 2, Duration = TimeSpan.FromMilliseconds(100) };
        var runDataOfWorkers = new ConcurrentBag<int>();

        var result = LoadTest.Run(options, runData, () => new ValueTypeRunDataScenario(runDataOfWorkers), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
        runDataOfWorkers.ShouldBe([runData, runData]);
    }

    [Fact]
    public void ShouldRecordInterruptedIterationWhenStopCancelsAttributedExecute()
    {
        // The token is cancelled at the end of the duration. Without that, the workers wait until the stop time-out.
        var options = new LoadTestOptions
        {
            WorkerCount = 2,
            Duration = TimeSpan.FromMilliseconds(100),
            StopTimeout = TimeSpan.FromSeconds(30)
        };

        var result = LoadTest.Run(options, RunData, () => new WaitForStopScenario(), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(LoadTestStatus.Completed);
        result.Records.ShouldAllBe(r => r.Outcome == IterationOutcome.Interrupted);
        result.IterationErrors.ShouldBeEmpty();
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenBaseClassHasStaticStep()
    {
        ShouldRejectScenario(() => new DerivedOfStaticStepScenario(), nameof(StaticStepBaseScenario.Prepare), "static");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenInheritedAttributedStepIsAsyncVoid()
    {
        ShouldRejectScenario(() => new DerivedOfAsyncVoidScenario(), nameof(AsyncVoidBaseScenario.DoWork), "async void");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenExplicitInterfaceStepIsAsyncVoid()
    {
        ShouldRejectScenario(() => new ExplicitAsyncVoidScenario(), nameof(ILoadScenario<string>.Execute), "async void");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenDerivedClassHidesStepWithSecondAttributedMethod()
    {
        // The message must show the two classes, because the two methods have the same name.
        ShouldRejectScenario(() => new HidingScenario(), nameof(HiddenStepBaseScenario), nameof(HidingScenario), "more than one method");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepHasParameterByReference()
    {
        ShouldRejectScenario(() => new ByReferenceParameterScenario(), nameof(ByReferenceParameterScenario.DoWork), "ref IterationContext<String>");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepIsGenericMethod()
    {
        ShouldRejectScenario(() => new GenericStepScenario(), nameof(GenericStepScenario.DoWork), "generic");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenStepReturnsValueTask()
    {
        ShouldRejectScenario(() => new ValueTaskStepScenario(), nameof(ValueTaskStepScenario.DoWorkAsync), "Asynchronous steps");
    }

    [Fact]
    public void ShouldNotGiveAsynchronousAdviceWhenStepReturnsValue()
    {
        var exception = Should.Throw<ArgumentException>(() => LoadTest.Run(
            CreateOptions(workerCount: 1),
            RunData,
            () => new ValueStepScenario(),
            TestContext.Current.CancellationToken));

        exception.Message.ShouldContain(nameof(ValueStepScenario.DoWork));
        exception.Message.ShouldContain("void");
        exception.Message.ShouldNotContain("Asynchronous");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenInterfaceMethodHasStepAttribute()
    {
        ShouldRejectScenario(() => new InterfaceStepScenario(), nameof(IStepInterface.Open), "interface");
    }

    [Fact]
    public void ShouldThrowBeforeRunWhenMethodHasTwoStepAttributes()
    {
        ShouldRejectScenario(() => new TwoAttributesScenario(), nameof(TwoAttributesScenario.DoWork), "[BeforeIteration]", "[Execute]");
    }

    /// <summary>Checks that the run rejects the scenario class before it creates a scenario object, with a message that has the given texts.</summary>
    private static void ShouldRejectScenario<TScenario>(Func<TScenario> createScenario, params string[] expectedTextsInMessage)
        where TScenario : class
    {
        var scenarioCreated = false;

        var exception = Should.Throw<ArgumentException>(() => LoadTest.Run(
            CreateOptions(workerCount: 1),
            RunData,
            () =>
            {
                scenarioCreated = true;

                return createScenario();
            },
            TestContext.Current.CancellationToken));

        scenarioCreated.ShouldBeFalse();
        foreach (var expectedText in expectedTextsInMessage)
        {
            exception.Message.ShouldContain(expectedText);
        }
    }

    private sealed class AllStepsScenario(List<string> calls, IterationCounter counter)
    {
        [SetUpWorker]
        public void Open(WorkerContext<string> context)
        {
            calls.Add(nameof(Open));
        }

        [BeforeIteration]
        public void PrepareIteration()
        {
            calls.Add(nameof(PrepareIteration));
        }

        [Execute]
        public void DoWork(IterationContext<string> context)
        {
            calls.Add(nameof(DoWork));
        }

        [AfterIteration]
        public void CleanIteration(IterationContext<string> context)
        {
            calls.Add(nameof(CleanIteration));
            counter.IterationEnded();
        }

        [TearDownWorker]
        public void Close()
        {
            calls.Add(nameof(Close));
        }
    }

    private sealed class ExecuteOnlyScenario(IterationCounter counter)
    {
        [Execute]
        public void DoWork()
        {
            counter.IterationEnded();
        }
    }

    private sealed class ContextScenario(ConcurrentBag<(string Step, WorkerContext<string> Context)> contextsOfSteps, IterationCounter counter)
    {
        [SetUpWorker]
        public void Open(WorkerContext<string> context)
        {
            contextsOfSteps.Add((nameof(Open), context));
        }

        // An iteration step can also take the context as a WorkerContext.
        [BeforeIteration]
        public void PrepareIteration(WorkerContext<string> context)
        {
            contextsOfSteps.Add((nameof(PrepareIteration), context));
        }

        [Execute]
        public void DoWork(IterationContext<string> context)
        {
            contextsOfSteps.Add((nameof(DoWork), context));
            counter.IterationEnded();
        }

        [TearDownWorker]
        public void Close(WorkerContext<string> context)
        {
            contextsOfSteps.Add((nameof(Close), context));
        }
    }

    private abstract class BaseScenario(ConcurrentQueue<string> calls)
    {
        protected ConcurrentQueue<string> Calls { get; } = calls;

        [SetUpWorker]
        private void Open()
        {
            Calls.Enqueue("private set-up of base class");
        }

        [BeforeIteration]
        protected void PrepareIteration()
        {
            Calls.Enqueue("protected before-iteration of base class");
        }
    }

    private sealed class DerivedScenario(ConcurrentQueue<string> calls, IterationCounter counter) : BaseScenario(calls)
    {
        [Execute]
        internal void DoWork()
        {
            Calls.Enqueue("internal execute of derived class");
            counter.IterationEnded();
        }
    }

    private abstract class VirtualStepScenario(ConcurrentQueue<string> calls)
    {
        protected ConcurrentQueue<string> Calls { get; } = calls;

        [Execute]
        public virtual void DoWork()
        {
            Calls.Enqueue("base");
        }
    }

    private sealed class OverrideScenario(ConcurrentQueue<string> calls, IterationCounter counter) : VirtualStepScenario(calls)
    {
        public override void DoWork()
        {
            Calls.Enqueue("override");
            counter.IterationEnded();
        }
    }

    private sealed class ThrowingScenario(Exception exception, IterationCounter counter)
    {
        [Execute]
        public void DoWork()
        {
            counter.IterationEnded();

            throw exception;
        }
    }

    private sealed class NoExecuteScenario
    {
        [SetUpWorker]
        public void Open()
        {
        }
    }

    private sealed class PlainClass;

    private sealed class TwoExecuteScenario
    {
        [Execute]
        public void First()
        {
        }

        [Execute]
        public void Second()
        {
        }
    }

    private sealed class TaskStepScenario
    {
        [Execute]
        public Task DoWorkAsync()
        {
            return Task.CompletedTask;
        }
    }

    private sealed class AsyncVoidStepScenario
    {
        [Execute]
        public async void DoWork()
        {
            await Task.Yield();
        }
    }

    private sealed class AsyncVoidLoadScenario : LoadScenario<string>
    {
        public override async void Execute(IterationContext<string> context)
        {
            await Task.Yield();
        }
    }

    private sealed class WrongParameterScenario
    {
        [Execute]
        public void DoWork(IterationContext<int> context)
        {
        }
    }

    private sealed class IterationContextInSetUpScenario
    {
        [SetUpWorker]
        public void Open(IterationContext<string> context)
        {
        }

        [Execute]
        public void DoWork()
        {
        }
    }

    private sealed class TwoParametersScenario
    {
        [Execute]
        public void DoWork(IterationContext<string> context, int other)
        {
        }
    }

    private sealed class StaticStepScenario
    {
        [Execute]
        public static void DoWork()
        {
        }
    }

    private sealed class MixedStyleScenario : LoadScenario<string>
    {
        [Execute]
        public override void Execute(IterationContext<string> context)
        {
        }
    }

    private sealed class OtherRunDataScenario : LoadScenario<int>
    {
        public override void Execute(IterationContext<int> context)
        {
        }
    }

    private abstract class AbstractStepScenario
    {
        [Execute]
        public abstract void DoWork();
    }

    private sealed class ImplementedStepScenario(ConcurrentQueue<string> calls, IterationCounter counter) : AbstractStepScenario
    {
        public override void DoWork()
        {
            calls.Enqueue(nameof(ImplementedStepScenario));
            counter.IterationEnded();
        }
    }

    private sealed class ValueTypeRunDataScenario(ConcurrentBag<int> runDataOfWorkers)
    {
        [SetUpWorker]
        public void Open(WorkerContext<int> context)
        {
            runDataOfWorkers.Add(context.RunData);
        }

        [Execute]
        public void DoWork(IterationContext<int> context)
        {
            Thread.Sleep(1);
        }
    }

    private sealed class WaitForStopScenario
    {
        [Execute]
        public void DoWork(IterationContext<string> context)
        {
            context.StopToken.WaitHandle.WaitOne();
            context.StopToken.ThrowIfCancellationRequested();
        }
    }

    private abstract class StaticStepBaseScenario
    {
        [BeforeIteration]
        public static void Prepare()
        {
        }
    }

    private sealed class DerivedOfStaticStepScenario : StaticStepBaseScenario
    {
        [Execute]
        public void DoWork()
        {
        }
    }

    private abstract class AsyncVoidBaseScenario
    {
        [Execute]
        public async void DoWork()
        {
            await Task.Yield();
        }
    }

    private sealed class DerivedOfAsyncVoidScenario : AsyncVoidBaseScenario;

    private sealed class ExplicitAsyncVoidScenario : ILoadScenario<string>
    {
        void ILoadScenario<string>.SetUpWorker(WorkerContext<string> context)
        {
        }

        void ILoadScenario<string>.BeforeIteration(IterationContext<string> context)
        {
        }

        async void ILoadScenario<string>.Execute(IterationContext<string> context)
        {
            await Task.Yield();
        }

        void ILoadScenario<string>.AfterIteration(IterationContext<string> context)
        {
        }

        void ILoadScenario<string>.TearDownWorker(WorkerContext<string> context)
        {
        }
    }

    private abstract class HiddenStepBaseScenario
    {
        [Execute]
        public void DoWork()
        {
        }
    }

    private sealed class HidingScenario : HiddenStepBaseScenario
    {
        [Execute]
        public new void DoWork()
        {
        }
    }

    private sealed class ByReferenceParameterScenario
    {
        [Execute]
        public void DoWork(ref IterationContext<string> context)
        {
        }
    }

    private sealed class GenericStepScenario
    {
        [Execute]
        public void DoWork<T>()
        {
        }
    }

    private sealed class ValueTaskStepScenario
    {
        [Execute]
        public ValueTask DoWorkAsync()
        {
            return ValueTask.CompletedTask;
        }
    }

    private sealed class ValueStepScenario
    {
        [Execute]
        public int DoWork()
        {
            return 0;
        }
    }

    private interface IStepInterface
    {
        [SetUpWorker]
        void Open();
    }

    private sealed class InterfaceStepScenario : IStepInterface
    {
        public void Open()
        {
        }

        [Execute]
        public void DoWork()
        {
        }
    }

    private sealed class TwoAttributesScenario
    {
        [BeforeIteration]
        [Execute]
        public void DoWork()
        {
        }
    }
}
