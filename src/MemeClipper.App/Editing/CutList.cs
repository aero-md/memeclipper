using MemeClipper.Core;

namespace MemeClipper.App.Editing;

/// <summary>
/// Les passages gardés : toujours en ordre chronologique, sans chevauchement, dans la vidéo.
/// Aucune dépendance à l'affichage.
/// </summary>
public sealed class CutList
{
    private static readonly TimeSpan LongVideo = TimeSpan.FromMinutes(10);
    private readonly List<ClipSegment> _items = [];
    private readonly ClipSegment _proposal;

    public CutList(TimeSpan duration)
    {
        Duration = duration;
        MinLength = duration < TimeSpan.FromMilliseconds(100) ? duration : TimeSpan.FromMilliseconds(100);
        // Une vidéo courte est gardée entière, une longue commence par un extrait à ajuster.
        var end = duration <= TimeSpan.FromSeconds(30) ? duration
            : duration <= LongVideo ? TimeSpan.FromSeconds(10) : TimeSpan.FromSeconds(30);
        _items.Add(_proposal = new(TimeSpan.Zero, end));
        Selected = 0;
    }

    public event Action? Changed;

    public TimeSpan Duration { get; private set; }
    public TimeSpan MinLength { get; }
    public IReadOnlyList<ClipSegment> Items => _items;

    /// <summary>-1 si la liste est vide.</summary>
    public int Selected { get; private set; }

    public ClipSegment? SelectedItem => Selected >= 0 ? _items[Selected] : null;
    public TimeSpan Total => _items.Aggregate(TimeSpan.Zero, (sum, s) => sum + s.OutputDuration);

    /// <summary>La durée réelle diffère un peu de celle annoncée : ce qui dépasse est coupé ou retiré.</summary>
    public void SetDuration(TimeSpan duration)
    {
        if (duration == Duration || duration < MinLength) return;
        Duration = duration;
        _items.RemoveAll(s => s.Start > duration - MinLength);
        if (_items.Count > 0 && _items[^1].End > duration) _items[^1] = _items[^1] with { End = duration };
        Selected = Math.Min(Selected, _items.Count - 1);
        Changed?.Invoke();
    }

    public void Select(int index)
    {
        if (index < 0 || index >= _items.Count || index == Selected) return;
        Selected = index;
        Changed?.Invoke();
    }

    public void SetStart(int index, TimeSpan start) =>
        Replace(index, _items[index] with { Start = Clamp(start, FloorOf(index), _items[index].End - MinLength) });

    public void SetEnd(int index, TimeSpan end) =>
        Replace(index, _items[index] with { End = Clamp(end, _items[index].Start + MinLength, CeilingOf(index)) });

    /// <summary>Déplace le passage entier ; il bute contre ses voisins.</summary>
    public void Move(int index, TimeSpan start)
    {
        var length = _items[index].Duration;
        start = Clamp(start, FloorOf(index), CeilingOf(index) - length);
        Replace(index, _items[index] with { Start = start, End = start + length });
    }

    /// <summary>Début au temps donné. S'il tombe après la fin, le passage entier suit.</summary>
    public bool MarkStart(TimeSpan at)
    {
        if (SelectedItem is not { } item || at < FloorOf(Selected) || at > CeilingOf(Selected) - MinLength) return false;
        Replace(Selected, at <= item.End - MinLength
            ? item with { Start = at }
            : item with { Start = at, End = Min(at + item.Duration, CeilingOf(Selected)) });
        return true;
    }

    /// <summary>Fin au temps donné. Si elle tombe avant le début, le passage entier suit.</summary>
    public bool MarkEnd(TimeSpan at)
    {
        if (SelectedItem is not { } item || at > CeilingOf(Selected) || at < FloorOf(Selected) + MinLength) return false;
        // Le passage proposé sur une longue vidéo se déplace : l'étirer donnerait un clip d'une heure.
        var follows = Duration > LongVideo && _items.Count == 1 && item == _proposal && at > item.End;
        Replace(Selected, at >= item.Start + MinLength && !follows
            ? item with { End = at }
            : item with { Start = Max(at - item.Duration, FloorOf(Selected)), End = at });
        return true;
    }

    // Vitesse et freezes. Un freeze sorti du passage par ses bornes est gardé : il revient si on les écarte à nouveau.

    public void SetSpeed(double speed)
    {
        if (SelectedItem is { } item) Replace(Selected, item with { Speed = Math.Clamp(speed, ClipSegment.MinSpeed, ClipSegment.MaxSpeed) });
    }

    /// <summary>Passage qui contient l'image affichée à ce temps, ou -1. Une image peut commencer un peu avant le début demandé.</summary>
    public int IndexAt(TimeSpan at, TimeSpan frame)
    {
        if (SelectedItem is { } item && Contains(item)) return Selected;
        return _items.FindIndex(Contains);

        bool Contains(ClipSegment s) => at > s.Start - frame && at < s.End;
    }

    /// <summary>Tient l'image affichée. false hors d'un passage, ou si elle est déjà tenue.</summary>
    public bool AddFreeze(TimeSpan at, TimeSpan hold, TimeSpan frame)
    {
        var index = IndexAt(at, frame);
        if (index < 0) return false;
        Select(index);
        var item = _items[index];
        at = Max(at, item.Start);
        if (item.ActiveFreezes.Any(f => (f.At - at).Duration() < frame / 2)) return false;
        Replace(index, item with { Freezes = [.. item.Freezes ?? [], new(at, hold)] });
        return true;
    }

    public void SetHold(TimeSpan at, TimeSpan hold)
    {
        if (SelectedItem is not { Freezes: { } freezes } item || freezes.All(f => f.At != at || f.Hold == hold)) return;
        Replace(Selected, item with { Freezes = [.. freezes.Select(f => f.At == at ? f with { Hold = hold } : f)] });
    }

    public void RemoveFreeze(TimeSpan at)
    {
        if (SelectedItem is { Freezes: { } freezes } item) Replace(Selected, item with { Freezes = [.. freezes.Where(f => f.At != at)] });
    }

    /// <summary>Ajoute un passage au temps donné, ou dans l'espace libre suivant. false s'il n'y a plus de place.</summary>
    public bool Add(TimeSpan at)
    {
        // Sur une longue vidéo, le passage proposé au départ et jamais touché laisse sa place.
        if (Duration > LongVideo && _items is [var only] && only == _proposal && at >= only.End) _items.Clear();
        var length = Duration > LongVideo ? TimeSpan.FromSeconds(30) : TimeSpan.FromSeconds(5);

        var gaps = new List<(int Index, TimeSpan From, TimeSpan To)>();
        for (var i = 0; i <= _items.Count; i++)
        {
            var from = i == 0 ? TimeSpan.Zero : _items[i - 1].End;
            var to = i == _items.Count ? Duration : _items[i].Start;
            if (to - from >= MinLength) gaps.Add((i, from, to));
        }
        if (gaps.Count == 0) return false;

        var next = gaps.FindIndex(g => g.To - Max(at, g.From) >= MinLength);
        var gap = next >= 0 ? gaps[next] : gaps[^1];
        var start = next >= 0 ? Max(at, gap.From) : Max(gap.From, gap.To - length);
        _items.Insert(gap.Index, new(start, Min(start + length, gap.To)));
        Selected = gap.Index;
        Changed?.Invoke();
        return true;
    }

    public void RemoveSelected()
    {
        if (Selected < 0) return;
        _items.RemoveAt(Selected);
        Selected = Math.Min(Selected, _items.Count - 1);
        Changed?.Invoke();
    }

    /// <summary>Borne de passage la plus proche avant ou après un temps, null s'il n'y en a pas.</summary>
    public TimeSpan? Neighbour(TimeSpan from, int direction)
    {
        var margin = TimeSpan.FromMilliseconds(5);
        var bounds = _items.SelectMany(s => new[] { s.Start, s.End });
        var side = direction > 0 ? bounds.Where(b => b > from + margin) : bounds.Where(b => b < from - margin).Reverse();
        return side.Select(b => (TimeSpan?)b).FirstOrDefault();
    }

    private TimeSpan FloorOf(int index) => index == 0 ? TimeSpan.Zero : _items[index - 1].End;
    private TimeSpan CeilingOf(int index) => index == _items.Count - 1 ? Duration : _items[index + 1].Start;

    private void Replace(int index, ClipSegment value)
    {
        if (_items[index] == value) return;
        _items[index] = value;
        Changed?.Invoke();
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
    private static TimeSpan Clamp(TimeSpan v, TimeSpan min, TimeSpan max) => Max(min, Min(v, max));
}
