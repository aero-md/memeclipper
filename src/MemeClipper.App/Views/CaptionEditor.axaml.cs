using Avalonia.Controls;

namespace MemeClipper.App.Views;

public partial class CaptionEditor : UserControl
{
    public CaptionEditor() => InitializeComponent();

    public void Edit()
    {
        TextField.Focus();
        TextField.CaretIndex = TextField.Text?.Length ?? 0;
    }
}
