using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace MemeClipper.App.Views;

/// <summary>Poids et temps d'un rendu comparé, avec le bouton pour le choisir.</summary>
public partial class GifRenderLine : UserControl
{
    public static readonly StyledProperty<ICommand?> ChooseCommandProperty = AvaloniaProperty.Register<GifRenderLine, ICommand?>(nameof(ChooseCommand));

    public GifRenderLine() => InitializeComponent();

    public ICommand? ChooseCommand { get => GetValue(ChooseCommandProperty); set => SetValue(ChooseCommandProperty, value); }
}
