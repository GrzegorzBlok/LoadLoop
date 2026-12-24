# LoadLoop

LoadLoop is a small load test engine for .NET. A fixed number of workers do your C# scenario again and again for a fixed time. LoadLoop measures each iteration.

- A scenario is a C# class. Thus it can use your own API clients.
- The duration of an iteration is only the time of the `Execute` step.
- All workers start the measurement at the same moment. This moment is after each worker completes the set-up and the warm-up.
- The result contains one record for each iteration. It also contains a summary with throughput and duration statistics.
- LoadLoop has no dependencies.

## Install [![NuGet](https://img.shields.io/nuget/v/LoadLoop.svg?style=flat)](https://www.nuget.org/packages/LoadLoop/)
Add to a project via NuGet:
1. Right click on a project and click 'Manage NuGet Packages'.
2. Search for 'LoadLoop' and click 'Install'.

Supported target frameworks: .NET 10.0 / 11.0.

## Example

```csharp
using LoadLoop;

public sealed record ShopData(Uri BaseAddress, string ProductId);

public sealed class GetProductScenario : LoadScenario<ShopData>
{
    private HttpClient? _client;

    public override void SetUpWorker(WorkerContext<ShopData> context)
    {
        _client = new HttpClient { BaseAddress = context.RunData.BaseAddress };
    }

    public override void Execute(IterationContext<ShopData> context)
    {
        using var response = _client!
            .GetAsync($"products/{context.RunData.ProductId}", context.StopToken)
            .GetAwaiter()
            .GetResult();

        response.EnsureSuccessStatusCode();
    }

    public override void TearDownWorker(WorkerContext<ShopData> context)
    {
        _client?.Dispose();
    }
}
```

```csharp
var options = new LoadTestOptions
{
    WorkerCount = 4,
    Duration = TimeSpan.FromMinutes(4),
    WarmUpIterationsPerWorker = 5
};
var runData = new ShopData(new Uri("https://localhost:5001/"), "42");

LoadTestResult result = LoadTest.Run(options, runData, () => new GetProductScenario());

Console.WriteLine($"Status:       {result.Status}");
Console.WriteLine($"Iterations:   {result.Summary.IterationCount} ({result.Summary.FailedIterationCount} failed)");
Console.WriteLine($"Per second:   {result.Summary.SuccessfulIterationsPerSecond:F1}");
Console.WriteLine($"Mean:         {result.Summary.MeanDuration.TotalMilliseconds:F1} ms");
Console.WriteLine($"95th:         {result.Summary.Percentile(95).TotalMilliseconds:F1} ms");
```

## Lifecycle

Each worker is one dedicated thread with its own scenario instance. Only one thread uses a scenario instance.

| Step | Time of the step | Included in the iteration duration |
|---|---|---|
| Scenario factory, `SetUpWorker` | One time for each worker, before the measurement | No |
| Warm-up iterations | `WarmUpIterationsPerWorker` times for each worker, before the measurement | No. The run does not record them. |
| `BeforeIteration` | Before each `Execute` | No |
| `Execute` | Again and again until the end of `Duration` | **Yes** |
| `AfterIteration` | At the end of each iteration, also after an exception in `BeforeIteration` or `Execute` | No |
| `TearDownWorker` | One time for each worker with a successful `SetUpWorker`, after the measurement | No |

`BeforeIteration` and `AfterIteration` occur during the measurement. The iteration duration does not include their time. But a slow step gives less time for iterations. Thus it decreases the number of iterations per second. Do the preparation that uses much time in `SetUpWorker`.

To write a scenario, derive from `LoadScenario<TRunData>` and override the necessary steps. Only `Execute` is mandatory. `ILoadScenario<TRunData>` is the interface of that class. Use it for a scenario that cannot have that base class. The interface has no default steps.

All steps are synchronous. Do not declare a step as `async void`. Such a step returns at its first `await`, and the measured time is then incorrect. An exception after the `await` stops the process. To wait for an asynchronous call, use `GetAwaiter().GetResult()`, as the example shows. `LoadTest.Run` rejects a scenario class that has such a step.

The `runData` argument is the data that all workers share. Prepare it before `LoadTest.Run`. Clean it after the call.

## Scenario with step attributes

A scenario class can also use attributes. Such a class does not derive from `LoadScenario<TRunData>`. You can give the step methods any names, because the attribute shows which step a method is.

```csharp
public sealed class GetProductScenario
{
    private HttpClient? _client;

    [SetUpWorker]
    public void CreateClient(WorkerContext<ShopData> context)
    {
        _client = new HttpClient { BaseAddress = context.RunData.BaseAddress };
    }

    [Execute]
    public void GetProduct(IterationContext<ShopData> context)
    {
        using var response = _client!
            .GetAsync($"products/{context.RunData.ProductId}", context.StopToken)
            .GetAwaiter()
            .GetResult();

        response.EnsureSuccessStatusCode();
    }

    [TearDownWorker]
    public void DisposeClient()
    {
        _client?.Dispose();
    }
}
```

The call of `LoadTest.Run` is the same for the two styles. The attributes have the names of the steps: `[SetUpWorker]`, `[BeforeIteration]`, `[Execute]`, `[AfterIteration]` and `[TearDownWorker]`.

- `[Execute]` is mandatory. The other attributes are optional.
- Only one method can have each attribute, and a method can have only one step attribute.
- A step method is an instance method that returns `void`. It can be public or not public. A base class can contain it.
- A step method has no parameters, or one context parameter. The parameter of a worker step is `WorkerContext<TRunData>`. The parameter of an iteration step is `IterationContext<TRunData>` or `WorkerContext<TRunData>`.
- A class must use only one style. A class that derives from `LoadScenario<TRunData>` cannot have step attributes.
- A step attribute on an interface method has no effect, and `LoadTest.Run` rejects it. Put the attribute on the method of the class.
- To change a step of a base class in a derived class, make the method virtual and use `override`. Do not hide the method with `new`.

`LoadTest.Run` examines the scenario class before the run starts. For an incorrect class it throws an `ArgumentException`, and the message gives the method and the cause. An example of an incorrect class is a class with an `async void` step. LoadLoop uses reflection only before the measurement: one time for each class, and one time for each scenario object. During the measurement, each step is a delegate call.

LoadLoop examines the class that the factory declares as its result. If the factory returns objects of a derived class, declare that derived class as the result, or make the base class abstract.

If the type of the factory result is an abstract class, an interface or `object`, LoadLoop cannot examine the class before the run. This also applies to a factory that returns objects of different scenario classes. LoadLoop then examines the class of each scenario object when a worker creates the object. An incorrect class then gives the status `WorkerFailed`.

## Iteration outcomes

Each record has one outcome:

- `Succeeded`: No step threw an exception.
- `Failed`: A step threw an exception. The worker continues with the next iteration. If `BeforeIteration` threw the exception, the worker does not call `Execute`, and the duration is zero.
- `Interrupted`: The stop of the run cancelled the iteration.
  - `BeforeIteration` or `Execute` threw an `OperationCanceledException` after the run cancelled `StopToken`.
  - This also applies if an `AggregateException` from `Task.Wait()` or `Task.Result` contains that exception.
  - There is a maximum of one such iteration for each worker.
  - `HttpClient` reports its own time-out as a cancellation with an inner `TimeoutException`. Such a cancellation gives `Failed`.

`IterationErrors` keeps the exceptions of the first failed iterations. `MaxErrorDetails` is the maximum number. The summary counts all failed iterations.

`FailedWarmUpIterationCount` counts the failed warm-up iterations. They do not stop the run.

## Stop and time limits

- After `Duration`, a worker does not start a new iteration. An iteration that is in progress continues to its end. The run records it and counts it.
- At that moment the run cancels `StopToken` in the context. Give this token to long calls. Then the worker stops on time.
- LoadLoop does not abort threads.
  - `UnfinishedWorkerIds` shows the workers that are busy after `StopTimeout`. The status is then `StopTimedOut`.
  - The threads of these workers continue as background threads.
  - The result includes the records that these workers made before that moment.
- If the scenario factory or `SetUpWorker` throws an exception, the measurement does not start. Then:
  - The run cancels `StopToken`.
  - The run waits for the other workers for a maximum of `StopTimeout`.
  - The workers that completed the set-up do the tear-down.
  - The status is `WorkerFailed`.
- If the set-up and the warm-up use more time than `SetUpTimeout`, the measurement does not start. The status is then `SetUpTimedOut`. The default value of `SetUpTimeout` is 5 minutes.
- The `cancellationToken` argument of `LoadTest.Run` stops the run in each phase. The result has the records that the run made before that moment. The status is `Cancelled`.
- If more than one status applies, the result has the status that is later in this list: `Completed`, `Cancelled`, `WorkerFailed`, `StopTimedOut`, `SetUpTimedOut`. For example, a set-up failure together with a worker that does not stop gives `StopTimedOut`. `WorkerFailures` then shows the failure.
- In `TearDownWorker`, `StopToken` is in the cancelled state. Do not give it to the calls of that step.
- Callbacks on `StopToken`:
  - Callbacks that a scenario registers before the stop run on a thread-pool thread, one after the other. The run ignores their exceptions.
  - A callback that blocks delays the cancellation of the calls of all workers. Thus do not block in a callback.
  - A callback that a scenario registers after the stop runs immediately on the thread that registers it.

## Summary definitions

| Value | Definition |
|---|---|
| `MeasurementDuration` | The time from the common start to the stop. This is `Duration`, or less if the caller cancelled the run. |
| `IterationCount` | All recorded iterations |
| `SuccessfulIterationCount`, `FailedIterationCount`, `InterruptedIterationCount` | The recorded iterations with that outcome |
| `SuccessfulIterationsPerSecond` | The successful iterations per second. This is the sum of the rates of the workers. |
| `IterationsPerSecond` | The successful and failed iterations per second. This is the sum of the rates of the workers. |
| `MeanDuration`, `MinDuration`, `MaxDuration` | The `Execute` time of successful iterations |
| `Percentile(p)` | The nearest-rank percentile of the `Execute` time of successful iterations |

The rate of a worker is its number of iterations divided by its time in seconds. The time of a worker starts at the start of the measurement and stops at the end of its last iteration. But it is not less than `MeasurementDuration`. Thus:

- An iteration that is in progress at the stop counts. Its worker gets the time that this iteration uses.
- A slow last iteration decreases only the rate of its worker.
- A worker that stops early, or that does not complete an iteration, has the full `MeasurementDuration` as its time.

The duration statistics do not include failed iterations, because a failed iteration usually stops early.

If the calls do not return during a part of a run, `SuccessfulIterationsPerSecond` decreases. This decrease is the reliable signal. The other data in the result depends on the scenario:

- Calls that use `StopToken` give `Interrupted` iterations. A run without problems that has long calls also has such iterations. Thus this count alone does not show a problem.
- Calls that stop at their own time-out give `Failed` iterations.
- Calls that ignore `StopToken` and return later give successful iterations. Their time after the stop increases the time of their worker.
- Calls that do not return keep their workers in `UnfinishedWorkerIds`. The status is then `StopTimedOut`.

`LoadTestSummary.FromRecords` calculates a summary from a set of records and a measurement duration. Before the call, you can put together the records of runs that started at the same moment. `WorkerId` and `IterationId` are unique only in one run. Before you put records of different runs together, give a different `WorkerId` to each worker. The summary uses `WorkerId` to calculate the rate of each worker.

## Limits of this version

- The scenario steps are synchronous. A later version will add a contract for asynchronous scenarios.
- The run keeps all records in memory until it stops. A scenario that does almost no work makes millions of records.
- A run uses one process. The design of the records permits a merge. But this version cannot start one run on different machines at the same moment.
- The load is constant. There is no ramp-up and no target rate.

## Build

The .NET 10 SDK or a later version is necessary for the build. The tests run on .NET 10 and .NET 11. Thus install the two runtimes.

```
dotnet test --solution source/LoadLoop.slnx
```

## License

[MIT](https://github.com/GrzegorzBlok/LoadLoop/blob/main/LICENSE)
