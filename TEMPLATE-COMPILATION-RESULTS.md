# Template compilation benchmark review

Tested 2026-11-14 on the local Windows machine, Release/net11.0.

## Benchmark defect

Claude's original `OverrideLoader` compares the requested path with `templates/page`.
`WebTemplateRenderer` normalizes that request to `templates/page.html`. Consequently,
both purported generated cases execute the fallback closure template instead.
Their identical output therefore did not prove the generated implementations ran.

Copied the supplied benchmark into `artifacts/template-bench`, normalized the override
path in both loader methods, changed output parity checks to throw on mismatch, and
printed all timing rounds. No production code changed. The typed case's distinct
allocation count and timings now also demonstrate that the override takes effect.

## Results

Two independent process runs, each with 20,000 warmup renders per engine and seven
rounds of 50,000 renders. All implementations produced identical 3,198-character output.
The table uses the median round, rather than the original benchmark's minimum.

| Engine | Run 1 median microseconds | Run 2 median microseconds | Allocated bytes/render |
| --- | ---: | ---: | ---: |
| Interpreter | 15.71 | 15.20 | 31,424 |
| Closure | 14.57 | 14.09 | 23,432 |
| Hand-written generated equivalent | 14.48 | 13.94 | 24,424 |
| Hand-written typed specialization | 5.75 | 5.62 | 17,744 |

Allocation figures use the original harness's best round and process-wide allocation
counter. Generated dispatch alone improved median time by about 0.6–1.1%, while
allocating 992 additional bytes per render in this prototype. Typed specialization
reduced median time by about 60% and allocations by about 24% versus closure.

Warm-JIT parsing plus closure compilation of all three templates took 31.0–31.1
microseconds. This excludes source file I/O and is not a cold process startup test.
Dotted property lookup measured 77–81 ns in the supplied isolated loop.

## Interpretation and limits

The simple generator described in the plan still has no demonstrated material speed
benefit on this workload. However, the claim that typed specialization also has no
benefit is invalid: the original benchmark never exercised it.

The typed case is not a production-equivalent engine. It bypasses `TemplateOps.ForeachAsync`,
including cancellation checks, alias/current-item/loop state management, as well as
generic property resolution and condition evaluation. It preserves this fixture's output,
not all template semantics. The 60% result is not attributable to reflection alone and
cannot be promised for a compliant implementation.

Only the page body is replaced; layouts and partials still use closure compilation in
the generated cases. Tests use an in-memory loader, fixed execution order, one fixture,
and synchronous work. No HTTP throughput, filesystem theme loading, database/widget
latency, concurrency, true generator build, or Native AOT publish was measured.
Run-to-run drift is visible. These are exploratory measurements, not statistical proof.

## Implemented compiler: exploratory check

After selector paths were pre-split and the compiler was implemented, the same local
fixture was rerun once using a page emitted by the actual compiler (layouts and partials
still used closure compilation). The median of seven rounds was 11.66 microseconds for
closure and 10.96 microseconds for generated code. The allocation counter reported
18,504 and 19,496 bytes/render respectively. This fixed-order microbenchmark is not an
end-to-end throughput result; it suggests a modest warm-render improvement for this
fixture while increasing allocation, not a general or user-visible speed guarantee.

The StarterWebsite was also measured in two local Docker containers built from the same
source, with compilation enabled in one and disabled at build time in the other. The
repository load tool used 12 workers against each container sequentially. Global rate
limiting was disabled in both isolated test containers to prevent 429 responses; all
measured responses below were HTTP 200. This was a short local comparison, not a
capacity test or a security-equivalent production benchmark.

| Route and build | Requests/second | p50 | p95 | p99 |
| --- | ---: | ---: | ---: | ---: |
| `/`, compiled, 8 seconds | 13,545 | 0.84 ms | 1.29 ms | 1.90 ms |
| `/`, closure, 8 seconds | 13,608 | 0.84 ms | 1.29 ms | 1.89 ms |
| `/`, closure, 5 seconds | 14,625 | 0.77 ms | 1.22 ms | 1.74 ms |
| `/`, compiled, 5 seconds | 14,623 | 0.77 ms | 1.21 ms | 1.70 ms |
| `/cache`, compiled, 5 seconds | 14,918 | 0.75 ms | 1.19 ms | 1.88 ms |
| `/cache`, closure, 5 seconds | 14,910 | 0.76 ms | 1.18 ms | 1.83 ms |

The home route renders normally; `/cache` uses the sample's output-cache policy after
warmup. No meaningful difference is evident in this experiment. Results include the
host, container networking, middleware and sample application work, and will vary by
hardware and workload.

## Recommendation

Keep full generator implementation gated on evidence. Profile generic value resolution,
loop setup and allocations before choosing targeted changes. A future specialization
experiment must retain cancellation and all shared semantics. Follow that with mixed-order
benchmarks on several page shapes and an end-to-end sample load test before claiming a
user-visible speed improvement. Native AOT remains a separate feasibility investigation.

## Reproduction

The local experimental copy is under ignored `artifacts/template-bench` (not a shipped tool).
From that directory:

```powershell
dotnet build bench.csproj -c Release --nologo -v quiet
dotnet bin/Release/net11.0/bench.dll
```

Original input: the user-supplied Claude scratchpad `bench/Program.cs`, `bench.csproj`
and `page.html`. The experimental copy retains its absolute project reference and is
intended for reproduction on this workspace, not as a portable benchmark suite.

## Allocation experiments, 15 November 2026

Retained changes:
- No-layout render path: 200 fewer bytes/render in the no-layout variant (16,968 to 16,768).
  Seven-round medians were 11.32 and 11.17 microseconds in the earlier local comparison.
- Argument-free partial: 80 fewer bytes/render in the full 3,198-character fixture
  (18,504 to 18,424). Interpreter and closure output matched.
- CSS sanitization: accepted values are validated without copying. A 100,000-call check
  of `rgb(10, 20, 30)` measured zero allocated bytes per call after the change.

Warm full-page timings varied substantially between runs (baseline median 12.08 microseconds;
subsequent medians 12.22, 14.74 and 14.61). No CPU-time or HTTP-throughput improvement is claimed.
Allocation figures retain the harness's process-wide/best-round limitations.

Path normalization fast path was tried and removed: no measured benefit on the fixture.
Loop-state reuse was not implemented because public immutable loop objects can be retained by
custom filters; replacing collection snapshots with direct enumeration also changes mutation
semantics. Cached typed getters and generated specialization were reviewed but not prototyped:
they need dedicated unloadability/AOT and full-semantic validation. Direct streaming encoding
was not implemented; it needs an allocation-free destination adapter and encoding parity tests.
No CPU/allocation stack profile or new HTTP load comparison was completed. Docker was available
but no existing benchmark containers were running. These remain follow-up investigations, not
validated optimizations. Cold startup and generator build cost remain unmeasured.
