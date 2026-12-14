using Asukey.App.Services;
using Asukey.Core.Security;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>
/// Champ mot de passe de l'éditeur (0.1.4) : au clic, le mot de passe s'affiche en clair et une bulle propose
/// « Créer un nouveau mot de passe » ; celle-ci ouvre le générateur (Annuler · ↻ · Utiliser, aperçu coloré avec
/// barre de robustesse, type, nombre de caractères, chiffres, symboles). Les réglages choisis sont mémorisés.
/// </summary>
internal static class PasswordGenerator
{
    public static void Attach(PasswordBox pw, AppHost host)
    {
        var suggest = new Button
        {
            Content = Ui.H(8, Ui.Icon("", 15, Theme.AccentText), new TextBlock { Text = T("Créer un nouveau mot de passe"), FontSize = Theme.Body, Foreground = Theme.AccentText }),
            Padding = new Thickness(12, 7, 14, 7), BorderThickness = new Thickness(0), CornerRadius = Theme.RadiusControl,
        };
        Ui.Paint(suggest, Theme.Transparent, Theme.Hover, Theme.AccentText);
        var bubble = new Flyout { Content = suggest, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Transient };
        bubble.FlyoutPresenterStyle = PresenterStyle(new Thickness(4));
        suggest.Click += (_, _) => { bubble.Hide(); Open(pw, host); };

        pw.GotFocus += (_, _) =>
        {
            pw.PasswordRevealMode = PasswordRevealMode.Visible;
            // Proposition seulement quand tu cliques ou arrives au clavier, pas au retour du générateur.
            if (pw.FocusState is FocusState.Pointer or FocusState.Keyboard)
            {
                if (pw.Password.Length > 0) pw.SelectAll();
                bubble.ShowAt(pw);
            }
        };
        pw.LostFocus += (_, _) => pw.PasswordRevealMode = PasswordRevealMode.Peek;
    }

    private static Style PresenterStyle(Thickness padding)
    {
        var st = new Style(typeof(FlyoutPresenter));
        st.Setters.Add(new Setter(Control.PaddingProperty, padding));
        st.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 0.0));
        st.Setters.Add(new Setter(Control.CornerRadiusProperty, Theme.RadiusCard));
        return st;
    }

    /// <summary>Générateur dans une bulle sous le champ.</summary>
    public static void Open(PasswordBox target, AppHost host)
    {
        var o = host.Settings.Generator;
        var mode = o.Mode is "memorable" or "pin" ? o.Mode : "random";
        int length = Math.Clamp(o.Length, 8, 64), words = Math.Clamp(o.Words, 3, 10), pinLength = Math.Clamp(o.PinLength, 4, 12);
        bool digits = o.Digits, symbols = o.Symbols, capitalize = o.Capitalize, number = o.AddNumber;
        var current = "";

        var preview = new TextBlock { FontFamily = Theme.Mono, FontSize = 16, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Padding = new Thickness(14, 12, 14, 12) };
        AutomationProperties.SetName(preview, T("Mot de passe proposé"));
        var bar = new Border { Height = 3, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2) };
        var barTrack = new Grid { Height = 3, Background = Theme.Line2, Children = { bar } };
        var box = new Border { BorderBrush = Theme.Line2, BorderThickness = new Thickness(1, 1, 1, 0), CornerRadius = new CornerRadius(8, 8, 0, 0), Background = Theme.Surface, Child = preview };
        var strengthText = new TextBlock { FontSize = Theme.Caption, Foreground = Theme.Muted, Margin = new Thickness(2, 4, 0, 0) };

        var options = new StackPanel();
        GeneratorOptions Options() => new(mode, length, Upper: true, digits, symbols, o.AvoidAmbiguous, words, o.Separator, capitalize, number, pinLength);

        void Regenerate()
        {
            current = Generator.Generate(Options());
            preview.Inlines.Clear();
            foreach (var ch in current)
            {
                var run = new Run { Text = ch.ToString() };
                if (char.IsAsciiDigit(ch)) run.Foreground = Theme.Accent;
                else if (!char.IsLetter(ch)) run.Foreground = Theme.Bad;
                preview.Inlines.Add(run);
            }
            var st = Strength.Evaluate(current);
            bar.Background = st.Score switch { <= 1 => Theme.Bad, 2 => Theme.Warn, _ => Theme.Good };
            bar.Width = Math.Max(24, 352 * (st.Score + 1) / 5.0);
            strengthText.Text = $"{T(st.Label)} · {st.Bits} bits";
        }

        Grid Row(string label, FrameworkElement control, bool line = true)
        {
            var g = new Grid { MinHeight = 46, Padding = new Thickness(2, 6, 2, 6), BorderBrush = Theme.Line2, BorderThickness = new Thickness(0, 0, 0, line ? 1 : 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = label, FontSize = Theme.Body, VerticalAlignment = VerticalAlignment.Center });
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 1); g.Children.Add(control);
            return g;
        }

        FrameworkElement Count(int min, int max, int value, Action<int> set)
        {
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 130, StepFrequency = 1, IsThumbToolTipEnabled = false, VerticalAlignment = VerticalAlignment.Center };
            var num = new NumberBox { Minimum = min, Maximum = max, Value = value, Width = 64, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Hidden, VerticalAlignment = VerticalAlignment.Center };
            var sync = false;
            slider.ValueChanged += (_, e) => { if (sync) return; sync = true; num.Value = e.NewValue; sync = false; set((int)e.NewValue); Regenerate(); };
            num.ValueChanged += (_, e) =>
            {
                if (sync || double.IsNaN(e.NewValue)) return;
                var v = (int)Math.Clamp(e.NewValue, min, max);
                sync = true; slider.Value = v; sync = false; set(v); Regenerate();
            };
            return Ui.H(10, slider, num);
        }

        ToggleSwitch Switch(bool value, Action<bool> set)
        {
            var t = Ui.Toggle(value, v => { set(v); Regenerate(); });
            t.HorizontalAlignment = HorizontalAlignment.Right;
            return t;
        }

        void BuildOptions()
        {
            options.Children.Clear();
            switch (mode)
            {
                case "memorable":
                    options.Children.Add(Row(T("Mots"), Count(3, 10, words, v => words = v)));
                    options.Children.Add(Row(T("Majuscules"), Switch(capitalize, v => capitalize = v)));
                    options.Children.Add(Row(T("Ajouter un nombre"), Switch(number, v => number = v), line: false));
                    break;
                case "pin":
                    options.Children.Add(Row(T("Chiffres"), Count(4, 12, pinLength, v => pinLength = v), line: false));
                    break;
                default:
                    options.Children.Add(Row(T("Caractères"), Count(8, 64, length, v => length = v)));
                    options.Children.Add(Row(T("Chiffres"), Switch(digits, v => digits = v)));
                    options.Children.Add(Row(T("Symboles"), Switch(symbols, v => symbols = v), line: false));
                    break;
            }
        }

        var type = new ComboBox { MinWidth = 190 };
        foreach (var (k, label) in new[] { ("random", T("Mot de passe aléatoire")), ("memorable", T("Mémorisable")), ("pin", T("Code PIN")) })
            type.Items.Add(new ComboBoxItem { Content = label, Tag = k });
        type.SelectedIndex = mode switch { "memorable" => 1, "pin" => 2, _ => 0 };
        type.SelectionChanged += (_, _) => { mode = (string)((ComboBoxItem)type.SelectedItem).Tag; BuildOptions(); Regenerate(); };

        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        flyout.FlyoutPresenterStyle = PresenterStyle(new Thickness(16, 14, 16, 10));
        var cancel = new Button { Content = T("Annuler"), Padding = new Thickness(12, 5, 12, 6), CornerRadius = Theme.RadiusControl };
        cancel.Click += (_, _) => flyout.Hide();
        var refresh = Ui.IconButton("", T("Générer un autre"), Regenerate, Theme.Ink2);
        var use = new Button { Content = T("Utiliser"), Padding = new Thickness(14, 5, 14, 6), CornerRadius = Theme.RadiusControl, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        Ui.AccentResources(use);
        use.Click += (_, _) =>
        {
            target.Password = current;
            target.PasswordRevealMode = PasswordRevealMode.Visible;
            host.Settings.Generator = Options(); host.SaveSettings();
            flyout.Hide();
        };
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(cancel);
        refresh.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetColumn(refresh, 1); head.Children.Add(refresh);
        Grid.SetColumn(use, 2); head.Children.Add(use);

        BuildOptions();
        Regenerate();
        flyout.Content = new StackPanel
        {
            Width = 352,
            Children = { head, box, barTrack, strengthText, new Border { Height = 8 }, Row(T("Type"), type), options },
        };
        flyout.ShowAt(target);
    }
}
