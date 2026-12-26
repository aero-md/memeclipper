using Avalonia.Controls;
using MemeClipper.App.ViewModels;

namespace MemeClipper.App.Views;

public partial class GifPanel : UserControl
{
    public GifPanel()
    {
        InitializeComponent();
        Left.Clicked += () => Choose(vm => vm.Gifski);
        Right.Clicked += () => Choose(vm => vm.FFmpeg);
    }

    private void Choose(Func<GifViewModel, GifRenderViewModel> render)
    {
        if (DataContext is GifViewModel vm) vm.ChooseCommand.Execute(render(vm));
    }
}
