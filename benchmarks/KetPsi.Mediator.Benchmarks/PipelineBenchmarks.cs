using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using KetPsi.Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace KetPsi.Mediator.Benchmarks;

/// <summary>
/// Intercepted <c>Send</c> calls with 0, 1 and 3 closed pipeline behaviors. Handlers and behaviors
/// are Scoped and resolved from one long-lived scope, as in a request-scoped web app.
/// </summary>
/// <remarks>
/// Runs in-process: BenchmarkDotNet's out-of-process toolchain rebuilds with an explicit platform,
/// which KetPsi.Mediator.csproj's <c>Configuration|Platform</c> conditions do not match.
/// </remarks>
[InProcess]
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
[HideColumns("Error", "StdDev", "Median", "RatioSD")]
public class PipelineBenchmarks
{
    private readonly Query0 _query0 = new(7);
    private readonly Query1 _query1 = new(7);
    private readonly Query3 _query3 = new(7);
    private readonly Command0 _command0 = new(7);
    private readonly Command1 _command1 = new(7);
    private readonly Command3 _command3 = new(7);

    private ServiceProvider _provider = null!;
    private IServiceScope _scope = null!;
    private IMediator _mediator = null!;

    [GlobalSetup]
    public void Setup()
    {
        var services = new ServiceCollection();
        services.AddMediatorHandlers();
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _mediator = _scope.ServiceProvider.GetRequiredService<IMediator>();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _scope.Dispose();
        _provider.Dispose();
    }

    [Benchmark(Baseline = true), BenchmarkCategory("Query")]
    public ValueTask<decimal> Query_0Behaviors() => _mediator.Send(_query0);

    [Benchmark, BenchmarkCategory("Query")]
    public ValueTask<decimal> Query_1Behavior() => _mediator.Send(_query1);

    [Benchmark, BenchmarkCategory("Query")]
    public ValueTask<decimal> Query_3Behaviors() => _mediator.Send(_query3);

    [Benchmark(Baseline = true), BenchmarkCategory("Command")]
    public ValueTask Command_0Behaviors() => _mediator.Send(_command0);

    [Benchmark, BenchmarkCategory("Command")]
    public ValueTask Command_1Behavior() => _mediator.Send(_command1);

    [Benchmark, BenchmarkCategory("Command")]
    public ValueTask Command_3Behaviors() => _mediator.Send(_command3);
}
