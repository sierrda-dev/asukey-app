using Asukey.Core.Security;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Boîtes de dialogue communes (une seule ouverte à la fois, imposé par WinUI).</summary>
internal static class Dialogs
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Une fenêtre est ouverte par-dessus la page : les raccourcis de la fiche attendent (1.0.1).</summary>
    internal static bool IsOpen => Gate.CurrentCount == 0;

    public static async Task<ContentDialogResult> ShowAsync(ContentDialog d, CancellationToken ct = default)
    {
        d.XamlRoot ??= App.Window.Root.XamlRoot;
        d.RequestedTheme = App.Window.Root.ActualTheme;
        if (d.XamlRoot is { } root)
            d.Resources["ContentDialogMaxHeight"] = Math.Max(360.0, root.Size.Height - 32);
        Ui.AccentResources(d); // « OK », « Enregistrer »… dans le même bleu que le reste (0.3.1)
        // Ne pas écraser un DefaultButton déjà choisi (ex. Close pour une confirmation destructive).
        if (d.DefaultButton == ContentDialogButton.None)
            d.DefaultButton = d.PrimaryButtonText.Length > 0 ? ContentDialogButton.Primary : ContentDialogButton.Close;
        await Gate.WaitAsync(ct);
        try
        {
            using var reg = ct.CanBeCanceled ? ct.Register(() => d.DispatcherQueue.TryEnqueue(() => { try { d.Hide(); } catch (Exception) { } })) : default;
            var res = await d.ShowAsync();
            ct.ThrowIfCancellationRequested();
            return res;
        }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// Affiche un dialogue de progression pendant un travail : la porte est prise avant Show, Hide n'est appelé
    /// que si le dialogue a bien été présenté (évite un dialogue orphelin si la porte était déjà prise).
    /// </summary>
    public static async Task RunWithProgressAsync(ContentDialog d, Func<Task> work)
    {
        d.XamlRoot ??= App.Window.Root.XamlRoot;
        d.RequestedTheme = App.Window.Root.ActualTheme;
        Ui.AccentResources(d);
        await Gate.WaitAsync();
        try
        {
            var showing = d.ShowAsync();
            try { await work(); }
            finally { try { d.Hide(); } catch (Exception) { } }
            try { await showing; } catch (Exception) { }
        }
        finally { Gate.Release(); }
    }

    public static async Task InfoAsync(string title, string text)
        => await ShowAsync(new ContentDialog { Title = title, Content = Ui.Text(text, select: true), CloseButtonText = T("OK") });

    public static async Task ErrorAsync(string text) => await InfoAsync(T("Une erreur est survenue"), text);

    public static async Task<bool> ConfirmAsync(XamlRoot? root, string title, string text, string action, bool destructive = false, CancellationToken ct = default)
    {
        var d = new ContentDialog { XamlRoot = root, Title = title, Content = Ui.Text(text), PrimaryButtonText = action, CloseButtonText = T("Annuler") };
        if (destructive)
        {
            d.PrimaryButtonStyle = Ui.Style("AccentButtonStyle");
            d.DefaultButton = ContentDialogButton.Close; // Entrée = Annuler, pas l'action destructive
        }
        return await ShowAsync(d, ct) == ContentDialogResult.Primary;
    }

    public static async Task<string?> PromptAsync(string title, string label, string value = "", bool secret = false, string action = "OK")
    {
        var header = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 };
        Control box = secret ? new PasswordBox { Header = header } : new TextBox { Header = header, Text = value };
        var d = new ContentDialog { Title = title, Content = box, PrimaryButtonText = T(action), CloseButtonText = T("Annuler") };
        d.Opened += (_, _) => box.Focus(FocusState.Programmatic);
        if (await ShowAsync(d) != ContentDialogResult.Primary) return null;
        return box is PasswordBox p ? p.Password : ((TextBox)box).Text;
    }

    /// <summary>Générateur de mot de passe ; renvoie le mot de passe choisi.</summary>
    public static async Task<string?> GeneratorAsync(GeneratorOptions initial, Action<GeneratorOptions>? remember = null)
    {
        var o = initial;
        var output = new TextBox { IsReadOnly = true, FontFamily = Theme.Mono, FontSize = 16, TextWrapping = TextWrapping.Wrap };
        var strength = Ui.Text("", 12, muted: true);
        var mode = new RadioButtons { Header = T("Type"), MaxColumns = 3 };
        mode.Items.Add(T("Aléatoire")); mode.Items.Add(T("Mots")); mode.Items.Add(T("Code PIN"));
        mode.SelectedIndex = o.Mode switch { "memorable" => 1, "pin" => 2, _ => 0 };
        var length = new Slider { Header = T("Longueur"), Minimum = 8, Maximum = 64, Value = o.Length, StepFrequency = 1 };
        var words = new Slider { Header = T("Nombre de mots"), Minimum = 3, Maximum = 10, Value = o.Words, StepFrequency = 1 };
        var pin = new Slider { Header = T("Chiffres"), Minimum = 4, Maximum = 12, Value = o.PinLength, StepFrequency = 1 };
        var digits = new CheckBox { Content = T("Chiffres"), IsChecked = o.Digits };
        var symbols = new CheckBox { Content = T("Symboles"), IsChecked = o.Symbols };
        var upper = new CheckBox { Content = T("Majuscules"), IsChecked = o.Upper };
        var ambiguous = new CheckBox { Content = T("Éviter les caractères ambigus (l, 1, O, 0)"), IsChecked = o.AvoidAmbiguous };
        var randomOpts = Ui.V(4, length, Ui.H(16, upper, digits, symbols), ambiguous);

        void Regenerate()
        {
            o = mode.SelectedIndex switch
            {
                1 => o with { Mode = "memorable", Words = (int)words.Value },
                2 => o with { Mode = "pin", PinLength = (int)pin.Value },
                _ => o with { Mode = "random", Length = (int)length.Value, Digits = digits.IsChecked == true, Symbols = symbols.IsChecked == true, Upper = upper.IsChecked == true, AvoidAmbiguous = ambiguous.IsChecked == true },
            };
            randomOpts.Visibility = mode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            words.Visibility = mode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            pin.Visibility = mode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            output.Text = Generator.Generate(o);
            var s = Strength.Evaluate(output.Text);
            strength.Text = $"{T(s.Label)} · {s.Bits} bits · {T(Strength.CrackTime(s.Bits))}";
        }
        mode.SelectionChanged += (_, _) => Regenerate();
        foreach (var sl in new[] { length, words, pin }) sl.ValueChanged += (_, _) => Regenerate();
        foreach (var cb in new[] { digits, symbols, upper, ambiguous }) { cb.Checked += (_, _) => Regenerate(); cb.Unchecked += (_, _) => Regenerate(); }
        Regenerate();

        var d = new ContentDialog
        {
            Title = T("Générer un mot de passe"),
            Content = Ui.V(12, output, strength, Ui.Button(T("Nouveau"), Regenerate, glyph: ""), mode, randomOpts, words, pin),
            PrimaryButtonText = T("Utiliser"), CloseButtonText = T("Annuler"),
        };
        if (await ShowAsync(d) != ContentDialogResult.Primary) return null;
        remember?.Invoke(o);
        return output.Text;
    }
}
