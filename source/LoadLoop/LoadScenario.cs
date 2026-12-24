namespace LoadLoop;

/// <summary>
/// The base class for scenarios. Only <see cref="Execute"/> is mandatory.
/// The other steps do nothing unless you override them.
/// Each worker has its own instance. Thus only one thread uses an instance.
/// All steps are synchronous. Do not override a step as <c>async void</c>.
/// Refer to <see cref="ILoadScenario{TRunData}"/>.
/// </summary>
/// <typeparam name="TRunData">The type of the data that all workers of a run share.</typeparam>
public abstract class LoadScenario<TRunData> : ILoadScenario<TRunData>
{
    /// <inheritdoc />
    public virtual void SetUpWorker(WorkerContext<TRunData> context)
    {
    }

    /// <inheritdoc />
    public virtual void BeforeIteration(IterationContext<TRunData> context)
    {
    }

    /// <inheritdoc />
    public abstract void Execute(IterationContext<TRunData> context);

    /// <inheritdoc />
    public virtual void AfterIteration(IterationContext<TRunData> context)
    {
    }

    /// <inheritdoc />
    public virtual void TearDownWorker(WorkerContext<TRunData> context)
    {
    }
}
