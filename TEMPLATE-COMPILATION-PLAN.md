# Build-time template compilation plan

Status: implementation underway after the user chose to proceed with an optional compiler.
The benchmark results and current measurements are in `TEMPLATE-COMPILATION-RESULTS.md`.

## Decision after investigation

**Original benchmark recommendation:** do not commit to a new page compiler for speed alone.
The user subsequently chose to implement the optional compiler. WebLogic already owns a closure compiler.
The corrected exploratory benchmark in `TEMPLATE-COMPILATION-RESULTS.md` found that
straight-line code still using `TemplateOps` was close to closure performance, while a
hand-specialized page was substantially faster but omitted required semantics. Therefore
first build a semantics-correct prototype and compare it with improvements shared by the
existing engines. A generator is justified only if its measured benefit survives those
comparisons or there is a separately approved deployment need.

This decision supersedes any suggestion below that the build-time generator should be
implemented unconditionally. Milestones 1–6 describe the complete implementation if
the decision gate passes; the investigation and gates immediately below come first.

### What the code reveals

- `TemplateValueResolver.Resolve` dispatches by scope; model and bare selectors fall back
  to globals when the model result is null. Dictionaries, case-insensitive public-property
  lookup, missing properties and null intermediate values are part of current behavior.
- `TemplatePathWalker.Resolve` splits paths per lookup and caches `PropertyInfo` by type.
  Direct typed access changes behavior for unknown/runtime types unless guarded and backed
  by the generic path. Cached accessors must not prevent plugin assemblies unloading.
- `TemplateValues.AsItems` materializes enumerables, including lists, before iteration.
  That snapshot and item count affect loop metadata, mutations and single-use enumerables.
  `ForeachAsync` also maintains aliases, current item, nested loop state, cancellation and
  restoration on exceptions. Replacing it with a plain `foreach` is not equivalent.
- `TemplateEncoder` treats HTML text, attributes, URLs, CSS and script differently; URL
  scheme checks and safe `WebHtml`/`EncodedValue` handling must remain intact. Allocation
  reductions cannot bypass these rules or alter their output.
- The sample's typed prototype simultaneously bypasses several of these operations. Its
  result is an upper-bound experiment for that fixture, not an estimate of a compliant
  typed compiler. Its single output equality check does not cover edge cases.
- Theme files and contributed templates can change after build; models, filters, widgets,
  layouts and partials are resolved dynamically. Template source alone does not declare a
  model type, so emitting direct property access requires an explicit app-provided type
  contract and guarded fallback. It cannot be inferred safely for arbitrary themes.

### Investigation and decision gates

1. **Reproducible baseline.** Add a small repository-owned, dependency-free benchmark
   harness, separate from normal tests. Assert the actual selected engine and parity before
   timing. Measure page-only and full renderer, cold and warm, with randomized or rotated
   engine order, multiple process runs, medians and spread. Record runtime, hardware, GC,
   allocations, and commands. Include small/static, model-heavy, nested loops, dictionaries,
   async partials/widgets and actual sample themes. Measure the existing closure engine and
   corrected generated and typed prototypes; retain the exploratory report as context.
2. **Attribute costs.** Profile CPU and allocations. Independently benchmark pre-split paths,
   model access, enumerable snapshotting, loop state, filter dispatch and encoding. Change
   one factor at a time; compare against the same baseline. Verify model-null/global fallback,
   all encoding contexts and cancellation before timing. Do not infer allocation sources from
   aggregate bytes.
3. **Shared-engine prototype.** Trial pre-parsed selector segments and allocation-aware
   output encoding behind existing operations. Only optimize enumeration when snapshot,
   ordering, count and mutation behavior remain equivalent. Keep changes small and reversible;
   compare golden output and edge cases against the unmodified baseline. Do not introduce
   `Reflection.Emit`, strong type-keyed caches or third-party dependencies.
4. **Typed prototype.** Independently trial explicit model-type registration with guarded
   access and fallback. Route filter, encoding, condition, loop and cancellation semantics
   through shared operations. Handle nulls, case-insensitive names, dictionaries, globals,
   model subtypes and plugin unload; if a guard cannot prove equivalence, use generic
   resolution. Do not claim the handwritten prototype's result as achievable.
5. **Real application measurement.** Load-test representative sample pages through Kestrel,
   including auth and a realistic widget/data path, with concurrency and warmup. Record
   throughput, p50/p95/p99 latency, CPU and allocations. Measure cached and uncached page
   paths separately; do not bypass `WebLogicOutputCachePolicy` or endpoint security.
6. **Go/no-go review.** Compare the best semantics-correct prototype against the improved
   closure engine, not just the original. Propose a generator only if it shows a repeatable,
   material benefit in representative end-to-end work, or if an explicit source-free or
   build-validation requirement justifies its cost. Record raw results, complexity, build
   and package costs, and the decision. If it fails, ship only separately justified shared
   optimizations and stop; do not build milestones 2–6 merely to complete this plan.

### Compiler architecture if the gate passes

Build an **optional in-house template-to-C# compiler**, not a native machine-code compiler.
It consumes the same AST and emits SDK-compiled C# under `obj/`. Keep the current closure
engine as the default and runtime fallback. Use explicit app registrations to map template
identities to model types; generated typed access is valid only when a runtime guard verifies
the expected type and matching template source. Otherwise resolve generically. Templates
without a type registration remain fully dynamic. The compiler must never embed app policy,
storage choices, untrusted executable C# or model values.

Prefer specialization inside shared semantic helpers where possible: the template rule
requires execution semantics to reside in `TemplateOps`, so a generated direct-access
shortcut cannot independently redefine null fallback, truthiness, filters or loop behavior.
Design and review any new shared helper contract before emitting calls to it. A typed model
registration is an optional application contract, not a new requirement for theme authors.

The tool compiles linked copies of the same parser and AST source files into its own assembly;
there is one source of truth and no project-reference cycle or runtime dependency on the tool.
Package consumers use a versioned .NET tool and the core package's opt-in build target. The
loader checks the generated format and both normalized and exact source hashes before use.

## Objective

Compile shipped theme pages into C# rendering methods at build time while preserving the existing
theme syntax, overrides, layouts, partials, widgets, forms, security and live theme updates.
Use the normal .NET SDK to compile the generated source. Keep closure compilation available for
templates supplied or changed at runtime. Assess Native AOT separately after this works.

## Current foundation

- `Templates/Rendering/ClosureTemplateCompiler.cs` already compiles parsed templates into cached
  delegate trees. This is not per-page C# or native code generation.
- `Theming/Services/ThemeTemplateLoader.cs` selects closure/interpreter engines, resolves theme
  files before plugin contributions, and caches using file metadata and source hashes.
- `Templates/Rendering/WebTemplateRenderer.cs` composes bodies, sections and layouts.
- `Templates/Rendering/TemplateOps.cs` owns shared execution semantics.
- `Templates/Rendering/TemplatePathWalker.cs` uses reflection for arbitrary model properties.
- `docs/guides/templates.md` documents the current engines; golden tests compare their output.

The new engine must extend these boundaries rather than introduce a second theme language.
All names and configuration options below are proposals until implementation confirms the API.

## Design decisions

1. Add an opt-in build tool under `tools/CL.WebLogic.TemplateCompiler`. It emits deterministic
   `.g.cs` files under `obj/`; generated output is never committed.
2. Do not add Roslyn or other third-party packages. The tool writes C# source and the SDK compiles
   it. Establish a dependency graph that lets the tool reuse the real parser without creating a
   core/tool build cycle; do not copy the parser or semantics into the tool.
3. Generated methods produce the existing `CompiledTemplate` shape and dispatch semantic work
   through `TemplateOps`. Literal output and sequencing can be emitted directly. Do not initially
   specialize model access or duplicate filter, condition, encoding or authorization logic.
4. Register generated providers explicitly through DI. No assembly scanning, service locator,
   global mutable registry, runtime C# compilation or dynamic assembly loading is required.
5. Keep layout and partial resolution at runtime through the loader. Inlining another template
   would bypass overrides and require dependency invalidation; it is outside the initial scope.
6. Generated templates are trusted application code. Template text remains data: escape every
   generated literal correctly, generate identifiers independently of template content, and never
   accept embedded C# from a template.
7. Preserve existing defaults. Applications enable generated templates deliberately; absence of
   generated entries must not change current closure/interpreter behavior.

## Milestone 1: baseline and integration contract

- Inspect root and scoped guidance, existing build targets, package conventions and theme lifecycle.
- Map all AST nodes, parser encoding contexts, `TemplateOps` entry points, cancellation behavior,
  template contribution changes, theme switches and cache invalidation.
- Measure cold load, warm render, allocations and output size for small pages, nested layouts,
  loops, partials, widgets and forms using repository-compatible tooling without new packages.
- Define an app-supplied compiled-template provider contract and precedence rules. Separate build
  artifact lookup from runtime `ITemplateCompiler.Compile`, which accepts source ASTs.
- Specify manifest fields: normalized path, theme or contribution identity, source hash, generator
  format version and runtime compatibility version. Reject ambiguous duplicate registrations.
- Decide how the build tool consumes the parser for both project and package builds. Validate this
  with a minimal build before expanding the emitter.

Exit: reviewed contract, reproducible baseline and a working build dependency prototype.

## Milestone 2: complete C# emitter

- Parse using the existing parser, preserving its unsafe-position errors and source diagnostics.
- Emit body and section methods plus layout metadata for every supported AST node.
- Reuse `TemplateOps` for values, filters, conditions, loops, CSRF, authorization, assets,
  localization, partials, widgets and forms. Preserve evaluation order and asynchronous behavior.
- Preserve cancellation, render-depth protections and exception context; library awaits use
  `ConfigureAwait(false)`.
- Fail the build on unsupported nodes rather than silently emitting empty output.
- Produce stable output across repeated builds, with useful template-path diagnostics and no
  timestamps or machine-specific absolute paths in generated artifacts.
- Bound generated method/file size by splitting large templates into focused helper methods;
  honor repository organization and size rules.

Exit: emitted source compiles and all supported constructs match existing engine output.

## Milestone 3: theme loader integration

Support two explicit deployment policies through the same rendering contracts:

- **Editable themes:** resolve the effective source using existing theme-before-plugin precedence.
  Use generated code only when identity, source hash and compatibility match; otherwise use closure
  compilation. Reuse existing change-check intervals so hashing is not added to every request.
- **Published immutable themes:** allow manifest-backed lookup without deployed source files.
  Define missing-template behavior explicitly and report missing required artifacts clearly.
  Changes to compiled pages require a rebuild and deployment in this policy.

Implementation requirements:

- Make `Exists` and `LoadAsync` agree, including source-free artifacts.
- Invalidate on theme switches, edits, deletion, contribution replacement/removal and config reload.
- A deleted editable theme override must reveal the current plugin fallback, never resurrect a
  stale compiled override. Source-free artifacts are eligible only under the explicit policy.
- Scope cache/provider identity to the selected theme and contribution owner; paths alone are
  insufficient when themes share page names.
- Keep dynamically contributed templates on the existing engine unless a matching provider exists.
- Prevent providers and caches from retaining unloaded plugins. Assess new caches under
  `IWebNodeLocalStore` and `ClusterReadinessCheck` rules.
- Preserve explicit interpreter selection for diagnostics and parity checks.
- Expose useful engine selection/fallback diagnostics without logging model values or secrets.

Exit: theme changes and overrides behave identically with generated compilation enabled.

## Milestone 4: build and package integration

- Add incremental MSBuild inputs/outputs for templates, generator version and compilation settings.
  Handle deleted/renamed templates and remove stale generated artifacts safely under `obj/`.
- Compile emitted files into the consuming application or plugin assembly before its C# compile.
- Support multiple themes, deterministic identifiers, cross-platform paths and parallel builds.
- Define explicit include/exclude inputs and actionable diagnostics for missing templates.
- Keep the generator out of runtime references. Decide build-tool packaging and delivery explicitly,
  following signing and dependency restrictions; do not create a runtime dependency on the tool.
- Verify both default project references and `-p:WebLogicFromPackage=true` from a clean checkout,
  without the local CodeLogic feed (`-p:CodeLogicLocal=false`).
- Enable one sample first, then exercise plugin templates and source-free publishing separately.

Exit: clean project/package builds and Docker publishing work without manual generation steps.

## Milestone 5: correctness, security and performance gates

- Extend golden parity tests to compiled generated methods, closure and interpreter engines.
  Compile and execute actual generated source; string assertions on emitted code are insufficient.
- Cover all directives, nested layouts/sections, relative partial paths, loops, async suspension,
  cancellation, Unicode, literal escaping, malformed syntax and large templates.
- Cover HTML/attribute/URL encoding, raw-value policy, CSRF and authorization behavior. Existing
  expected output must remain unchanged unless a separate deliberate behavior change is approved.
- Add loader regressions for matching/stale hashes, missing/deleted files, override precedence,
  theme switching, plugin lifecycle, policy changes and concurrent loads/invalidation.
- Test clean/incremental builds, template deletion and source-free output from installed packages.
- Exercise a real Kestrel sample with generated pages and extend `samples/docker/smoke.py` for the
  demonstrated flow. Keep all state and writable plugin handling consistent with sample rules.
- Repeat the baseline workload and report cold/warm latency, allocations, build time and artifact
  size. Separate rendering cost from widget/database/network cost; claim no speedup without data.

Exit: parity and integration checks pass; measured benefits justify shipping the optional engine.
If warm rendering does not improve, document any startup or deployment benefit honestly and
reconsider further optimization before increasing complexity.

## Milestone 6: documentation and rollout

- Update `docs/guides/templates.md` with enabling compilation, build inputs, deployment policies,
  fallback diagnostics and troubleshooting.
- Update theme/plugin guides and scenarios as applicable; verify snippets against the final API.
- Record security and deployment trade-offs in `docs/guides/security-model.md` under Known limits.
- Document that generated C# still renders dynamic request data; this is not static HTML export.
- Ship opt-in first. Changing the default requires measured evidence and a separate decision.

## Milestone 7: separate Native AOT feasibility gate

Generated C# does not establish Native AOT compatibility for WebLogic or CodeLogic dependencies.
After the generated path is stable:

1. Publish a minimal representative host with Native AOT on the target .NET version and supported
   build platform. Record trimming/AOT warnings and runtime failures rather than suppressing them.
2. Audit CodeLogic hosting, DI, serialization, forms, model reflection and plugin discovery/loading.
3. Address `TemplatePathWalker` model-property access through explicit preservation or generated
   accessors behind shared semantics; dictionaries may be useful for an initial constrained host.
4. Define a build-time registered plugin profile if required. Native AOT cannot dynamically load
   new managed plugin assemblies. Do not remove normal-host plugin capabilities to achieve AOT.
5. Verify a representative authenticated page, forms, widgets and theme rendering end to end.
   Test runtime template fallback separately: delegate construction is not itself runtime code
   generation, but all called services and model access must still be AOT-compatible.
6. Compare publish size, startup, memory and throughput with the ordinary .NET host. Decide whether
   to offer a constrained AOT profile, defer it, or pursue another measured deployment option.

Native AOT reference: https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/
Its restrictions include dynamic assembly loading and runtime code generation.

Exit: a documented compatibility matrix and reproducible publish/run results. No general AOT
support claim until the supported profile and dependencies have passed those checks.

## Delivery order

Use separate reviewable changes for the contract/build prototype, emitter, loader integration,
packaging/sample integration, and documentation/performance results. Include relevant tests with
each change rather than postponing them to the final milestone. Keep the AOT investigation
independent so it cannot block a useful compiled-template release.

The first implementation target is one real theme page rendered through generated C#, the existing
renderer and the existing layout loader, with byte-for-byte parity against closure compilation.
