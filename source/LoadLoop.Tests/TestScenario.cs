namespace LoadLoop.Tests;

/// <summary>A scenario for which the test sets the steps. A step that the test does not set does nothing.</summary>
internal sealed class TestScenario : ILoadScenario<string>
{
    public Action<WorkerContext<string>>? OnSetUpWorker { get; init; }

    public Action<IterationContext<string>>? OnBeforeIteration { get; init; }

    /// <summary>The default step sleeps. Thus a short run does not record millions of iterations.</summary>
    public Action<IterationContext<string>> OnExecute { get; init; } = _ => Thread.Sleep(1);

    public Action<IterationContext<string>>? OnAfterIteration { get; init; }

    public Action<WorkerContext<string>>? OnTearDownWorker { get; init; }

    public void SetUpWorker(WorkerContext<string> context)
    {
        OnSetUpWorker?.Invoke(context);
    }

    public void BeforeIteration(IterationContext<string> context)
    {
        OnBeforeIteration?.Invoke(context);
    }

    public void Execute(IterationContext<string> context)
    {
        OnExecute(context);
    }

    public void AfterIteration(IterationContext<string> context)
    {
        OnAfterIteration?.Invoke(context);
    }

    public void TearDownWorker(WorkerContext<string> context)
    {
        OnTearDownWorker?.Invoke(context);
    }
}
