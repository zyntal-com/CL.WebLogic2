using CL.WebLogic.Templates.Escaping;

namespace CL.WebLogic.Templates.Parsing;

/// <summary>
/// A small HTML tokenizer state machine fed with the template's literal text. It knows, at any
/// point, whether the next template value lands in element text, a quoted attribute (and which
/// one), a tag body, a script or style element, or a comment — enough to pick the encoder.
/// <para>
/// After an <c>{if}</c> or <c>{switch}</c> whose branches leave the markup in different places
/// (<c>&lt;input {if:x}checked{/if} …&gt;</c>), the tracker follows every resulting position until they
/// agree again. A value or directive written while they still disagree is a parse error.
/// </para>
/// </summary>
internal sealed class HtmlContextTracker
{
    private List<HtmlMarkupState> _states = [new HtmlMarkupState()];

    /// <summary>The encoding context for a value written at the current position (see <see cref="Ambiguous"/>).</summary>
    public TemplateEncodingContext Current => _states[0].Current;

    /// <summary>True inside a '…' or "…" string literal of a script element.</summary>
    public bool InScriptString => _states[0].InScriptString;

    /// <summary>True inside a `…` template literal of a script element, where <c>${…}</c> is code.</summary>
    public bool InScriptTemplateLiteral => _states[0].InScriptTemplateLiteral;

    /// <summary>True when the position is in element text (not in a tag, comment or raw-text element) on every branch.</summary>
    public bool InText => _states.TrueForAll(s => s.InText);

    /// <summary>How many different positions earlier branches left the markup in (1 when they agree).</summary>
    public int Positions => _states.Count;

    /// <summary>
    /// True when earlier branches left the markup in positions that would encode a value differently;
    /// <see cref="Current"/> is then not meaningful.
    /// </summary>
    public bool Ambiguous
    {
        get
        {
            var first = _states[0];
            for (var i = 1; i < _states.Count; i++)
            {
                var other = _states[i];
                if (other.Current != first.Current || other.InScriptString != first.InScriptString || other.InScriptTemplateLiteral != first.InScriptTemplateLiteral)
                    return true;
            }
            return false;
        }
    }

    /// <summary>Advances the state machine over literal template text.</summary>
    public void Feed(string text)
    {
        foreach (var state in _states)
            state.Feed(text);
        if (_states.Count > 1)
            _states = Distinct(_states);
    }

    /// <summary>The current position, to <see cref="Restore"/> or compare with later.</summary>
    public Snapshot Save() => new([.. _states.Select(s => s.Clone())]);

    /// <summary>Goes back to <paramref name="snapshot"/>.</summary>
    public void Restore(Snapshot snapshot) => _states = [.. snapshot.States.Select(s => s.Clone())];

    /// <summary>Continues from every position in <paramref name="snapshots"/> (the ends of a block's branches).</summary>
    public void Join(IEnumerable<Snapshot> snapshots) =>
        _states = Distinct([.. snapshots.SelectMany(s => s.States).Select(s => s.Clone())]);

    /// <summary>True when the current position behaves exactly like <paramref name="snapshot"/>.</summary>
    public bool Matches(Snapshot snapshot) =>
        _states.TrueForAll(s => snapshot.States.Any(s.SameAs)) && snapshot.States.All(s => _states.Exists(s.SameAs));

    private static List<HtmlMarkupState> Distinct(List<HtmlMarkupState> states)
    {
        var distinct = new List<HtmlMarkupState>(states.Count);
        foreach (var state in states)
        {
            if (!distinct.Exists(state.SameAs))
                distinct.Add(state);
        }
        return distinct;
    }

    /// <summary>A saved tracker position.</summary>
    internal sealed class Snapshot
    {
        internal Snapshot(IReadOnlyList<HtmlMarkupState> states) => States = states;

        internal IReadOnlyList<HtmlMarkupState> States { get; }
    }
}
