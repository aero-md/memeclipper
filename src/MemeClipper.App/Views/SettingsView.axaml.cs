using Avalonia.Controls;
using Avalonia.Input;
using MemeClipper.App.ViewModels;

namespace MemeClipper.App.Views;

public sealed record Shortcut(string Keys, string Action);

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        Shortcuts.ItemsSource = new Shortcut[]
        {
            new("Espace", "Lire ou mettre en pause"),
            new("R", "Lire le résultat"),
            new("Gauche, Droite", "Une image en arrière ou en avant"),
            new("Maj + flèches", "Une seconde"),
            new("Haut, Bas", "Début ou fin de passage précédent, suivant"),
            new("I, O", "Placer le début ou la fin du passage ici"),
            new("N, Suppr", "Ajouter ou supprimer un passage"),
            new("F", "Figer l'image affichée"),
            new("+, -", "Zoomer sur la frise"),
            new("M", "Couper le son"),
            new("Ctrl + E", "Exporter"),
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        (DataContext as SettingsViewModel)?.Close();
    }
}
