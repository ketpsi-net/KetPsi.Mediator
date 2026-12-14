namespace KetPsi.Mediator;

/// <summary>
/// Builds and runs the pipeline behavior chain around a request handler.
/// </summary>
/// <remarks>
/// Prefer the handler-interface overloads (<see cref="ExecuteQuery{TQuery,TResponse}"/>,
/// <see cref="ExecuteCommand{TCommand,TResponse}"/>, <see cref="ExecuteUnit{TCommand}"/>)
/// from generated interceptors — they avoid allocating a <see cref="Func{T,TResult}"/>
/// delegate on every <c>Send</c> and short-circuit without an async state machine when
/// no behaviors are registered. With behaviors, a call allocates one pipeline-state object
/// plus one <see cref="RequestHandlerDelegate{TResponse}"/> per behavior, and no async state
/// machine unless a handler or behavior completes asynchronously.
/// </remarks>
public static class PipelineExecutor
{
    // -------------------------------------------------------------------------
    // Zero-allocation overloads used by the source generator
    // -------------------------------------------------------------------------

    /// <summary>
    /// Executes a query through zero or more pipeline behaviors and a query handler.
    /// </summary>
    /// <remarks>
    /// When <paramref name="behaviors"/> is empty, returns
    /// <c>handler.Handle(...)</c> directly with no list, closure, or state-machine allocation.
    /// </remarks>
    public static ValueTask<TResponse> ExecuteQuery<TQuery, TResponse>(
        TQuery query,
        IEnumerable<IPipelineBehavior<TQuery, TResponse>> behaviors,
        IQueryHandler<TQuery, TResponse> handler,
        CancellationToken cancellationToken)
        where TQuery : IQuery<TResponse>
    {
        if (IsEmpty(behaviors))
            return handler.Handle(query, cancellationToken);

        return new QueryPipeline<TQuery, TResponse>(query, Materialize(behaviors), handler, cancellationToken).Run();
    }

    /// <summary>
    /// Executes a command that returns a response through zero or more pipeline behaviors.
    /// </summary>
    public static ValueTask<TResponse> ExecuteCommand<TCommand, TResponse>(
        TCommand command,
        IEnumerable<IPipelineBehavior<TCommand, TResponse>> behaviors,
        ICommandHandler<TCommand, TResponse> handler,
        CancellationToken cancellationToken)
        where TCommand : ICommand<TResponse>
    {
        if (IsEmpty(behaviors))
            return handler.Handle(command, cancellationToken);

        return new CommandPipeline<TCommand, TResponse>(command, Materialize(behaviors), handler, cancellationToken).Run();
    }

    /// <summary>
    /// Executes a fire-and-forget command through zero or more pipeline behaviors.
    /// </summary>
    /// <remarks>
    /// The outer method is intentionally <strong>not</strong> <c>async</c>.
    /// When there are no behaviors, returns <c>handler.Handle(...)</c> synchronously
    /// with no state-machine allocation. The slow path uses a private async helper.
    /// </remarks>
    public static ValueTask ExecuteUnit<TCommand>(
        TCommand command,
        IEnumerable<IPipelineBehavior<TCommand, Unit>> behaviors,
        ICommandHandler<TCommand> handler,
        CancellationToken cancellationToken)
        where TCommand : ICommand
    {
        if (IsEmpty(behaviors))
            return handler.Handle(command, cancellationToken);

        return ToValueTask(new UnitCommandPipeline<TCommand>(command, Materialize(behaviors), handler, cancellationToken).Run());
    }

    // -------------------------------------------------------------------------
    // Backward-compatible Func<> overloads
    // -------------------------------------------------------------------------

    /// <summary>
    /// Executes a request through zero or more pipeline behaviors and a final handler delegate.
    /// Prefer the handler-interface overloads from generated code to avoid delegate allocation.
    /// </summary>
    public static ValueTask<TResponse> Execute<TRequest, TResponse>(
        TRequest request,
        IEnumerable<IPipelineBehavior<TRequest, TResponse>> behaviors,
        Func<TRequest, CancellationToken, ValueTask<TResponse>> handler,
        CancellationToken cancellationToken)
    {
        if (IsEmpty(behaviors))
            return handler(request, cancellationToken);

        return new FuncPipeline<TRequest, TResponse>(request, Materialize(behaviors), handler, cancellationToken).Run();
    }

    /// <summary>
    /// Adapter for fire-and-forget commands using a <see cref="Func{T,TResult}"/> handler.
    /// Prefer <see cref="ExecuteUnit{TCommand}(TCommand, IEnumerable{IPipelineBehavior{TCommand, Unit}}, ICommandHandler{TCommand}, CancellationToken)"/>
    /// from generated code.
    /// </summary>
    public static ValueTask ExecuteUnit<TRequest>(
        TRequest request,
        IEnumerable<IPipelineBehavior<TRequest, Unit>> behaviors,
        Func<TRequest, CancellationToken, ValueTask> handler,
        CancellationToken cancellationToken)
    {
        if (IsEmpty(behaviors))
            return handler(request, cancellationToken);

        return ToValueTask(new UnitFuncPipeline<TRequest>(request, Materialize(behaviors), handler, cancellationToken).Run());
    }

    // -------------------------------------------------------------------------
    // Internals
    // -------------------------------------------------------------------------

    private static bool IsEmpty<T>(IEnumerable<T> behaviors) =>
        behaviors is ICollection<T> { Count: 0 };

    private static IList<IPipelineBehavior<TRequest, TResponse>> Materialize<TRequest, TResponse>(
        IEnumerable<IPipelineBehavior<TRequest, TResponse>> behaviors) =>
        behaviors as IList<IPipelineBehavior<TRequest, TResponse>>
        ?? behaviors.ToList();

    private static ValueTask ToValueTask(ValueTask<Unit> result)
    {
        if (result.IsCompletedSuccessfully)
        {
            result.GetAwaiter().GetResult();
            return default;
        }

        return AwaitUnit(result);
    }

    private static async ValueTask AwaitUnit(ValueTask<Unit> result)
        => await result.ConfigureAwait(false);

    private static ValueTask<Unit> ToUnit(ValueTask result)
    {
        if (result.IsCompletedSuccessfully)
        {
            result.GetAwaiter().GetResult();
            return new ValueTask<Unit>(Unit.Value);
        }

        return AwaitToUnit(result);
    }

    private static async ValueTask<Unit> AwaitToUnit(ValueTask result)
    {
        await result.ConfigureAwait(false);
        return Unit.Value;
    }

    /// <summary>
    /// Per-call state for a pipeline with at least one behavior: one object instead of a
    /// closure and a delegate per behavior plus a delegate for the handler.
    /// </summary>
    /// <remarks>
    /// Every behavior receives a <see cref="RequestHandlerDelegate{TResponse}"/> bound to its own
    /// position, so calling <c>next()</c> more than once (retries) or concurrently re-runs exactly
    /// the downstream part of the pipeline. The state itself is immutable.
    /// </remarks>
    private abstract class Pipeline<TRequest, TResponse>
    {
        // Positions 1..8 map to dedicated methods, so the delegate passed to a behavior needs no extra frame object.
        private const int DedicatedNextMethods = 8;

        private readonly TRequest _request;
        private readonly IList<IPipelineBehavior<TRequest, TResponse>> _behaviors;
        private readonly CancellationToken _cancellationToken;

        protected Pipeline(
            TRequest request,
            IList<IPipelineBehavior<TRequest, TResponse>> behaviors,
            CancellationToken cancellationToken)
        {
            _request = request;
            _behaviors = behaviors;
            _cancellationToken = cancellationToken;
        }

        public ValueTask<TResponse> Run() => Invoke(0);

        protected abstract ValueTask<TResponse> InvokeHandler(TRequest request, CancellationToken cancellationToken);

        private ValueTask<TResponse> Invoke(int position)
        {
            if (position >= _behaviors.Count)
                return InvokeHandler(_request, _cancellationToken);

            return _behaviors[position].Handle(_request, NextFor(position + 1), _cancellationToken);
        }

        private RequestHandlerDelegate<TResponse> NextFor(int position) => position switch
        {
            1 => Next1,
            2 => Next2,
            3 => Next3,
            4 => Next4,
            5 => Next5,
            6 => Next6,
            7 => Next7,
            DedicatedNextMethods => Next8,
            _ => new Frame(this, position).Invoke,
        };

        private ValueTask<TResponse> Next1() => Invoke(1);
        private ValueTask<TResponse> Next2() => Invoke(2);
        private ValueTask<TResponse> Next3() => Invoke(3);
        private ValueTask<TResponse> Next4() => Invoke(4);
        private ValueTask<TResponse> Next5() => Invoke(5);
        private ValueTask<TResponse> Next6() => Invoke(6);
        private ValueTask<TResponse> Next7() => Invoke(7);
        private ValueTask<TResponse> Next8() => Invoke(8);

        private sealed class Frame(Pipeline<TRequest, TResponse> pipeline, int position)
        {
            public ValueTask<TResponse> Invoke() => pipeline.Invoke(position);
        }
    }

    private sealed class QueryPipeline<TQuery, TResponse>(
        TQuery query,
        IList<IPipelineBehavior<TQuery, TResponse>> behaviors,
        IQueryHandler<TQuery, TResponse> handler,
        CancellationToken cancellationToken)
        : Pipeline<TQuery, TResponse>(query, behaviors, cancellationToken)
        where TQuery : IQuery<TResponse>
    {
        protected override ValueTask<TResponse> InvokeHandler(TQuery request, CancellationToken cancellationToken)
            => handler.Handle(request, cancellationToken);
    }

    private sealed class CommandPipeline<TCommand, TResponse>(
        TCommand command,
        IList<IPipelineBehavior<TCommand, TResponse>> behaviors,
        ICommandHandler<TCommand, TResponse> handler,
        CancellationToken cancellationToken)
        : Pipeline<TCommand, TResponse>(command, behaviors, cancellationToken)
        where TCommand : ICommand<TResponse>
    {
        protected override ValueTask<TResponse> InvokeHandler(TCommand request, CancellationToken cancellationToken)
            => handler.Handle(request, cancellationToken);
    }

    private sealed class UnitCommandPipeline<TCommand>(
        TCommand command,
        IList<IPipelineBehavior<TCommand, Unit>> behaviors,
        ICommandHandler<TCommand> handler,
        CancellationToken cancellationToken)
        : Pipeline<TCommand, Unit>(command, behaviors, cancellationToken)
        where TCommand : ICommand
    {
        protected override ValueTask<Unit> InvokeHandler(TCommand request, CancellationToken cancellationToken)
            => ToUnit(handler.Handle(request, cancellationToken));
    }

    private sealed class FuncPipeline<TRequest, TResponse>(
        TRequest request,
        IList<IPipelineBehavior<TRequest, TResponse>> behaviors,
        Func<TRequest, CancellationToken, ValueTask<TResponse>> handler,
        CancellationToken cancellationToken)
        : Pipeline<TRequest, TResponse>(request, behaviors, cancellationToken)
    {
        protected override ValueTask<TResponse> InvokeHandler(TRequest request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private sealed class UnitFuncPipeline<TRequest>(
        TRequest request,
        IList<IPipelineBehavior<TRequest, Unit>> behaviors,
        Func<TRequest, CancellationToken, ValueTask> handler,
        CancellationToken cancellationToken)
        : Pipeline<TRequest, Unit>(request, behaviors, cancellationToken)
    {
        protected override ValueTask<Unit> InvokeHandler(TRequest request, CancellationToken cancellationToken)
            => ToUnit(handler(request, cancellationToken));
    }
}
