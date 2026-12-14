using Xunit;

namespace KetPsi.Mediator.Tests;

public sealed record PipelineQuery(int Value) : IQuery<int>;

public sealed record PipelineCommand(int Value) : ICommand;

/// <summary>Drives <see cref="PipelineExecutor"/> directly to pin down pipeline semantics.</summary>
public class PipelineExecutorTests
{
    private sealed class CountingQueryHandler(bool yield = false) : IQueryHandler<PipelineQuery, int>
    {
        public int Calls;

        public async ValueTask<int> Handle(PipelineQuery query, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (yield)
                await Task.Yield();
            return query.Value;
        }
    }

    private sealed class CountingCommandHandler(bool yield = false) : ICommandHandler<PipelineCommand>
    {
        public int Calls;

        public async ValueTask Handle(PipelineCommand command, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (yield)
                await Task.Yield();
        }
    }

    private sealed class RecordingBehavior<TRequest, TResponse>(string name, List<string> log, bool yield = false)
        : IPipelineBehavior<TRequest, TResponse>
    {
        public int Calls;

        public async ValueTask<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
        {
            Calls++;
            log.Add($"{name}:before");
            if (yield)
                await Task.Yield();
            var result = await next();
            log.Add($"{name}:after");
            return result;
        }
    }

    /// <summary>Calls <c>next()</c> until it succeeds or attempts run out.</summary>
    private sealed class RetryBehavior<TRequest, TResponse>(int attempts) : IPipelineBehavior<TRequest, TResponse>
    {
        public async ValueTask<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await next();
                }
                catch (InvalidOperationException) when (attempt < attempts)
                {
                }
            }
        }
    }

    private sealed class FailFirstBehavior<TRequest, TResponse>(int failures) : IPipelineBehavior<TRequest, TResponse>
    {
        public int Calls;

        public ValueTask<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
        {
            if (++Calls <= failures)
                throw new InvalidOperationException("transient");
            return next();
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(20)]
    public async Task Behaviors_RunInRegistrationOrder_ForAnyCount(int count)
    {
        var log = new List<string>();
        var behaviors = Enumerable.Range(0, count)
            .Select(i => (IPipelineBehavior<PipelineQuery, int>)new RecordingBehavior<PipelineQuery, int>($"B{i}", log))
            .ToArray();
        var handler = new CountingQueryHandler();

        var result = await PipelineExecutor.ExecuteQuery(new PipelineQuery(42), behaviors, handler, CancellationToken.None);

        Assert.Equal(42, result);
        Assert.Equal(1, handler.Calls);
        var expected = Enumerable.Range(0, count).Select(i => $"B{i}:before")
            .Concat(Enumerable.Range(0, count).Reverse().Select(i => $"B{i}:after"));
        Assert.Equal(expected, log);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CallingNextAgain_RerunsTheDownstreamBehaviorsAndHandler(bool yield)
    {
        var log = new List<string>();
        var inner = new RecordingBehavior<PipelineQuery, int>("inner", log, yield);
        var flaky = new FailFirstBehavior<PipelineQuery, int>(failures: 2);
        var handler = new CountingQueryHandler(yield);
        IPipelineBehavior<PipelineQuery, int>[] behaviors = [new RetryBehavior<PipelineQuery, int>(attempts: 3), inner, flaky];

        var result = await PipelineExecutor.ExecuteQuery(new PipelineQuery(7), behaviors, handler, CancellationToken.None);

        Assert.Equal(7, result);
        Assert.Equal(3, inner.Calls);
        Assert.Equal(3, flaky.Calls);
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VoidCommand_WithBehaviors_CompletesSyncAndAsync(bool yield)
    {
        var log = new List<string>();
        var behavior = new RecordingBehavior<PipelineCommand, Unit>("B", log, yield);
        var handler = new CountingCommandHandler(yield);

        await PipelineExecutor.ExecuteUnit(new PipelineCommand(1), [behavior], handler, CancellationToken.None);

        Assert.Equal(1, handler.Calls);
        Assert.Equal(["B:before", "B:after"], log);
    }

    [Fact]
    public async Task VoidCommand_HandlerException_PropagatesThroughBehaviors()
    {
        var log = new List<string>();
        var handler = new ThrowingCommandHandler();

        await Assert.ThrowsAsync<HandlerFailedException>(async () =>
            await PipelineExecutor.ExecuteUnit(new ThrowingCommand(), [new RecordingBehavior<ThrowingCommand, Unit>("B", log)], handler, CancellationToken.None));
        Assert.Equal(["B:before"], log);
    }

    [Fact]
    public async Task FuncOverloads_RunBehaviorsAndHandler()
    {
        var log = new List<string>();

        var result = await PipelineExecutor.Execute(
            new PipelineQuery(5),
            [new RecordingBehavior<PipelineQuery, int>("B", log)],
            (q, _) => ValueTask.FromResult(q.Value * 2),
            CancellationToken.None);

        var handled = false;
        await PipelineExecutor.ExecuteUnit(
            new PipelineCommand(1),
            [new RecordingBehavior<PipelineCommand, Unit>("U", log)],
            (Func<PipelineCommand, CancellationToken, ValueTask>)((_, _) =>
            {
                handled = true;
                return ValueTask.CompletedTask;
            }),
            CancellationToken.None);

        Assert.Equal(10, result);
        Assert.True(handled);
        Assert.Equal(["B:before", "B:after", "U:before", "U:after"], log);
    }

    [Fact]
    public async Task CancellationToken_ReachesBehaviorsAndHandler()
    {
        using var cts = new CancellationTokenSource();
        CancellationToken seenByBehavior = default, seenByHandler = default;

        await PipelineExecutor.Execute(
            new PipelineQuery(1),
            [new TokenBehavior(t => seenByBehavior = t)],
            (q, ct) =>
            {
                seenByHandler = ct;
                return ValueTask.FromResult(q.Value);
            },
            cts.Token);

        Assert.Equal(cts.Token, seenByBehavior);
        Assert.Equal(cts.Token, seenByHandler);
    }

    private sealed class TokenBehavior(Action<CancellationToken> onToken) : IPipelineBehavior<PipelineQuery, int>
    {
        public ValueTask<int> Handle(PipelineQuery request, RequestHandlerDelegate<int> next, CancellationToken cancellationToken)
        {
            onToken(cancellationToken);
            return next();
        }
    }
}
