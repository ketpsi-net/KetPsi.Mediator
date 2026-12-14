using KetPsi.Mediator;

namespace KetPsi.Mediator.Benchmarks;

// One request type per behavior count, so each benchmark gets its own pipeline.
// Behaviors are closed and top-level, so AddMediatorHandlers() registers them.

public sealed record Query0(int Id) : IQuery<decimal>;
public sealed record Query1(int Id) : IQuery<decimal>;
public sealed record Query3(int Id) : IQuery<decimal>;

public sealed record Command0(int Id) : ICommand;
public sealed record Command1(int Id) : ICommand;
public sealed record Command3(int Id) : ICommand;

public sealed class Query0Handler : IQueryHandler<Query0, decimal>
{
    public ValueTask<decimal> Handle(Query0 query, CancellationToken cancellationToken = default) => ValueTask.FromResult(query.Id * 1.5m);
}

public sealed class Query1Handler : IQueryHandler<Query1, decimal>
{
    public ValueTask<decimal> Handle(Query1 query, CancellationToken cancellationToken = default) => ValueTask.FromResult(query.Id * 1.5m);
}

public sealed class Query3Handler : IQueryHandler<Query3, decimal>
{
    public ValueTask<decimal> Handle(Query3 query, CancellationToken cancellationToken = default) => ValueTask.FromResult(query.Id * 1.5m);
}

public sealed class Command0Handler : ICommandHandler<Command0>
{
    public ValueTask Handle(Command0 command, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

public sealed class Command1Handler : ICommandHandler<Command1>
{
    public ValueTask Handle(Command1 command, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

public sealed class Command3Handler : ICommandHandler<Command3>
{
    public ValueTask Handle(Command3 command, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}

public sealed class Query1Behavior : IPipelineBehavior<Query1, decimal>
{
    public ValueTask<decimal> Handle(Query1 request, RequestHandlerDelegate<decimal> next, CancellationToken cancellationToken) => next();
}

public sealed class Query3BehaviorA : IPipelineBehavior<Query3, decimal>
{
    public ValueTask<decimal> Handle(Query3 request, RequestHandlerDelegate<decimal> next, CancellationToken cancellationToken) => next();
}

public sealed class Query3BehaviorB : IPipelineBehavior<Query3, decimal>
{
    public ValueTask<decimal> Handle(Query3 request, RequestHandlerDelegate<decimal> next, CancellationToken cancellationToken) => next();
}

public sealed class Query3BehaviorC : IPipelineBehavior<Query3, decimal>
{
    public ValueTask<decimal> Handle(Query3 request, RequestHandlerDelegate<decimal> next, CancellationToken cancellationToken) => next();
}

public sealed class Command1Behavior : IPipelineBehavior<Command1, Unit>
{
    public ValueTask<Unit> Handle(Command1 request, RequestHandlerDelegate<Unit> next, CancellationToken cancellationToken) => next();
}

public sealed class Command3BehaviorA : IPipelineBehavior<Command3, Unit>
{
    public ValueTask<Unit> Handle(Command3 request, RequestHandlerDelegate<Unit> next, CancellationToken cancellationToken) => next();
}

public sealed class Command3BehaviorB : IPipelineBehavior<Command3, Unit>
{
    public ValueTask<Unit> Handle(Command3 request, RequestHandlerDelegate<Unit> next, CancellationToken cancellationToken) => next();
}

public sealed class Command3BehaviorC : IPipelineBehavior<Command3, Unit>
{
    public ValueTask<Unit> Handle(Command3 request, RequestHandlerDelegate<Unit> next, CancellationToken cancellationToken) => next();
}
