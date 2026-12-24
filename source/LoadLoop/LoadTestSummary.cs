namespace LoadLoop;

/// <summary>
/// The statistics of a set of iteration records. The duration statistics use only the successful iterations.
/// A failed iteration usually stops early. Thus failed iterations make the durations too short.
/// </summary>
public sealed class LoadTestSummary
{
    private readonly long[] _sortedSuccessfulDurationTicks;

    private LoadTestSummary(
        TimeSpan measurementDuration,
        long failedIterationCount,
        long interruptedIterationCount,
        double successfulIterationsPerSecond,
        double iterationsPerSecond,
        long[] sortedSuccessfulDurationTicks)
    {
        _sortedSuccessfulDurationTicks = sortedSuccessfulDurationTicks;

        MeasurementDuration = measurementDuration;
        SuccessfulIterationsPerSecond = successfulIterationsPerSecond;
        IterationsPerSecond = iterationsPerSecond;
        FailedIterationCount = failedIterationCount;
        InterruptedIterationCount = interruptedIterationCount;
    }

    /// <summary>
    /// The length of the measurement. It starts at the common start of the workers. It stops when the run stops the workers.
    /// It is equal to <see cref="LoadTestOptions.Duration"/>, unless the caller cancelled the run or the run did not measure.
    /// </summary>
    public TimeSpan MeasurementDuration { get; }

    /// <summary>The number of recorded iterations with all outcomes.</summary>
    public long IterationCount => SuccessfulIterationCount + FailedIterationCount + InterruptedIterationCount;

    /// <summary>The number of iterations with the outcome <see cref="IterationOutcome.Succeeded"/>.</summary>
    public long SuccessfulIterationCount => _sortedSuccessfulDurationTicks.Length;

    /// <summary>The number of iterations with the outcome <see cref="IterationOutcome.Failed"/>.</summary>
    public long FailedIterationCount { get; }

    /// <summary>
    /// The number of iterations with the outcome <see cref="IterationOutcome.Interrupted"/>.
    /// The maximum is one for each worker of a run.
    /// A run without problems that has long calls also has such iterations. Thus this count alone does not show a problem.
    /// </summary>
    public long InterruptedIterationCount { get; }

    /// <summary>
    /// The number of successful iterations per second. It is the sum of the rates of the workers.
    /// The rate of a worker is its number of successful iterations divided by its time in seconds.
    /// The time of a worker starts at the start of the measurement and stops at the end of its last iteration.
    /// But the time of a worker is not less than <see cref="MeasurementDuration"/>.
    /// Thus an iteration that is in progress at the stop counts, and its worker gets the time that this iteration uses.
    /// All steps use time of the measurement. Thus slow steps before and after the measured step decrease this value.
    /// </summary>
    public double SuccessfulIterationsPerSecond { get; }

    /// <summary>
    /// The number of successful and failed iterations per second.
    /// The calculation is the same as for <see cref="SuccessfulIterationsPerSecond"/>.
    /// Interrupted iterations do not count, because the stop cancelled them before they completed.
    /// </summary>
    public double IterationsPerSecond { get; }

    /// <summary>The arithmetic mean of the durations of the successful iterations. Zero if there are no successful iterations.</summary>
    public TimeSpan MeanDuration => _sortedSuccessfulDurationTicks.Length != 0
        ? TimeSpan.FromTicks(_sortedSuccessfulDurationTicks.Sum() / _sortedSuccessfulDurationTicks.Length)
        : TimeSpan.Zero;

    /// <summary>The shortest duration of a successful iteration. Zero if there are no successful iterations.</summary>
    public TimeSpan MinDuration => _sortedSuccessfulDurationTicks.Length != 0
        ? TimeSpan.FromTicks(_sortedSuccessfulDurationTicks[0])
        : TimeSpan.Zero;

    /// <summary>The longest duration of a successful iteration. Zero if there are no successful iterations.</summary>
    public TimeSpan MaxDuration => _sortedSuccessfulDurationTicks.Length != 0
        ? TimeSpan.FromTicks(_sortedSuccessfulDurationTicks[^1])
        : TimeSpan.Zero;

    /// <summary>
    /// Calculates the statistics of the given records. All records must measure their offsets from the same moment.
    /// </summary>
    /// <param name="records">
    /// The records of one run, or of different runs that started at the same moment.
    /// Each worker must have a different <see cref="IterationRecord.WorkerId"/>, because the rates use the records of each worker.
    /// </param>
    /// <param name="measurementDuration">The length of the measurement that made the records. Zero or more.</param>
    public static LoadTestSummary FromRecords(IEnumerable<IterationRecord> records, TimeSpan measurementDuration)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentOutOfRangeException.ThrowIfLessThan(measurementDuration, TimeSpan.Zero);

        long failedIterationCount = 0;
        long interruptedIterationCount = 0;
        List<long> successfulDurationTicks = [];
        Dictionary<int, WorkerTotals> totalsByWorker = [];

        foreach (var record in records)
        {
            if (!totalsByWorker.TryGetValue(record.WorkerId, out var totals))
            {
                totals = new WorkerTotals();
                totalsByWorker.Add(record.WorkerId, totals);
            }

            if (record.EndOffset > totals.LastIterationEnd)
            {
                totals.LastIterationEnd = record.EndOffset;
            }

            switch (record.Outcome)
            {
                case IterationOutcome.Succeeded:
                    successfulDurationTicks.Add(record.Duration.Ticks);
                    totals.SuccessfulIterationCount++;
                    break;
                case IterationOutcome.Failed:
                    failedIterationCount++;
                    totals.FailedIterationCount++;
                    break;
                case IterationOutcome.Interrupted:
                    interruptedIterationCount++;
                    break;
                default:
                    throw new ArgumentException($"A record has the unknown outcome {record.Outcome}.", nameof(records));
            }
        }

        double successfulIterationsPerSecond = 0;
        double iterationsPerSecond = 0;

        foreach (var totals in totalsByWorker.Values)
        {
            // The time of a worker is not less than the measurement. A worker that stops early was in the test for the full measurement.
            // This also applies to a worker with an iteration that did not complete, because that iteration has no record.
            var workerSeconds = Math.Max(measurementDuration.TotalSeconds, totals.LastIterationEnd.TotalSeconds);
            if (workerSeconds <= 0)
            {
                continue;
            }

            successfulIterationsPerSecond += totals.SuccessfulIterationCount / workerSeconds;
            iterationsPerSecond += (totals.SuccessfulIterationCount + totals.FailedIterationCount) / workerSeconds;
        }

        var sortedSuccessfulDurationTicks = successfulDurationTicks.ToArray();
        Array.Sort(sortedSuccessfulDurationTicks);

        return new LoadTestSummary(
            measurementDuration,
            failedIterationCount,
            interruptedIterationCount,
            successfulIterationsPerSecond,
            iterationsPerSecond,
            sortedSuccessfulDurationTicks);
    }

    private sealed class WorkerTotals
    {
        public long SuccessfulIterationCount { get; set; }

        public long FailedIterationCount { get; set; }

        public TimeSpan LastIterationEnd { get; set; }
    }

    /// <summary>
    /// Returns a duration. The given percentage of the successful iterations had this duration or a shorter duration.
    /// The calculation uses the nearest-rank method. Thus the result is always a measured duration.
    /// Zero if there are no successful iterations.
    /// </summary>
    /// <param name="percentile">More than 0 and not more than 100. For example 95.</param>
    public TimeSpan Percentile(double percentile)
    {
        // This form of the comparison also rejects NaN.
        if (!(percentile > 0 && percentile <= 100))
        {
            throw new ArgumentOutOfRangeException(nameof(percentile), percentile, "The percentile must be more than 0 and not more than 100.");
        }

        var count = _sortedSuccessfulDurationTicks.Length;
        if (count == 0)
        {
            return TimeSpan.Zero;
        }

        // Nearest rank: https://en.wikipedia.org/wiki/Percentile#The_nearest-rank_method
        // Binary floating point gives 161.00000000000003 for 64.4 * 250 / 100. A simple round-up gives rank 162.
        // Thus, if only the rounding error makes the product different from a whole number, the rank is that whole number.
        var exactRank = percentile * count / 100;
        var nearestWholeRank = Math.Round(exactRank);
        var rank = Math.Abs(exactRank - nearestWholeRank) <= RankRoundingTolerance * exactRank
            ? nearestWholeRank
            : Math.Ceiling(exactRank);

        return TimeSpan.FromTicks(_sortedSuccessfulDurationTicks[Math.Clamp((int)rank, 1, count) - 1]);
    }

    // The tolerance is relative. The rounding error of the product above is approximately 4e-16 at most.
    // Thus this value is much larger than the error. It is also small enough to keep a real fraction of a rank.
    // With a larger value, the 46.946th percentile of 65537 records gets the incorrect rank.
    private const double RankRoundingTolerance = 1e-14;
}
