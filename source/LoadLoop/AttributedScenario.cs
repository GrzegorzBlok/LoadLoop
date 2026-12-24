namespace LoadLoop;

/// <summary>Calls the methods of a scenario class that has step attributes. A step without a method does nothing.</summary>
internal sealed class AttributedScenario<TRunData>(
    Action<WorkerContext<TRunData>>? setUpWorker,
    Action<IterationContext<TRunData>>? beforeIteration,
    Action<IterationContext<TRunData>> execute,
    Action<IterationContext<TRunData>>? afterIteration,
    Action<WorkerContext<TRunData>>? tearDownWorker)
    : ILoadScenario<TRunData>
{
    public void SetUpWorker(WorkerContext<TRunData> context)
    {
        setUpWorker?.Invoke(context);
    }

    public void BeforeIteration(IterationContext<TRunData> context)
    {
        beforeIteration?.Invoke(context);
    }

    public void Execute(IterationContext<TRunData> context)
    {
        execute(context);
    }

    public void AfterIteration(IterationContext<TRunData> context)
    {
        afterIteration?.Invoke(context);
    }

    public void TearDownWorker(WorkerContext<TRunData> context)
    {
        tearDownWorker?.Invoke(context);
    }
}
