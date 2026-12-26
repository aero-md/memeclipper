using Avalonia.Input;
using MemeClipper.App.ViewModels;
using Avalonia.Controls;

namespace MemeClipper.App.Views;

public partial class ExportView : UserControl
{
    public ExportView() => InitializeComponent();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || DataContext is not ExportViewModel vm) return;
        e.Handled = true;
        if (vm.Operation.IsRunning) vm.Operation.Cancel();
        else vm.Close();
    }
}
