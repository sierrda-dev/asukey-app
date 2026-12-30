using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Asukey.App.Views;

/// <summary>
/// Chiffres qui roulent (1.0.1) : un code 2FA qui se renouvelle, le score de la Sentinelle. Seuls les chiffres qui changent
/// bougent. Un bloc par caractère, en chiffres de même largeur, pour que rien ne se décale. Le Narrateur lit le tout d'un trait.
/// </summary>
internal sealed partial class RollText : StackPanel
{
    private readonly Func<TextBlock> _make;
    private readonly double _space;
    private string _text = "";

    /// <param name="make">Un bloc de texte vide, avec sa police, sa taille et sa couleur.</param>
    public RollText(Func<TextBlock> make)
    {
        _make = make; Orientation = Orientation.Horizontal;
        _space = make().FontSize * 0.28;
    }

    public string Text
    {
        get => _text;
        set
        {
            if (value == _text) return;
            var roll = IsLoaded && Motion.Enabled && value.Length == _text.Length;
            var before = _text;
            _text = value;
            AutomationProperties.SetName(this, value);
            if (!roll)
            {
                Children.Clear();
                foreach (var ch in value) Children.Add(ch == ' ' ? new Border { Width = _space } : Cell(ch));
                return;
            }
            var delay = 0;
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] == before[i]) continue;
                if (value[i] == ' ' || before[i] == ' ') { Children.RemoveAt(i); Children.Insert(i, value[i] == ' ' ? new Border { Width = _space } : Cell(value[i])); continue; }
                Change((Grid)Children[i], value[i], delay);
                delay += 35;
            }
        }
    }

    private TextBlock Digit(char ch)
    {
        var t = _make();
        t.Text = ch.ToString();
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        AutomationProperties.SetAccessibilityView(t, AccessibilityView.Raw);
        return t;
    }

    private Grid Cell(char ch)
    {
        var clip = new RectangleGeometry();
        var cell = new Grid { Clip = clip, Children = { Digit(ch) } };
        cell.SizeChanged += (_, e) => clip.Rect = new Windows.Foundation.Rect(-1, 0, e.NewSize.Width + 2, e.NewSize.Height);
        return cell;
    }

    private void Change(Grid cell, char ch, int delay)
    {
        while (cell.Children.Count > 1) cell.Children.RemoveAt(0); // encore en mouvement
        var old = cell.Children[0];
        var fresh = Digit(ch);
        cell.Children.Add(fresh);
        Motion.Roll(old, fresh, (float)Math.Max(cell.ActualHeight, 12), delay, () => { if (cell.Children.Count > 1) cell.Children.Remove(old); });
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(RollText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
    }
}
