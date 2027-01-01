using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Guide de démarrage affiché dans Coffre (0.0.8) : docs/GUIDE.md est copié avec l'application, mais le dossier
/// d'une application MSIX ne s'ouvre pas dans l'Explorateur. Rendu Markdown minimal : titres, listes, paragraphes,
/// **gras** et `code`.
/// </summary>
internal static class GuideDialog
{
    public static async Task ShowAsync()
    {
        // GUIDE.en.md, GUIDE.es.md : même guide, dans la langue d'asukey (1.0.2).
        var path = Path.Combine(AppContext.BaseDirectory, "docs", Language == "fr" ? "GUIDE.md" : $"GUIDE.{Language}.md");
        var text = File.Exists(path) ? await File.ReadAllTextAsync(path) : T("Le guide est introuvable dans le dossier d'asukey.");
        var panel = new StackPanel { Spacing = 6, MaxWidth = 640 };
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) continue;
            if (line.StartsWith("# ", StringComparison.Ordinal)) panel.Children.Add(Para(line[2..], 22, true, new Thickness(0, 0, 0, 4)));
            else if (line.StartsWith("## ", StringComparison.Ordinal)) panel.Children.Add(Para(line[3..], 17, true, new Thickness(0, 14, 0, 2)));
            else if (line.StartsWith("### ", StringComparison.Ordinal)) panel.Children.Add(Para(line[4..], 15, true, new Thickness(0, 8, 0, 0)));
            else if (line.TrimStart().StartsWith("- ", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(line.TrimStart(), @"^\d+\. "))
            {
                var indent = (line.Length - line.TrimStart().Length) / 2;
                var t = line.TrimStart();
                var bullet = t.StartsWith("- ", StringComparison.Ordinal) ? "•" : t[..t.IndexOf(' ', StringComparison.Ordinal)];
                var body = t[(t.IndexOf(' ', StringComparison.Ordinal) + 1)..];
                var g = new Grid { ColumnSpacing = 8, Margin = new Thickness(8 + indent * 18, 0, 0, 0) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.Children.Add(new TextBlock { Text = bullet, FontSize = Theme.Body, Foreground = Theme.Ink2 });
                var p = Para(body, 14, false, new Thickness(0)); Grid.SetColumn(p, 1); g.Children.Add(p);
                panel.Children.Add(g);
            }
            else if (line.StartsWith('>')) panel.Children.Add(new Border { BorderBrush = Theme.Accent, BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(12, 4, 0, 4), Child = Para(line.TrimStart('>', ' '), 14, false, new Thickness(0)) });
            else panel.Children.Add(Para(line, 14, false, new Thickness(0)));
        }
        var d = new ContentDialog
        {
            Title = T("Guide de démarrage"),
            Content = Ui.DialogScroll(panel),
            CloseButtonText = T("Fermer"),
        };
        d.Resources["ContentDialogMaxWidth"] = Theme.DialogLarge;
        await Dialogs.ShowAsync(d);
    }

    /// <summary>Paragraphe avec **gras** et `code` en ligne.</summary>
    private static TextBlock Para(string text, double size, bool bold, Thickness margin)
    {
        var tb = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Ink, Margin = margin, IsTextSelectionEnabled = true };
        if (bold) tb.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        foreach (var part in System.Text.RegularExpressions.Regex.Split(text, @"(\*\*[^*]+\*\*|`[^`]+`)"))
        {
            if (part.Length == 0) continue;
            if (part.StartsWith("**", StringComparison.Ordinal) && part.EndsWith("**", StringComparison.Ordinal) && part.Length > 4)
                tb.Inlines.Add(new Run { Text = part[2..^2], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            else if (part.StartsWith('`') && part.EndsWith('`') && part.Length > 2)
                tb.Inlines.Add(new Run { Text = part[1..^1], FontFamily = Theme.Mono });
            else tb.Inlines.Add(new Run { Text = part });
        }
        return tb;
    }
}
