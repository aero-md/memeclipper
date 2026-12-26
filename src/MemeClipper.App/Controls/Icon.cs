using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace MemeClipper.App.Controls;

/// <summary>Pictogramme au trait sur une grille de 16, qui prend la couleur du texte autour.</summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<bool> FilledProperty = AvaloniaProperty.Register<Icon, bool>(nameof(Filled));

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, FilledProperty, TextElement.ForegroundProperty);
        WidthProperty.OverrideDefaultValue<Icon>(16);
        HeightProperty.OverrideDefaultValue<Icon>(16);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public bool Filled { get => GetValue(FilledProperty); set => SetValue(FilledProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Data is null || TextElement.GetForeground(this) is not { } brush) return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 16;
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            if (Filled) context.DrawGeometry(brush, null, Data);
            else context.DrawGeometry(null, new Pen(brush, 1.4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Data);
        }
    }
}
