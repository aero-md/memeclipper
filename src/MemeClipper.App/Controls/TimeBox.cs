using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using MemeClipper.App.Editing;

namespace MemeClipper.App.Controls;

/// <summary>Champ de temps : Entrée valide, Échap annule, haut et bas décalent d'une image.</summary>
public sealed class TimeBox : TextBox
{
    public static readonly StyledProperty<double> SecondsProperty = AvaloniaProperty.Register<TimeBox, double>(nameof(Seconds));
    public static readonly StyledProperty<double> StepProperty = AvaloniaProperty.Register<TimeBox, double>(nameof(Step), 1 / 30d);

    public TimeBox() => Text = TimeText.Precise(0);

    /// <summary>L'abonné corrige la valeur si besoin, puis le champ réaffiche Seconds.</summary>
    public event Action<double>? Committed;

    public double Seconds { get => GetValue(SecondsProperty); set => SetValue(SecondsProperty, value); }
    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }

    protected override Type StyleKeyOverride => typeof(TextBox);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // En lecture la valeur change sans arrêt : une saisie en cours ne doit pas être effacée.
        if (change.Property == SecondsProperty && (!IsFocused || Text == TimeText.Precise(change.GetOldValue<double>()))) ShowValue();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod != NavigationMethod.Pointer) SelectAll();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        Commit();
        base.OnLostFocus(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Commit();
                SelectAll();
                break;
            case Key.Escape when Text != TimeText.Precise(Seconds):
                ShowValue();
                SelectAll();
                break;
            case Key.Up or Key.Down:
                Commit();
                Committed?.Invoke(Math.Max(0, Seconds + (e.Key == Key.Up ? Step : -Step)));
                ShowValue();
                break;
            default:
                base.OnKeyDown(e);
                return;
        }
        e.Handled = true;
    }

    private void Commit()
    {
        // Texte intact : on garde la valeur exacte plutôt que son arrondi au centième.
        if (Text != TimeText.Precise(Seconds) && TimeText.TryParse(Text, out var typed)) Committed?.Invoke(typed);
        ShowValue();
    }

    private void ShowValue() => Text = TimeText.Precise(Seconds);
}
