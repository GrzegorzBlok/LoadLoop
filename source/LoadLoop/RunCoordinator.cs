using System.Diagnostics;

namespace LoadLoop;

/// <summary>The state that the workers of one run share: the common start, the stop signal and the counters of the run.</summary>
internal sealed class RunCoordinator
{
    // The source is not disposed. Scenarios and unfinished workers can continue to hold the token.
    // A source without a timer has no resources to release.
    private readonly CancellationTokenSource _stopSource = new();
    private readonly CountdownEvent _workersReady;
    private readonly ManualResetEventSlim _release = new(false);
    private readonly TimeSpan _duration;
    private readonly int _maxErrorDetails;

    private long _lastIterationId = -1;
    private int _errorDetailCount;
    private long _startTimestamp;
    private volatile bool _measure;

    public RunCoordinator(LoadTestOptions options)
    {
        _workersReady = new CountdownEvent(options.WorkerCount);
        _duration = options.Duration;
        _maxErrorDetails = options.MaxErrorDetails;

        StopToken = _stopSource.Token;
    }

    public CancellationToken StopToken { get; }

    /// <summary>False if the run stops without a measurement, for example after a set-up failure.</summary>
    public bool Measure => _measure;

    public bool ShouldStartIteration => !StopToken.IsCancellationRequested && ElapsedSinceStart < _duration;

    public TimeSpan ElapsedSinceStart => Stopwatch.GetElapsedTime(_startTimestamp);

    /// <summary>
    /// Cancels <see cref="StopToken"/>. The callbacks that scenarios registered on the token run on a thread-pool thread.
    /// Thus a callback that blocks or throws cannot block or break the thread that requests the stop.
    /// </summary>
    public void RequestStop()
    {
        _stopSource.CancelAsync().ContinueWith(
            static cancellation => _ = cancellation.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>True if the exception is the cancellation of a call and the stop of the run caused that cancellation.</summary>
    public bool IsStopInterruption(Exception exception)
    {
        return StopToken.IsCancellationRequested && IsCancellation(exception);
    }

    public long NextIterationId()
    {
        return Interlocked.Increment(ref _lastIterationId);
    }

    public bool TryReserveErrorDetail()
    {
        return Interlocked.Increment(ref _errorDetailCount) <= _maxErrorDetails;
    }

    public TimeSpan OffsetFromStart(long timestamp)
    {
        return Stopwatch.GetElapsedTime(_startTimestamp, timestamp);
    }

    public void SignalWorkerReady()
    {
        _workersReady.Signal();
    }

    public void WaitForRelease()
    {
        _release.Wait();
    }

    /// <summary>
    /// Waits until each worker completes the set-up and the warm-up. A stop request also stops the wait.
    /// The caller can request the stop. A worker with a failed set-up also requests it.
    /// Without this, a worker that ignores the stop token keeps the run in the wait for the full time-out,
    /// although a different worker failed.
    /// </summary>
    public WorkersReadiness WaitUntilWorkersAreReady(TimeSpan timeout)
    {
        try
        {
            return _workersReady.Wait(timeout, StopToken)
                ? WorkersReadiness.Ready
                : WorkersReadiness.TimedOut;
        }
        catch (OperationCanceledException)
        {
            return WorkersReadiness.Stopped;
        }
    }

    public void ReleaseWorkers(bool measure)
    {
        _startTimestamp = Stopwatch.GetTimestamp();
        _measure = measure;

        // Set() is a full memory barrier. Thus the released workers see the two fields above.
        _release.Set();
    }

    /// <summary>Call this method only after all worker threads stop. A worker that continues to do the set-up uses the wait objects later.</summary>
    public void DisposeWaitObjects()
    {
        _workersReady.Dispose();
        _release.Dispose();
    }

    private static bool IsCancellation(Exception exception)
    {
        return exception switch
        {
            // HttpClient reports its own time-out as a TaskCanceledException with an inner TimeoutException.
            // That is a failure of the call. It is not a cancellation by the stop. Refer to:
            // https://learn.microsoft.com/dotnet/api/system.net.http.httpclient.timeout#remarks
            OperationCanceledException => exception.InnerException is not TimeoutException,

            // Code that waits for a task with Wait() or Result gets the cancellation in an AggregateException.
            AggregateException aggregate => aggregate.Flatten().InnerExceptions is { Count: > 0 } innerExceptions
                                            && innerExceptions.All(IsCancellation),
            _ => false
        };
    }
}

internal enum WorkersReadiness
{
    Ready,
    TimedOut,
    Stopped
}
