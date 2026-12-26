using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace MemeClipper.App.Captions;

public enum CaptionFit { Comfortable, Small, Cut }

/// <summary>
/// Texte d'une bande, composé une seule fois dans un repère large de 1000. L'aperçu et le PNG dessinent ce même objet :
/// la taille du texte et les retours à la ligne ne peuvent pas différer.
/// </summary>
public sealed class CaptionLayout : IDisposable
{
    private const double Width = 1000;
    private const double SidePadding = 40;
    private const double LargestText = 110;
    /// <summary>3 % de la largeur : en dessous, le texte devient pénible à lire sur un téléphone.</summary>
    private const double SmallestReadable = 30;
    private const double SmallestText = 16;
    private const double LargestBrokenWord = 60;
    private const double LineSpacing = 1.2;

    private static readonly Typeface Face = new("Segoe UI", FontStyle.Normal, FontWeight.Bold);
    // Sans hinting ni calage sur les pixels, les lettres gardent les mêmes places à toutes les tailles.
    private static readonly TextOptions Rendering = new()
    {
        TextRenderingMode = TextRenderingMode.Antialias,
        TextHintingMode = TextHintingMode.None,
        BaselinePixelAlignment = BaselinePixelAlignment.Unaligned,
    };

    private readonly TextLayout? _text;
    private readonly Point _origin;
    private readonly double _height;
    private readonly IBrush _back;

    /// <param name="heightToWidth">Hauteur de la bande divisée par sa largeur.</param>
    public CaptionLayout(string text, bool isDark, double heightToWidth)
    {
        _height = Math.Max(1, Width * heightToWidth);
        _back = isDark ? Brushes.Black : Brushes.White;
        text = text.ReplaceLineEndings("\n").Replace('\t', ' ').Trim();
        if (text.Length == 0) return;

        var ink = isDark ? Brushes.White : Brushes.Black;
        var room = new Size(Width - 2 * SidePadding, _height - 2 * Math.Min(30, _height * 0.1));
        var widestWord = WidestWord(text);
        var wordLimit = room.Width / widestWord * 0.995;
        // Un mot n'est coupé que si le garder entier rendrait tout le texte illisible.
        var keepsWords = wordLimit >= SmallestReadable;
        var largest = Math.Min(Math.Min(LargestText, room.Height / LineSpacing), keepsWords ? wordLimit : LargestBrokenWord);
        var size = LargestSize(text, room, largest);
        if (size < SmallestText)
        {
            Fit = CaptionFit.Cut;
            size = Math.Min(SmallestText, room.Height / LineSpacing);
            var lines = Math.Max(1, (int)(room.Height / (size * LineSpacing)));
            _text = Compose(text, size, room.Width, ink, lines);
        }
        else
        {
            Fit = size < SmallestReadable ? CaptionFit.Small : CaptionFit.Comfortable;
            _text = Compose(text, size, BalancedWidth(text, size, room.Width, keepsWords ? widestWord * size * 1.005 : room.Width), ink);
        }
        _origin = new((Width - _text.MaxWidth) / 2, (_height - _text.Height) / 2);
    }

    public CaptionFit Fit { get; }

    public void Draw(DrawingContext context, Rect target)
    {
        context.FillRectangle(_back, target);
        if (_text is null) return;
        using (context.PushClip(target))
        using (context.PushTransform(Matrix.CreateScale(target.Width / Width, target.Height / _height) * Matrix.CreateTranslation(target.X, target.Y)))
        using (context.PushTextOptions(Rendering))
            _text.Draw(context, _origin);
    }

    public void Dispose() => _text?.Dispose();

    /// <summary>Largeur du mot le plus long, pour un texte de taille 1.</summary>
    private static double WidestWord(string text)
    {
        var widest = 0.01;
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct())
        {
            using var layout = new TextLayout(word, Face, 100, Brushes.Black);
            widest = Math.Max(widest, layout.Width / 100);
        }
        return widest;
    }

    private static double LargestSize(string text, Size room, double largest)
    {
        bool Fits(double size)
        {
            using var layout = Compose(text, size, room.Width, Brushes.Black);
            return layout.Height <= room.Height + 0.01;
        }

        if (largest < SmallestText) return 0;
        if (Fits(largest)) return largest;
        if (!Fits(SmallestText)) return 0;
        var (low, high) = (SmallestText, largest);
        while (high - low > 0.25)
        {
            var middle = (low + high) / 2;
            if (Fits(middle)) low = middle;
            else high = middle;
        }
        return low;
    }

    /// <summary>La plus petite largeur qui garde le même nombre de lignes : elles s'équilibrent, sans mot seul à la fin.</summary>
    private static double BalancedWidth(string text, double size, double width, double narrowest)
    {
        int Lines(double w)
        {
            using var layout = Compose(text, size, w, Brushes.Black);
            return layout.TextLines.Count;
        }

        var lines = Lines(width);
        var (low, high) = (Math.Min(narrowest, width), width);
        if (lines == 1) return width;
        while (high - low > 2)
        {
            var middle = (low + high) / 2;
            if (Lines(middle) == lines) high = middle;
            else low = middle;
        }
        return high;
    }

    private static TextLayout Compose(string text, double size, double width, IBrush ink, int maxLines = 0) =>
        new(text, Face, size, ink, TextAlignment.Center, TextWrapping.Wrap,
            maxLines > 0 ? TextTrimming.CharacterEllipsis : null, maxWidth: width, lineHeight: size * LineSpacing, maxLines: maxLines);
}
