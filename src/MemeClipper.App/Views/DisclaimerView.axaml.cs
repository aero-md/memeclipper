using Avalonia.Input;
using Avalonia.Controls;

namespace MemeClipper.App.Views;

public partial class DisclaimerView : UserControl
{
    public DisclaimerView() => InitializeComponent();

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.Source == this) Accept.Focus();
    }
}
