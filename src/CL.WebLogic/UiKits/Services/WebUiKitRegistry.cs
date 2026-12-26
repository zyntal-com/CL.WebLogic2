using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.UiKits.Models;

namespace CL.WebLogic.UiKits.Services;

/// <summary>
/// The UI kits and their handlers: the built-in <c>plain</c>, the application's (read when the registry is created, so an
/// invalid one stops startup) and those of plugins. Lock-free reads of an immutable snapshot; a name is never taken over.
/// </summary>
public sealed class WebUiKitRegistry
{
    /// <summary>The built-in kit.</summary>
    public const string Plain = "plain";

    private static readonly object Application = new();
    private readonly Lock _lock = new();
    private readonly WebLogicConfigHolder _config;
    private readonly IWebLogicContext? _context;
    private State _state;
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    /// <summary>Creates the registry with the application's kits and handlers.</summary>
    /// <exception cref="WebUiKitException">A kit is not valid.</exception>
    public WebUiKitRegistry(IEnumerable<WebUiKitSource> kits, IEnumerable<IWebUiKitHandler> handlers, WebLogicConfigHolder config, IWebLogicContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(kits);
        ArgumentNullException.ThrowIfNull(handlers);
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _context = context;

        var problems = new List<WebUiKitException>();
        var documents = new Dictionary<string, WebUiKitDocument>(StringComparer.Ordinal);
        foreach (var source in kits.Prepend(WebUiKitSource.Resource(typeof(WebUiKitRegistry).Assembly, "CL.WebLogic.UiKits.plain.uikit.json")))
        {
            try
            {
                var document = source.Read();
                if (!documents.TryAdd(document.Name, document))
                    throw new WebUiKitException(source.Name, [$"name: '{document.Name}' is already used by '{documents[document.Name].Source}'"]);
            }
            catch (WebUiKitException ex)
            {
                problems.Add(ex);
            }
        }

        // Resolved after all are read, so the order of registration does not matter.
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var document in documents.Values)
        {
            try
            {
                var chain = Chain(document, documents.GetValueOrDefault);
                entries[document.Name] = new Entry(document, Application, WebUiKitDocument.Build(chain), chain, []);
            }
            catch (WebUiKitException ex)
            {
                problems.Add(ex);
            }
        }
        if (problems.Count == 1)
            throw problems[0];
        if (problems.Count > 1)
            throw new WebUiKitException(string.Join("', '", problems.Select(p => p.KitSource)), [.. problems.SelectMany(p => p.Errors.Select(e => $"{p.KitSource}: {e}"))]);

        _state = new State(entries, []);
        foreach (var handler in handlers)
            AddHandler(handler, Application);
    }

    /// <summary>Raised when a kit is added or removed.</summary>
    public event Action? Changed;

    /// <summary>All kits.</summary>
    public IReadOnlyCollection<WebUiKit> Kits => [.. Volatile.Read(ref _state).Kits.Values.Select(k => k.Kit).OfType<WebUiKit>()];

    /// <summary>
    /// The site's kit (<c>UiKit</c> in the configuration). When it is gone (its plugin was unloaded, or a live
    /// configuration change named an unknown one), <c>plain</c> is used and the problem is logged once.
    /// </summary>
    public WebUiKit Current
    {
        get
        {
            var name = _config.Current.UiKit;
            if (Find(name) is { } kit)
                return kit;
            Report(name, Plain);
            return Find(Plain)!;
        }
    }

    /// <summary>A message when the configured kit is not registered; otherwise null.</summary>
    public string? Problem => Find(_config.Current.UiKit) is null
        ? $"UiKit '{_config.Current.UiKit}' is not registered. Registered kits: {Names()}. Add it with web.AddUiKit(...) or choose another." : null;

    /// <summary>A kit by name.</summary>
    public WebUiKit? Find(string? name) => name is not null && Volatile.Read(ref _state).Kits.TryGetValue(name, out var entry) ? entry.Kit : null;

    /// <summary>The kit called <paramref name="name"/>, or the site's when it is null.</summary>
    /// <exception cref="InvalidOperationException">There is no such kit.</exception>
    public WebUiKit Get(string? name) => name is null ? Current
        : Find(name) ?? throw new InvalidOperationException($"No UI kit named '{name}' is registered. Registered kits: {Names()}.");

    /// <summary>
    /// The kit a form asked for. A form is not worth a broken page: when the kit is gone (its plugin was unloaded while the
    /// page was open, or a name is misspelt), the site's kit is used and the problem is logged once.
    /// </summary>
    internal WebUiKit ForForm(string? name)
    {
        if (name is null || Find(name) is not { } kit)
        {
            kit = Current;
            if (name is not null)
                Report(name, kit.Name);
        }
        return kit;
    }

    private void Report(string name, string instead)
    {
        lock (_lock)
        {
            if (_reported.Count >= 100 || !_reported.Add(name))
                return;
        }
        _context?.Logger.Error($"UI kit '{name}' is not registered; '{instead}' is used until it is. Registered kits: {Names()}.");
    }

    /// <summary>The handlers of <paramref name="kit"/> and the kits it extends, nearest first.</summary>
    public IReadOnlyList<IWebUiKitHandler> HandlersOf(WebUiKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        var state = Volatile.Read(ref _state);
        var handlers = state.Handlers;
        // Names can be reused; a kit that was replaced or removed gets nobody else's handler.
        return handlers.Count == 0 || !state.Kits.TryGetValue(kit.Name, out var entry) || !ReferenceEquals(entry.Kit, kit) ? [] : [.. kit.Chain.Where(handlers.ContainsKey).Select(name => handlers[name].Handler)];
    }

    /// <summary>Adds a kit for <paramref name="owner"/>. A name in use is an error, whoever uses it.</summary>
    internal WebUiKit Add(WebUiKitDocument document, object owner)
    {
        WebUiKit kit;
        lock (_lock)
        {
            if (_state.Kits.TryGetValue(document.Name, out var existing))
                throw new InvalidOperationException($"UI kit '{document.Name}' is already registered (from '{existing.Document.Source}').");
            var chain = Chain(document, name => _state.Kits.GetValueOrDefault(name)?.Document);
            kit = WebUiKitDocument.Build(chain);
            var parents = chain.Skip(1).ToDictionary(d => d.Name, d => Identity(_state.Kits[d.Name].Owner), StringComparer.Ordinal);
            var kits = new Dictionary<string, Entry>(_state.Kits, StringComparer.Ordinal) { [document.Name] = new Entry(document, owner, kit, chain, parents) };
            Volatile.Write(ref _state, _state with { Kits = Refresh(kits) });
            _reported.Clear();
        }
        Changed?.Invoke();
        return kit;
    }

    /// <summary>
    /// Adds a handler. One per kit; only the application may add one to a kit it does not own, since a handler changes
    /// every form that uses the kit.
    /// </summary>
    internal void AddHandler(IWebUiKitHandler handler, object owner)
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_lock)
        {
            if (!_state.Kits.TryGetValue(handler.Kit, out var kit))
                throw new InvalidOperationException($"{handler.GetType().Name} is for UI kit '{handler.Kit}', which is not registered. Registered kits: {Names()}.");
            if (owner != Application && kit.Owner != owner)
                throw new InvalidOperationException($"{handler.GetType().Name} is for UI kit '{handler.Kit}', which another contributor registered. Extend it with a kit of your own.");
            if (_state.Handlers.TryGetValue(handler.Kit, out var existing))
                throw new InvalidOperationException($"UI kit '{handler.Kit}' already has the handler {existing.Handler.GetType().Name}.");
            Volatile.Write(ref _state, _state with { Handlers = new(_state.Handlers, StringComparer.Ordinal) { [handler.Kit] = new HandlerEntry(handler, owner) } });
        }
    }

    /// <summary>Removes everything <paramref name="owner"/> registered.</summary>
    internal void Remove(object owner)
    {
        lock (_lock)
        {
            Volatile.Write(ref _state, new State(
                Refresh(_state.Kits.Where(k => k.Value.Owner != owner).ToDictionary(StringComparer.Ordinal)),
                _state.Handlers.Where(h => h.Value.Owner != owner).ToDictionary(StringComparer.Ordinal)));
            _reported.Clear();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Follows a change of the kits: a kit whose base is gone is not available until the same contributor registers the
    /// base again (a reloaded plugin), and is then built from the new one. Someone else's kit of that name does not count.
    /// </summary>
    private static Dictionary<string, Entry> Refresh(Dictionary<string, Entry> kits)
    {
        foreach (var (name, entry) in kits.ToList())
        {
            if (entry.Document.Extends is null)
                continue;
            List<WebUiKitDocument>? chain;
            try
            {
                chain = Chain(entry.Document, parent => kits.GetValueOrDefault(parent)?.Document);
                if (chain.Skip(1).Any(d => entry.Parents.TryGetValue(d.Name, out var identity) ? !identity.Equals(Identity(kits[d.Name].Owner)) : kits[d.Name].Owner != Application))
                    chain = null;
            }
            catch (WebUiKitException)
            {
                chain = null;
            }
            if (chain is null)
                kits[name] = entry with { Kit = null };
            else if (entry.Kit is null || !chain.SequenceEqual(entry.Chain, ReferenceEqualityComparer.Instance))
                kits[name] = entry with { Kit = WebUiKitDocument.Build(chain), Chain = chain };
        }
        return kits;
    }

    /// <summary>Who an owner is across a reload: a plugin's id, since every load brings a new descriptor.</summary>
    private static object Identity(object owner) => owner is WebContributorDescriptor contributor ? contributor.Id : owner;

    private string Names() => string.Join(", ", Volatile.Read(ref _state).Kits.Where(k => k.Value.Kit is not null).Select(k => k.Key).Order(StringComparer.Ordinal));

    private static List<WebUiKitDocument> Chain(WebUiKitDocument document, Func<string, WebUiKitDocument?> find)
    {
        var chain = new List<WebUiKitDocument> { document };
        while (chain[^1].Extends is { } parent)
        {
            var path = string.Join(" → ", chain.Select(c => c.Name)) + " → " + parent;
            if (chain.Any(c => c.Name == parent))
                throw new WebUiKitException(document.Source, [$"extends: goes in a circle ({path})"]);
            if (chain.Count >= WebUiKitRules.MaxChain)
                throw new WebUiKitException(document.Source, [$"extends: is more than {WebUiKitRules.MaxChain} kits deep ({path})"]);
            chain.Add(find(parent) ?? throw new WebUiKitException(document.Source, [$"extends: the kit '{parent}' is not registered ({path})"]));
        }
        return chain;
    }

    /// <param name="Document">The kit's own file.</param>
    /// <param name="Owner">Who registered it.</param>
    /// <param name="Kit">The kit, or null while a kit it extends is missing.</param>
    /// <param name="Chain">The files it was built from.</param>
    /// <param name="Parents">Who owned the kits it extends when it was registered (none for the application's: those cannot go).</param>
    private sealed record Entry(WebUiKitDocument Document, object Owner, WebUiKit? Kit, IReadOnlyList<WebUiKitDocument> Chain, Dictionary<string, object> Parents);

    private sealed record HandlerEntry(IWebUiKitHandler Handler, object Owner);

    private sealed record State(Dictionary<string, Entry> Kits, Dictionary<string, HandlerEntry> Handlers);
}
