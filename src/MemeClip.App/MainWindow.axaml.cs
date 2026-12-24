using Avalonia.Controls;
using Avalonia.Threading;

namespace MemeClip.App;

// Proto : valide mpv + superposition. À remplacer par la vraie interface.
public partial class MainWindow : Window
{
    public MainWindow() : this([]) { }

    public MainWindow(string[] args)
    {
        InitializeComponent();
        if (args.Length == 0) return;
        Video.Load(args[0]);
        Video.Set("mute", "yes");
        Video.Set("pause", "no");
        var log = args.Length > 1 ? args[1] : null;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        t.Tick += (_, _) =>
        {
            if (log is not null)
                File.AppendAllText(log, $"pos={Video.GetDouble("time-pos"):0.00} dur={Video.GetDouble("duration"):0.00} hwdec={Video.Get("hwdec-current")} drops={Video.Get("frame-drop-count")}\n");
        };
        t.Start();
        Seek.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) Video.Seek(Seek.Value, false); };
    }
}