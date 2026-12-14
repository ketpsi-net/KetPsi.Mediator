# KetPsi.Mediator.Benchmarks

BenchmarkDotNet benchmarks for intercepted `IMediator.Send` calls with 0, 1 and 3 closed pipeline behaviors, for a query and a void command. Handlers and behaviors are registered by the generated `AddMediatorHandlers()` (Scoped) and resolved from one long-lived scope, as in a request-scoped web app. Handlers and behaviors complete synchronously, so the numbers measure the mediator itself.

## Running

```bash
dotnet run -c Release --project benchmarks/KetPsi.Mediator.Benchmarks -- --filter '*'
```

The benchmarks run in-process (`[InProcess]`). BenchmarkDotNet's default out-of-process toolchain rebuilds the project with an explicit platform. `KetPsi.Mediator.csproj` only references `KetPsi.Mediator.Abstractions` under `Release|AnyCPU` or `Debug|AnyCPU`, so that rebuild fails.

In `Release`, `KetPsi.Mediator` resolves `KetPsi.Mediator.Abstractions` from NuGet at the `version.props` version (see `CLAUDE.md`), so that package version must exist on the feed.

## Results: pipeline-state rewrite of `PipelineExecutor`

BenchmarkDotNet 0.15.8, .NET 10.0.16 x64 RyuJIT, 12th Gen Intel Core i7-12700, Windows 11, `InProcessEmitToolchain`. "Before" is the `PipelineExecutor` shipped in 3.0.0; "after" is the per-call pipeline-state object with position-bound `next` delegates.

| Benchmark | Before: mean | Before: allocated | After: mean | After: allocated |
|---|---:|---:|---:|---:|
| Query, 0 behaviors | 50.97 ns | 0 B | 50.57 ns | 0 B |
| Query, 1 behavior | 106.02 ns | 272 B | **94.41 ns** | **112 B** |
| Query, 3 behaviors | 128.67 ns | 480 B | **121.92 ns** | **240 B** |
| Void command, 0 behaviors | 42.62 ns | 0 B | 42.38 ns | 0 B |
| Void command, 1 behavior | 122.59 ns | 296 B | **82.42 ns** | **112 B** |
| Void command, 3 behaviors | 144.83 ns | 504 B | **116.43 ns** | **240 B** |

The no-behavior path is unchanged: zero allocations, with the handler called directly.

### Where the allocations go now

With behaviors, a call allocates:

- one pipeline-state object (request, cancellation token, handler interface, behavior list): 48 B;
- one `RequestHandlerDelegate<TResponse>` per behavior: 64 B each.

That is 112 B for one behavior plus 64 B for each additional behavior. Previously a call allocated a `Func<,,>` for the handler, a capture closure, an innermost delegate, and a closure plus a delegate per behavior (272 B for one behavior, +104 B each). The void-command path also allocated async state machines, which it no longer does unless something completes asynchronously.

Each behavior's `next` is bound to its own position, so a behavior that calls `next()` more than once (for example a retry behavior) re-runs exactly the downstream behaviors and handler. Removing the per-behavior delegate would need `RequestHandlerDelegate<TResponse>` to take `(request, cancellationToken)` so one composed pipeline could be cached and reused. That is a breaking API change, left for a future major version.
