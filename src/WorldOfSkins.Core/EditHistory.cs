namespace WorldOfSkins.Core;

/// <summary>
/// Earlier and later states of a value, for undo and redo. A state is stored before each change; states are
/// never altered after they are stored.
/// </summary>
public sealed class EditHistory<T>(int limit = 100)
{
    private readonly List<T> _undo = [];
    private readonly List<T> _redo = [];
    private string? _group;
    private long _groupTime;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Stores the state before a change. Changes that follow each other with the same group name count as one:
    /// only the state before the first of them is stored.
    /// </summary>
    /// <param name="group">Name shared by the changes of one gesture, or null for a change on its own.</param>
    /// <param name="now">Time of the change in milliseconds.</param>
    /// <param name="window">Longest pause between two changes of a group, in milliseconds. Zero for no limit.</param>
    public void Record(T before, string? group = null, long now = 0, long window = 0)
    {
        bool joins = group is not null && group == _group && (window <= 0 || now - _groupTime <= window);
        _group = group;
        _groupTime = now;
        if (joins) return;
        _undo.Add(before);
        if (_undo.Count > limit) _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Ends the current group: the next change is stored even when it has the same group name.</summary>
    public void Seal() => _group = null;

    /// <summary>Returns the state before the last change and keeps <paramref name="current"/> for redo.</summary>
    public bool TryUndo(T current, out T state) => Step(_undo, _redo, current, out state);

    /// <summary>Returns the state an undo replaced and keeps <paramref name="current"/> for undo.</summary>
    public bool TryRedo(T current, out T state) => Step(_redo, _undo, current, out state);

    /// <summary>The state the next undo returns.</summary>
    public bool TryPeekUndo(out T state) => Peek(_undo, out state);

    /// <summary>The state the next redo returns.</summary>
    public bool TryPeekRedo(out T state) => Peek(_redo, out state);

    private static bool Peek(List<T> from, out T state)
    {
        state = from.Count > 0 ? from[^1] : default!;
        return from.Count > 0;
    }

    private bool Step(List<T> from, List<T> to, T current, out T state)
    {
        _group = null;
        if (!Peek(from, out state)) return false;
        from.RemoveAt(from.Count - 1);
        to.Add(current);
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        _group = null;
    }
}
