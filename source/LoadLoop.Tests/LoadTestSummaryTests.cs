using Shouldly;
using Xunit;

namespace LoadLoop.Tests;

public class LoadTestSummaryTests
{
    private static readonly TimeSpan MeasurementDuration = TimeSpan.FromSeconds(2);

    [Fact]
    public void ShouldReturnIterationCountsByOutcome()
    {
        IterationRecord[] records =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 10),
            CreateRecord(startMilliseconds: 10, durationMilliseconds: 10, IterationOutcome.Failed),
            CreateRecord(startMilliseconds: 20, durationMilliseconds: 10),
            CreateRecord(startMilliseconds: 30, durationMilliseconds: 10, IterationOutcome.Interrupted),
            CreateRecord(startMilliseconds: 40, durationMilliseconds: 10, IterationOutcome.Failed),
            CreateRecord(startMilliseconds: 50, durationMilliseconds: 10)
        ];

        var sut = LoadTestSummary.FromRecords(records, MeasurementDuration);

        sut.IterationCount.ShouldBe(records.Length);
        sut.SuccessfulIterationCount.ShouldBe(records.Count(r => r.Outcome == IterationOutcome.Succeeded));
        sut.FailedIterationCount.ShouldBe(records.Count(r => r.Outcome == IterationOutcome.Failed));
        sut.InterruptedIterationCount.ShouldBe(records.Count(r => r.Outcome == IterationOutcome.Interrupted));
        sut.MeasurementDuration.ShouldBe(MeasurementDuration);
    }

    [Fact]
    public void ShouldReturnIterationsPerSecondWithAndWithoutFailedIterations()
    {
        // The last iteration stops at the end of the measurement.
        IterationRecord[] records =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 500),
            CreateRecord(startMilliseconds: 500, durationMilliseconds: 500, IterationOutcome.Failed),
            CreateRecord(startMilliseconds: 1000, durationMilliseconds: 500),
            CreateRecord(startMilliseconds: 1500, durationMilliseconds: 500)
        ];

        var sut = LoadTestSummary.FromRecords(records, MeasurementDuration);

        var successfulCount = records.Count(r => r.Outcome == IterationOutcome.Succeeded);
        sut.SuccessfulIterationsPerSecond.ShouldBe(successfulCount / MeasurementDuration.TotalSeconds);
        sut.IterationsPerSecond.ShouldBe(records.Length / MeasurementDuration.TotalSeconds);
    }

    [Fact]
    public void ShouldNotCountInterruptedIterationInIterationsPerSecond()
    {
        IterationRecord[] completedRecords =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 500),
            CreateRecord(startMilliseconds: 500, durationMilliseconds: 500, IterationOutcome.Failed),
            CreateRecord(startMilliseconds: 1000, durationMilliseconds: 500)
        ];
        var interruptedRecord = CreateRecord(startMilliseconds: 1500, durationMilliseconds: 500, IterationOutcome.Interrupted);

        var sut = LoadTestSummary.FromRecords([.. completedRecords, interruptedRecord], MeasurementDuration);

        sut.IterationsPerSecond.ShouldBe(completedRecords.Length / MeasurementDuration.TotalSeconds);
        sut.IterationCount.ShouldBe(completedRecords.Length + 1);
    }

    [Fact]
    public void ShouldCountIterationThatCompletedAfterMeasurementAndUseItsEndAsTimeOfWorker()
    {
        // The last iteration started in the measurement and completed 1 s after it.
        var lateRecord = CreateRecord(startMilliseconds: 1800, durationMilliseconds: 1200);
        IterationRecord[] records =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 900),
            CreateRecord(startMilliseconds: 900, durationMilliseconds: 900),
            lateRecord
        ];

        var sut = LoadTestSummary.FromRecords(records, MeasurementDuration);

        lateRecord.EndOffset.ShouldBeGreaterThan(MeasurementDuration);
        sut.SuccessfulIterationsPerSecond.ShouldBe(records.Length / lateRecord.EndOffset.TotalSeconds);
        sut.MaxDuration.ShouldBe(lateRecord.Duration);
    }

    [Fact]
    public void ShouldUseMeasurementDurationAsTimeOfWorkerWhenStopInterruptedItsLastIteration()
    {
        // The calls returned only during the first 100 ms. After that time the worker waited until the stop.
        IterationRecord[] records =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 50),
            CreateRecord(startMilliseconds: 50, durationMilliseconds: 50),
            CreateRecord(startMilliseconds: 100, durationMilliseconds: 1900, IterationOutcome.Interrupted)
        ];

        var sut = LoadTestSummary.FromRecords(records, MeasurementDuration);

        sut.SuccessfulIterationsPerSecond.ShouldBe(2 / MeasurementDuration.TotalSeconds);
        sut.InterruptedIterationCount.ShouldBe(1);
    }

    [Fact]
    public void ShouldUseMeasurementDurationAsTimeOfWorkerWhenItsLastIterationHasNoRecord()
    {
        // The worker did not complete its third iteration. Thus that iteration has no record.
        IterationRecord[] records =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 50),
            CreateRecord(startMilliseconds: 50, durationMilliseconds: 50)
        ];

        var sut = LoadTestSummary.FromRecords(records, MeasurementDuration);

        sut.SuccessfulIterationsPerSecond.ShouldBe(records.Length / MeasurementDuration.TotalSeconds);
    }

    [Fact]
    public void ShouldReturnSumOfWorkerRatesWhenOneWorkerHasSlowLastIteration()
    {
        IterationRecord[] recordsOfFirstWorker =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 500),
            CreateRecord(startMilliseconds: 500, durationMilliseconds: 500),
            CreateRecord(startMilliseconds: 1000, durationMilliseconds: 500),
            CreateRecord(startMilliseconds: 1500, durationMilliseconds: 500)
        ];
        var slowRecord = CreateRecord(startMilliseconds: 1000, durationMilliseconds: 3000, workerId: 1);
        IterationRecord[] recordsOfSecondWorker =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 500, workerId: 1),
            CreateRecord(startMilliseconds: 500, durationMilliseconds: 500, workerId: 1),
            slowRecord
        ];

        var sut = LoadTestSummary.FromRecords([.. recordsOfFirstWorker, .. recordsOfSecondWorker], MeasurementDuration);

        // The slow iteration decreases only the rate of its worker.
        var rateOfFirstWorker = recordsOfFirstWorker.Length / MeasurementDuration.TotalSeconds;
        var rateOfSecondWorker = recordsOfSecondWorker.Length / slowRecord.EndOffset.TotalSeconds;
        sut.SuccessfulIterationsPerSecond.ShouldBe(rateOfFirstWorker + rateOfSecondWorker);
    }

    [Fact]
    public void ShouldReturnSummaryOfRecordsFromTwoRunsWithDifferentWorkerNumbers()
    {
        IterationRecord[] recordsOfFirstRun =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 1000),
            CreateRecord(startMilliseconds: 1000, durationMilliseconds: 1000)
        ];
        IterationRecord[] recordsOfSecondRun =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 500, workerId: 1),
            CreateRecord(startMilliseconds: 500, durationMilliseconds: 500, IterationOutcome.Failed, workerId: 1),
            CreateRecord(startMilliseconds: 1000, durationMilliseconds: 500, workerId: 1)
        ];

        var sut = LoadTestSummary.FromRecords([.. recordsOfFirstRun, .. recordsOfSecondRun], MeasurementDuration);

        var first = LoadTestSummary.FromRecords(recordsOfFirstRun, MeasurementDuration);
        var second = LoadTestSummary.FromRecords(recordsOfSecondRun, MeasurementDuration);
        sut.IterationCount.ShouldBe(first.IterationCount + second.IterationCount);
        sut.FailedIterationCount.ShouldBe(first.FailedIterationCount + second.FailedIterationCount);
        sut.SuccessfulIterationsPerSecond.ShouldBe(first.SuccessfulIterationsPerSecond + second.SuccessfulIterationsPerSecond);
        sut.IterationsPerSecond.ShouldBe(first.IterationsPerSecond + second.IterationsPerSecond);
        sut.MinDuration.ShouldBe(second.MinDuration);
        sut.MaxDuration.ShouldBe(first.MaxDuration);
    }

    [Fact]
    public void ShouldReturnDurationStatisticsOfSuccessfulIterationsOnly()
    {
        IterationRecord[] successfulRecords =
        [
            CreateRecord(startMilliseconds: 0, durationMilliseconds: 30),
            CreateRecord(startMilliseconds: 30, durationMilliseconds: 10),
            CreateRecord(startMilliseconds: 40, durationMilliseconds: 20)
        ];
        IterationRecord[] otherRecords =
        [
            CreateRecord(startMilliseconds: 60, durationMilliseconds: 1, IterationOutcome.Failed),
            CreateRecord(startMilliseconds: 61, durationMilliseconds: 900, IterationOutcome.Failed),
            CreateRecord(startMilliseconds: 961, durationMilliseconds: 1000, IterationOutcome.Interrupted)
        ];

        var sut = LoadTestSummary.FromRecords([.. successfulRecords, .. otherRecords], MeasurementDuration);

        sut.MinDuration.ShouldBe(successfulRecords.Min(r => r.Duration));
        sut.MaxDuration.ShouldBe(successfulRecords.Max(r => r.Duration));
        sut.MeanDuration.ShouldBe(TimeSpan.FromTicks((long)successfulRecords.Average(r => r.Duration.Ticks)));
    }

    [Theory]
    [InlineData(100, 1, 1)]
    [InlineData(100, 50, 50)]
    [InlineData(100, 80, 80)]
    [InlineData(100, 94.5, 95)]
    [InlineData(100, 99, 99)]
    [InlineData(100, 100, 100)]
    // 64.4 * 250 / 100 is 161.00000000000003 in binary floating point.
    [InlineData(250, 64.4, 161)]
    [InlineData(1000, 99.9, 999)]
    [InlineData(1000, 99.91, 1000)]
    [InlineData(3, 0.001, 1)]
    // 46.946 * 65537 / 100 is 30767.00002. This is a real fraction that is near a whole number.
    [InlineData(65537, 46.946, 30768)]
    public void ShouldReturnPercentileByNearestRank(int recordCount, double percentile, int expectedMilliseconds)
    {
        // The durations are 1 ms to recordCount ms. They are not in sorted sequence.
        var records = Enumerable.Range(1, recordCount)
            .Reverse()
            .Select(milliseconds => CreateRecord(startMilliseconds: 0, durationMilliseconds: milliseconds));

        var sut = LoadTestSummary.FromRecords(records, MeasurementDuration);

        sut.Percentile(percentile).ShouldBe(TimeSpan.FromMilliseconds(expectedMilliseconds));
    }

    [Fact]
    public void ShouldReturnTheOnlyDurationForEveryPercentileWhenOneIterationSucceeded()
    {
        var record = CreateRecord(startMilliseconds: 0, durationMilliseconds: 42);

        var sut = LoadTestSummary.FromRecords([record], MeasurementDuration);

        sut.Percentile(1).ShouldBe(record.Duration);
        sut.Percentile(99).ShouldBe(record.Duration);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100.1)]
    [InlineData(double.NaN)]
    public void ShouldThrowWhenPercentileIsOutOfRange(double percentile)
    {
        var sut = LoadTestSummary.FromRecords([CreateRecord(startMilliseconds: 0, durationMilliseconds: 1)], MeasurementDuration);

        Should.Throw<ArgumentOutOfRangeException>(() => sut.Percentile(percentile));
    }

    [Fact]
    public void ShouldThrowWhenMeasurementDurationIsNegative()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => LoadTestSummary.FromRecords([], TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public void ShouldReturnZerosWhenThereAreNoRecords()
    {
        var sut = LoadTestSummary.FromRecords([], MeasurementDuration);

        sut.IterationCount.ShouldBe(0);
        sut.SuccessfulIterationCount.ShouldBe(0);
        sut.FailedIterationCount.ShouldBe(0);
        sut.InterruptedIterationCount.ShouldBe(0);
        sut.SuccessfulIterationsPerSecond.ShouldBe(0);
        sut.IterationsPerSecond.ShouldBe(0);
        sut.MeanDuration.ShouldBe(TimeSpan.Zero);
        sut.MinDuration.ShouldBe(TimeSpan.Zero);
        sut.MaxDuration.ShouldBe(TimeSpan.Zero);
        sut.Percentile(50).ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public void ShouldReturnZeroIterationsPerSecondWhenMeasurementDurationIsZero()
    {
        var sut = LoadTestSummary.FromRecords([CreateRecord(startMilliseconds: 0, durationMilliseconds: 0)], TimeSpan.Zero);

        sut.SuccessfulIterationsPerSecond.ShouldBe(0);
    }

    [Fact]
    public void ShouldReturnZeroDurationStatisticsWhenAllIterationsFailed()
    {
        var record = CreateRecord(startMilliseconds: 0, durationMilliseconds: 10, IterationOutcome.Failed);

        var sut = LoadTestSummary.FromRecords([record], MeasurementDuration);

        sut.FailedIterationCount.ShouldBe(1);
        sut.SuccessfulIterationsPerSecond.ShouldBe(0);
        sut.MeanDuration.ShouldBe(TimeSpan.Zero);
        sut.MaxDuration.ShouldBe(TimeSpan.Zero);
        sut.Percentile(50).ShouldBe(TimeSpan.Zero);
    }

    private static IterationRecord CreateRecord(
        int startMilliseconds,
        int durationMilliseconds,
        IterationOutcome outcome = IterationOutcome.Succeeded,
        int workerId = 0)
    {
        return new IterationRecord
        {
            WorkerId = workerId,
            IterationId = 0,
            StartOffset = TimeSpan.FromMilliseconds(startMilliseconds),
            Duration = TimeSpan.FromMilliseconds(durationMilliseconds),
            Outcome = outcome
        };
    }
}
