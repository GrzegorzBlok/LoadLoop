namespace LoadLoop;

/// <summary>An exception that a worker threw outside its iterations.</summary>
public sealed record WorkerFailure
{
    /// <summary>The number of the worker. It starts at zero.</summary>
    public required int WorkerId { get; init; }

    /// <summary>The stage in which the exception occurred.</summary>
    public required WorkerStage Stage { get; init; }

    /// <summary>The exception.</summary>
    public required Exception Exception { get; init; }
}

/// <summary>The stages of a worker outside its iterations.</summary>
public enum WorkerStage
{
    /// <summary>The creation of the scenario and <see cref="ILoadScenario{TRunData}.SetUpWorker"/>.</summary>
    SetUp,

    /// <summary><see cref="ILoadScenario{TRunData}.TearDownWorker"/>.</summary>
    TearDown
}
