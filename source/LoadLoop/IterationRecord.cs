namespace LoadLoop;

/// <summary>
/// The measurement of one iteration.
/// You can put together the records of different runs that started at the same moment.
/// Then give them to <see cref="LoadTestSummary.FromRecords"/>.
/// <see cref="WorkerId"/> and <see cref="IterationId"/> are unique only in one run.
/// Before you put records of different runs together, give a different <see cref="WorkerId"/> to each worker.
/// The summary uses <see cref="WorkerId"/> to calculate the rate of each worker.
/// </summary>
public readonly record struct IterationRecord
{
    /// <summary>The number of the worker that did the iteration. It starts at zero.</summary>
    public required int WorkerId { get; init; }

    /// <summary>The number of the iteration. It is unique in the run.</summary>
    public required long IterationId { get; init; }

    /// <summary>The time from the start of the measurement to the start of the measured step.</summary>
    public required TimeSpan StartOffset { get; init; }

    /// <summary>The time that the measured step used. Zero if the measured step did not start.</summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>The outcome of the iteration.</summary>
    public required IterationOutcome Outcome { get; init; }

    /// <summary>The time from the start of the measurement to the end of the measured step.</summary>
    public TimeSpan EndOffset => StartOffset + Duration;
}
