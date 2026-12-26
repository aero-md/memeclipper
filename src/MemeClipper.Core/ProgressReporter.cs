using System.Diagnostics;

namespace MemeClipper.Core;

/// <summary>Garantit le contrat : fraction jamais décroissante, 10 rapports par seconde au plus.</summary>
internal sealed class ProgressReporter(IProgress<WorkProgress>? target)
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);
    private readonly Lock _lock = new();
    private double _fraction;
    private long _last;
    private WorkStage? _stage;

    public void Report(WorkStage stage, double? fraction, string? detail = null)
    {
        if (target is null) return;
        lock (_lock)
        {
            if (fraction is { } value && double.IsFinite(value))
                _fraction = Math.Max(_fraction, Math.Clamp(value, 0, 1));
            // Un changement d'étape passe toujours : il y en a une poignée par opération.
            if (stage == _stage && fraction is not 1 && Stopwatch.GetElapsedTime(_last) < Interval) return;
            _stage = stage;
            _last = Stopwatch.GetTimestamp();
            target.Report(new(stage, fraction is null ? null : _fraction, detail));
        }
    }

    /// <summary>Projette une sous-tâche (0 à 1) sur une tranche de l'opération.</summary>
    public Action<double, string?> Slice(WorkStage stage, double from, double to) =>
        (fraction, detail) => Report(stage, from + Math.Clamp(fraction, 0, 1) * (to - from), detail);
}
