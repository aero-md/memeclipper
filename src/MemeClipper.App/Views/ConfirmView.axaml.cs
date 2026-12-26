using Avalonia.Controls;
using Avalonia.Input;
using MemeClipper.App.ViewModels;

namespace MemeClipper.App.Views;

public partial class ConfirmView : UserControl
{
    public ConfirmView() => InitializeComponent();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || DataContext is not ConfirmViewModel vm) return;
        e.Handled = true;
        vm.Cancel();
    }
}
