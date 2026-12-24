namespace LoadLoop;

/// <summary>
/// Marks the method that a worker calls one time before the measurement starts.
/// The method has the same function as <see cref="ILoadScenario{TRunData}.SetUpWorker"/>.
/// It can have no parameters, or one <see cref="WorkerContext{TRunData}"/> parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SetUpWorkerAttribute : Attribute;

/// <summary>
/// Marks the method that a worker calls before each measured step.
/// The method has the same function as <see cref="ILoadScenario{TRunData}.BeforeIteration"/>.
/// It can have no parameters, or one <see cref="IterationContext{TRunData}"/> or <see cref="WorkerContext{TRunData}"/> parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class BeforeIterationAttribute : Attribute;

/// <summary>
/// Marks the measured step. A scenario class with step attributes must have one method with this attribute.
/// The method has the same function as <see cref="ILoadScenario{TRunData}.Execute"/>.
/// It can have no parameters, or one <see cref="IterationContext{TRunData}"/> or <see cref="WorkerContext{TRunData}"/> parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ExecuteAttribute : Attribute;

/// <summary>
/// Marks the method that a worker calls at the end of each iteration.
/// The method has the same function as <see cref="ILoadScenario{TRunData}.AfterIteration"/>.
/// It can have no parameters, or one <see cref="IterationContext{TRunData}"/> or <see cref="WorkerContext{TRunData}"/> parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AfterIterationAttribute : Attribute;

/// <summary>
/// Marks the method that a worker calls one time after its last iteration.
/// The method has the same function as <see cref="ILoadScenario{TRunData}.TearDownWorker"/>.
/// It can have no parameters, or one <see cref="WorkerContext{TRunData}"/> parameter.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class TearDownWorkerAttribute : Attribute;
