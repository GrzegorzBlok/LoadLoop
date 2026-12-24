using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace LoadLoop;

/// <summary>
/// Makes an <see cref="ILoadScenario{TRunData}"/> from a scenario object. The object implements that interface,
/// or its class has step attributes. The binder uses reflection only before the measurement: one time to examine
/// each class, and one time for each scenario object to make the delegates.
/// The steps of a run are direct calls and delegate calls.
/// </summary>
internal static class ScenarioBinder<TRunData>
{
    private const BindingFlags AllMethods = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly ConcurrentDictionary<Type, Func<object, ILoadScenario<TRunData>>> BindersByType = new();

    /// <summary>Examines the class before the run starts. Thus an incorrect class stops the run before a worker starts.</summary>
    /// <exception cref="ArgumentException">The class cannot be a scenario.</exception>
    public static void Validate(Type scenarioType)
    {
        // The factory can return an object of a derived class. Thus the binder examines only a class that can have instances here.
        // The binder examines the class of each scenario object again when a worker creates the object.
        if (scenarioType.IsAbstract || scenarioType.IsInterface || scenarioType == typeof(object))
        {
            return;
        }

        GetBinder(scenarioType);
    }

    /// <exception cref="ArgumentException">The class of the object cannot be a scenario.</exception>
    public static ILoadScenario<TRunData> Bind(object scenario)
    {
        return GetBinder(scenario.GetType())(scenario);
    }

    private static Func<object, ILoadScenario<TRunData>> GetBinder(Type scenarioType)
    {
        return BindersByType.GetOrAdd(scenarioType, CreateBinder);
    }

    private static Func<object, ILoadScenario<TRunData>> CreateBinder(Type scenarioType)
    {
        RejectStepAttributesOnInterfaceMethods(scenarioType);

        var steps = FindAttributedMethods(scenarioType);

        if (typeof(ILoadScenario<TRunData>).IsAssignableFrom(scenarioType))
        {
            if (steps.Count != 0)
            {
                throw Invalid(
                    $"The scenario class {Name(scenarioType)} implements {Name(typeof(ILoadScenario<TRunData>))} and also has step attributes " +
                    $"(on {string.Join(", ", steps.Select(s => Name(s.Method)).Distinct())}). Use only one of the two styles.");
            }

            foreach (var method in scenarioType.GetInterfaceMap(typeof(ILoadScenario<TRunData>)).TargetMethods)
            {
                RejectAsyncVoid(method);
            }

            return scenario => (ILoadScenario<TRunData>)scenario;
        }

        var otherScenarioInterface = scenarioType
            .GetInterfaces()
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ILoadScenario<>));
        if (otherScenarioInterface is not null)
        {
            throw Invalid(
                $"The scenario class {Name(scenarioType)} implements {Name(otherScenarioInterface)}, but the run data has the type {Name(typeof(TRunData))}. " +
                RunDataAdvice);
        }

        var methodWithSeveralSteps = steps
            .GroupBy(s => s.Method)
            .FirstOrDefault(stepsOfMethod => stepsOfMethod.Count() > 1);
        if (methodWithSeveralSteps is not null)
        {
            throw Invalid(
                $"The method {Name(methodWithSeveralSteps.Key)} has more than one step attribute: " +
                $"{string.Join(", ", methodWithSeveralSteps.Select(s => $"[{AttributeName(s.Step)}]"))}. A method can do only one step.");
        }

        var setUpWorker = SingleMethod(scenarioType, steps, Step.SetUpWorker);
        var beforeIteration = SingleMethod(scenarioType, steps, Step.BeforeIteration);
        var execute = SingleMethod(scenarioType, steps, Step.Execute)
                      ?? throw Invalid(
                          $"The scenario class {Name(scenarioType)} has no method with the [{AttributeName(Step.Execute)}] attribute. " +
                          $"Add the attribute to the method that does the measured step, or derive the class from {Name(typeof(LoadScenario<TRunData>))}.");
        var afterIteration = SingleMethod(scenarioType, steps, Step.AfterIteration);
        var tearDownWorker = SingleMethod(scenarioType, steps, Step.TearDownWorker);

        // Each call examines the signature of its method. Thus all errors of the class come before the first scenario object.
        var probe = new StepMethods(setUpWorker, beforeIteration, execute, afterIteration, tearDownWorker);
        probe.ValidateSignatures();

        return probe.Bind;
    }

    /// <summary>The methods of a scenario class for the five steps, and the code that makes delegates from them.</summary>
    private sealed record StepMethods(
        MethodInfo? SetUpWorker,
        MethodInfo? BeforeIteration,
        MethodInfo Execute,
        MethodInfo? AfterIteration,
        MethodInfo? TearDownWorker)
    {
        public void ValidateSignatures()
        {
            ValidateSignature(SetUpWorker, isIterationStep: false);
            ValidateSignature(BeforeIteration, isIterationStep: true);
            ValidateSignature(Execute, isIterationStep: true);
            ValidateSignature(AfterIteration, isIterationStep: true);
            ValidateSignature(TearDownWorker, isIterationStep: false);
        }

        public ILoadScenario<TRunData> Bind(object scenario)
        {
            return new AttributedScenario<TRunData>(
                WorkerStep(SetUpWorker, scenario),
                IterationStep(BeforeIteration, scenario),
                IterationStep(Execute, scenario)!,
                IterationStep(AfterIteration, scenario),
                WorkerStep(TearDownWorker, scenario));
        }

        private static Action<WorkerContext<TRunData>>? WorkerStep(MethodInfo? method, object scenario)
        {
            if (method is null)
            {
                return null;
            }

            if (method.GetParameters().Length == 0)
            {
                var step = method.CreateDelegate<Action>(scenario);

                return _ => step();
            }

            return method.CreateDelegate<Action<WorkerContext<TRunData>>>(scenario);
        }

        private static Action<IterationContext<TRunData>>? IterationStep(MethodInfo? method, object scenario)
        {
            if (method is null)
            {
                return null;
            }

            if (method.GetParameters().Length == 0)
            {
                var step = method.CreateDelegate<Action>(scenario);

                return _ => step();
            }

            // A method with a WorkerContext parameter also fits here, because an IterationContext is a WorkerContext.
            return method.CreateDelegate<Action<IterationContext<TRunData>>>(scenario);
        }
    }

    private static void ValidateSignature(MethodInfo? method, bool isIterationStep)
    {
        if (method is null)
        {
            return;
        }

        if (method.IsStatic)
        {
            throw Invalid($"The method {Name(method)} is static. A step must be an instance method, because each worker has its own scenario object.");
        }

        if (method.IsGenericMethodDefinition)
        {
            throw Invalid($"The method {Name(method)} is generic. A step must not have type parameters.");
        }

        RejectAsyncVoid(method);

        if (method.ReturnType != typeof(void))
        {
            var asyncAdvice = IsTaskType(method.ReturnType)
                ? " Asynchronous steps are not supported: wait for an asynchronous call with GetAwaiter().GetResult()."
                : "";

            throw Invalid($"The method {Name(method)} returns {Name(method.ReturnType)}. A step must return void.{asyncAdvice}");
        }

        var parameters = method.GetParameters();
        var permittedTypes = isIterationStep
            ? new[] { typeof(IterationContext<TRunData>), typeof(WorkerContext<TRunData>) }
            : [typeof(WorkerContext<TRunData>)];

        if (parameters.Length > 1
            || (parameters.Length == 1 && (parameters[0].ParameterType.IsByRef || !permittedTypes.Contains(parameters[0].ParameterType))))
        {
            // The class can be correct for run data of a different type. Then the cause is the type of the run data in the call.
            var runDataAdvice = parameters.Any(p => IsContextOfOtherRunData(p.ParameterType))
                ? $" The run data has the type {Name(typeof(TRunData))}. {RunDataAdvice}"
                : "";

            throw Invalid(
                $"The method {Name(method)} has the parameters ({string.Join(", ", parameters.Select(p => Name(p.ParameterType)))}). " +
                $"It must have no parameters, or one parameter of the type {string.Join(" or ", permittedTypes.Select(Name))}.{runDataAdvice}");
        }
    }

    private static bool IsTaskType(Type type)
    {
        return typeof(Task).IsAssignableFrom(type)
               || type == typeof(ValueTask)
               || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>));
    }

    private static bool IsContextOfOtherRunData(Type parameterType)
    {
        var type = parameterType.IsByRef ? parameterType.GetElementType()! : parameterType;
        if (!type.IsGenericType || type == typeof(WorkerContext<TRunData>) || type == typeof(IterationContext<TRunData>))
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();

        return definition == typeof(WorkerContext<>) || definition == typeof(IterationContext<>);
    }

    private static void RejectAsyncVoid(MethodInfo method)
    {
        // The compiler puts this attribute on each method that has the 'async' modifier.
        if (method.ReturnType == typeof(void) && method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
        {
            throw Invalid(
                $"The method {Name(method)} is 'async void'. Such a step returns at its first await, and the measured time is then incorrect. " +
                "Remove 'async' and wait for an asynchronous call with GetAwaiter().GetResult().");
        }
    }

    /// <summary>A step attribute on an interface method has no effect on the class. Without this check the step is silently not called.</summary>
    private static void RejectStepAttributesOnInterfaceMethods(Type scenarioType)
    {
        foreach (var interfaceType in scenarioType.GetInterfaces())
        {
            foreach (var method in interfaceType.GetMethods(AllMethods))
            {
                var stepAttribute = StepAttributes.FirstOrDefault(a => method.IsDefined(a.AttributeType, inherit: false));
                if (stepAttribute.AttributeType is not null)
                {
                    throw Invalid(
                        $"The interface method {Name(method)} has the [{AttributeName(stepAttribute.Step)}] attribute. " +
                        $"A step attribute on an interface method has no effect. Put the attribute on the method of the scenario class {Name(scenarioType)}.");
                }
            }
        }
    }

    private static MethodInfo? SingleMethod(Type scenarioType, List<(MethodInfo Method, Step Step)> steps, Step step)
    {
        var methods = steps
            .Where(s => s.Step == step)
            .Select(s => s.Method)
            .ToList();

        if (methods.Count > 1)
        {
            throw Invalid(
                $"The scenario class {Name(scenarioType)} has more than one method with the [{AttributeName(step)}] attribute: " +
                $"{string.Join(", ", methods.Select(Name))}. Only one method is permitted for each step.");
        }

        return methods.Count == 1 ? methods[0] : null;
    }

    private static List<(MethodInfo Method, Step Step)> FindAttributedMethods(Type scenarioType)
    {
        // GetMethods on the class gives the methods that the class has or inherits, with the override of each virtual method.
        // It does not give the private methods and the static methods of base classes. The loop below adds them from each base class.
        // A static method cannot be a step, but the binder must find it to reject it.
        List<MethodInfo> methods = [.. scenarioType.GetMethods(AllMethods)];
        for (var baseType = scenarioType.BaseType; baseType is not null && baseType != typeof(object); baseType = baseType.BaseType)
        {
            methods.AddRange(baseType
                .GetMethods(AllMethods | BindingFlags.DeclaredOnly)
                .Where(m => m.IsPrivate || m.IsStatic));
        }

        List<(MethodInfo Method, Step Step)> steps = [];
        foreach (var method in methods)
        {
            foreach (var (attributeType, step) in StepAttributes)
            {
                // With inherit, an override without the attribute has the attribute of the method that it overrides.
                if (method.IsDefined(attributeType, inherit: true))
                {
                    steps.Add((method, step));
                }
            }
        }

        return steps;
    }

    private static readonly (Type AttributeType, Step Step)[] StepAttributes =
    [
        (typeof(SetUpWorkerAttribute), Step.SetUpWorker),
        (typeof(BeforeIterationAttribute), Step.BeforeIteration),
        (typeof(ExecuteAttribute), Step.Execute),
        (typeof(AfterIterationAttribute), Step.AfterIteration),
        (typeof(TearDownWorkerAttribute), Step.TearDownWorker)
    ];

    private static readonly string RunDataAdvice =
        $"Give run data of the type that the scenario uses, or give the type arguments of {nameof(LoadTest)}.{nameof(LoadTest.Run)} explicitly.";

    private static string AttributeName(Step step)
    {
        return step.ToString();
    }

    private static ArgumentException Invalid(string message)
    {
        return new ArgumentException(message);
    }

    private static string Name(MethodInfo method)
    {
        return $"{Name(method.DeclaringType!)}.{method.Name}";
    }

    private static string Name(Type type)
    {
        if (type.IsByRef)
        {
            return $"ref {Name(type.GetElementType()!)}";
        }

        if (type.IsArray)
        {
            return $"{Name(type.GetElementType()!)}[]";
        }

        // A nested type of a generic type is generic, but its own name has no arity mark.
        var arityMark = type.Name.IndexOf('`');
        if (!type.IsGenericType || arityMark < 0)
        {
            return type.Name;
        }

        var nameWithoutArity = type.Name[..arityMark];

        return $"{nameWithoutArity}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>";
    }

    private enum Step
    {
        SetUpWorker,
        BeforeIteration,
        Execute,
        AfterIteration,
        TearDownWorker
    }
}
