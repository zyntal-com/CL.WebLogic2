# UTF-8 rendering experiment

Run from the repository root:

```powershell
dotnet build tools/CL.WebLogic.Utf8Experiment -c Release
dotnet tools/CL.WebLogic.Utf8Experiment/bin/Release/net11.0/CL.WebLogic.Utf8Experiment.dll --verify-only
dotnet tools/CL.WebLogic.Utf8Experiment/bin/Release/net11.0/CL.WebLogic.Utf8Experiment.dll
```

This is an unpacked, single-worker experiment. It is not registered with the toolkit or samples.
It uses the existing parser, filters, encoding, conditions and foreach operations. Literal HTML
is converted to UTF-8 once when the plan is constructed; dynamic tokens pass through
`TemplateOps.WriteValue`, then a bounded stack/pooled character buffer into UTF-8.
The typed mode adds handwritten getters for this fixture's known model, with generic fallback.
The control compiler uses those same getters with character output and the existing response writer.
The plan uses delegates prepared at startup, not emitted native code or a build-time generator.

## Measurements, 15 November 2026

Windows, Release/net11.0, two independent process runs. Each case gets 10,000 warmup
iterations, then nine rotating-order rounds of 20,000 iterations. Values below are medians.
Allocation uses the process-wide counter per round. The fixture contains one page, one layout,
one argument-free partial, 20 model objects, nested properties, filtering, conditional output,
loop metadata and Unicode/HTML-sensitive text. Output is 2,185 UTF-8 bytes.

| Renderer plus response write | Run 1 microseconds | Run 2 microseconds | Bytes/render |
| --- | ---: | ---: | ---: |
| Existing closure | 12.381 | 12.737 | 10,712 |
| Typed character control | 11.927 | 9.786 | 11,512 |
| Generic UTF-8 | 12.732 | 12.118 | 8,824 |
| Typed UTF-8 | 10.041 | 9.441 | 9,624 |

Typed UTF-8 took 19–26% less time and allocated about 10% less than closure in this fixture.
Generic UTF-8 reduced allocations about 18%, but its timing did not consistently improve.
The typed character control varies substantially: these results do not isolate a stable
CPU benefit attributable specifically to UTF-8. They do justify further specialization work.

Both sides write through `PipeWriter.Create(Stream.Null)`, with the baseline using
`RenderBufferedAsync` and `RenderedTemplate.WriteToAsync`. This measures rendering and response
byte preparation, not Kestrel, sockets, TLS, middleware, compression or HTTP throughput.
Process-wide allocation counters and drift limit precision. Full raw rounds are in
`results-run1.txt` and `results-run2.txt`.

## Verification and boundaries

The executable throws on output mismatch. It checks the prototype and typed character control
against existing closure output for 0, 1, 20 and 100 posts; the baseline response writer's bytes
are also checked. UTF-8 modes must observe an already-cancelled token. The shared foreach
operation retains iteration cancellation, collection snapshot and loop/alias restoration.
The existing unit suite also passed: 782 tests.

This is deliberately a restricted fixture experiment, not a semantically complete replacement.
It supports literals, tokens, if, foreach, one layout and argument-free partials. It does not
implement arbitrary include graphs, recursion guards, parameterized partials, layout sections,
request-aware template-path transitions, asynchronous widgets or a runtime override loader.
Body runs before layout, and both stay buffered before any response write.
Buffers and scratch builders are reused per single worker, similar in purpose to the baseline's
pooled builders, but the prototype must not be shared concurrently. A production version would
need per-render rented state and full contract/golden/integration coverage.

## Native AOT host test

```powershell
dotnet publish samples/StarterWebsite/StarterWebsite.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/aot-starter-experiment
```

Publish completed with trimming/AOT warnings in WebLogic, CodeLogic, the sample and build tools.
Running the published StarterWebsite failed before serving HTTP:

> First-run scaffold failed: Reflection-based serialization has been disabled for this application.

Consequently there is no working Native AOT host performance measurement. The UTF-8 results
above ran under the normal JIT. Fixing AOT requires an audit of serialization metadata,
reflection, DI annotations and plugin discovery across the dependency graph; suppressing
warnings would not establish compatibility. No production AOT configuration was added.
