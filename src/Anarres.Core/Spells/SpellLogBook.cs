namespace Anarres.Core.Spells;

// The spells opened lately, newest first, the ones pinned, and the way back and forward through them as in a browser
public sealed class SpellLogBook
{
    public const int MAX_RECENT = 30;
    private const int MAX_STEPS = 200;

    private readonly List<uint> _recent;
    private readonly List<uint> _pinned;
    private readonly List<uint> _back = new List<uint>();
    private readonly List<uint> _forward = new List<uint>();

    public SpellLogBook(IEnumerable<uint>? recent = null, IEnumerable<uint>? pinned = null)
    {
        _recent = (recent ?? Enumerable.Empty<uint>()).Distinct().Take(MAX_RECENT).ToList();
        _pinned = (pinned ?? Enumerable.Empty<uint>()).Distinct().ToList();
    }

    public IReadOnlyList<uint> Recent => _recent;

    public IReadOnlyList<uint> Pinned => _pinned;

    public uint? Current { get; private set; }

    public bool CanGoBack => _back.Count > 0;

    public bool CanGoForward => _forward.Count > 0;

    // A spell picked in the list or from a link: the one before goes on the way back, and the way forward is dropped
    public void Visit(uint id)
    {
        if (Current == id)
            return;
        if (Current is { } previous)
            Push(_back, previous);
        _forward.Clear();
        Current = id;
        Remember(id);
    }

    // The spell before, or null; exists says which spells are still there, so deleted ones are passed over
    public uint? Back(Func<uint, bool> exists)
    {
        return Step(_back, _forward, exists);
    }

    public uint? Forward(Func<uint, bool> exists)
    {
        return Step(_forward, _back, exists);
    }

    public bool IsPinned(uint id)
    {
        return _pinned.Contains(id);
    }

    // Pins or unpins it; true when it's pinned now
    public bool TogglePin(uint id)
    {
        if (_pinned.Remove(id))
            return false;
        _pinned.Add(id);
        return true;
    }

    public void ClearRecent()
    {
        _recent.Clear();
    }

    private uint? Step(List<uint> from, List<uint> to, Func<uint, bool> exists)
    {
        while (from.Count > 0)
        {
            uint id = from[^1];
            from.RemoveAt(from.Count - 1);
            if (!exists(id) || id == Current)
                continue;
            if (Current is { } current)
                Push(to, current);
            Current = id;
            Remember(id);
            return id;
        }

        return null;
    }

    private static void Push(List<uint> steps, uint id)
    {
        steps.Add(id);
        if (steps.Count > MAX_STEPS)
            steps.RemoveAt(0);
    }

    private void Remember(uint id)
    {
        _recent.Remove(id);
        _recent.Insert(0, id);
        if (_recent.Count > MAX_RECENT)
            _recent.RemoveAt(_recent.Count - 1);
    }
}
