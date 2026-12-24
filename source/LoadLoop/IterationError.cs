namespace LoadLoop;

/// <summary>The exception of a failed iteration.</summary>
public sealed record IterationError
{
    /// <summary>The number of the worker that did the iteration. It starts at zero.</summary>
    public required int WorkerId { get; init; }

    /// <summary>The number of the iteration. The <see cref="IterationRecord"/> of the iteration has the same number.</summary>
    public required long IterationId { get; init; }

    /// <summary>The first exception that a step of the iteration threw.</summary>
    public required Exception Exception { get; init; }
}
