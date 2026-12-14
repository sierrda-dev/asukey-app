using Android.Graphics;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Google.Android.Material.Button;
using Google.Android.Material.MaterialSwitch;
using Google.Android.Material.Slider;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Générateur de mots de passe (onglet Générateur et feuille de l'éditeur) : aléatoire, mots (phrase de passe) ou
/// code PIN, réglages retenus comme sur Windows, règles du site appliquées quand elles sont connues.
/// </summary>
sealed class GeneratorView
{
    readonly BaseActivity a;
    readonly string? host;
    public LinearLayout View { get; }
    public string Value { get; private set; } = "";
    readonly TextView output;
    readonly StrengthMeter meter;
    readonly MaterialButtonToggleGroup modes;
    readonly Slider slider;
    readonly TextView sliderLabel, rulesNote;
    readonly LinearLayout randomOptions, wordOptions;
    readonly MaterialSwitch upper, digits, symbols, ambiguous, capitalize, number;
    bool loading;

    GeneratorOptions O { get => App.Settings.Generator; set { App.Settings.Generator = value; App.SaveSettings(); } }

    public GeneratorView(BaseActivity a, string? host = null, Action<string>? use = null)
    {
        this.a = a;
        this.host = host;
        var c = a;
        output = Ui.Text(c, "", Resource.Attribute.textAppearanceHeadlineSmall);
        output.Typeface = Typeface.Monospace;
        output.SetTextIsSelectable(true);
        output.SetMinLines(2);
        meter = new StrengthMeter(c);
        var regen = Ui.IconButton(c, Resource.Drawable.ms_refresh, T("Générer un autre"), Generate, ButtonKind.Tonal);
        var copy = Ui.Button(c, T("Copier"), use == null ? ButtonKind.Filled : ButtonKind.Tonal, Resource.Drawable.ms_content_copy,
            () => Security.SecureClipboard.Copy(View!, T("Mot de passe"), Value));
        var actions = Ui.H(c, 8, regen, Ui.Fill(c), copy, use != null ? Ui.Button(c, T("Utiliser"), ButtonKind.Filled, Resource.Drawable.ms_check, () => use(Value)) : null);
        rulesNote = Ui.Small(c, "");
        rulesNote.Visibility = ViewStates.Gone;
        var card = Ui.Card(c, Ui.Pad(Ui.V(c, 12, output, meter.View, rulesNote, actions), 20, 20, 16, 12));

        // Groupe de boutons reliés (Material 3 Expressive) : le mode.
        modes = new MaterialButtonToggleGroup(c, null, Resource.Attribute.materialButtonToggleGroupStyle) { SingleSelection = true, SelectionRequired = true };
        foreach (var (id, label) in new[] { (1, T("Aléatoire")), (2, T("Mots")), (3, T("Code PIN")) })
        {
            var b = new MaterialButton(c, null, Resource.Attribute.materialButtonOutlinedStyle) { Id = id, Text = label };
            modes.AddView(b, new LinearLayout.LayoutParams(0, Ui.Wrap, 1));
        }
        modes.LayoutParameters = Ui.Lp();

        sliderLabel = Ui.Body(c, "");
        slider = new Slider(c) { StepSize = 1 };
        slider.LayoutParameters = Ui.Lp();

        upper = Switch(T("Majuscules (A-Z)")); digits = Switch(T("Chiffres (0-9)")); symbols = Switch(T("Symboles (!@#…)")); ambiguous = Switch(T("Éviter les caractères ambigus (l, 1, O, 0)"));
        capitalize = Switch(T("Majuscule à chaque mot")); number = Switch(T("Ajouter un chiffre"));
        randomOptions = Ui.V(c, 0, upper.Parent as View, digits.Parent as View, symbols.Parent as View, ambiguous.Parent as View);
        wordOptions = Ui.V(c, 0, capitalize.Parent as View, number.Parent as View);

        View = Ui.V(c, 16, card, modes, Ui.V(c, 0, sliderLabel, slider), randomOptions, wordOptions);

        Load();
        modes.ButtonChecked += (_, e) => { if (e.P2 && !loading) { O = O with { Mode = e.P1 switch { 2 => "memorable", 3 => "pin", _ => "random" } }; Load(); } };
        slider.Change += (_, e) =>
        {
            if (loading || !e.P2) return;
            var v = (int)e.P1;
            O = O.Mode switch { "memorable" => O with { Words = v }, "pin" => O with { PinLength = v }, _ => O with { Length = v } };
            UpdateSliderLabel();
            Generate();
        };
        void Bind(MaterialSwitch s, Func<GeneratorOptions, bool, GeneratorOptions> set) =>
            s.CheckedChange += (_, e) => { if (!loading) { O = set(O, e.IsChecked); Generate(); } };
        Bind(upper, (o, v) => o with { Upper = v });
        Bind(digits, (o, v) => o with { Digits = v });
        Bind(symbols, (o, v) => o with { Symbols = v });
        Bind(ambiguous, (o, v) => o with { AvoidAmbiguous = v });
        Bind(capitalize, (o, v) => o with { Capitalize = v });
        Bind(number, (o, v) => o with { AddNumber = v });
    }

    MaterialSwitch Switch(string label)
    {
        var s = new MaterialSwitch(a);
        var row = Ui.Row(a, label, trailing: s);
        row.Click += (_, _) => s.Toggle();
        row.Clickable = true;
        return s;
    }

    void Load()
    {
        loading = true;
        var o = O;
        modes.Check(o.Mode switch { "memorable" => 2, "pin" => 3, _ => 1 });
        (slider.ValueFrom, slider.ValueTo, slider.Value) = o.Mode switch
        {
            "memorable" => (3f, 12f, (float)Math.Clamp(o.Words, 3, 12)),
            "pin" => (4f, 12f, (float)Math.Clamp(o.PinLength, 4, 12)),
            _ => (8f, 64f, (float)Math.Clamp(o.Length, 8, 64)),
        };
        upper.Checked = o.Upper; digits.Checked = o.Digits; symbols.Checked = o.Symbols; ambiguous.Checked = o.AvoidAmbiguous;
        capitalize.Checked = o.Capitalize; number.Checked = o.AddNumber;
        randomOptions.Visibility = o.Mode == "random" ? ViewStates.Visible : ViewStates.Gone;
        wordOptions.Visibility = o.Mode == "memorable" ? ViewStates.Visible : ViewStates.Gone;
        UpdateSliderLabel();
        loading = false;
        Generate();
    }

    void UpdateSliderLabel() => sliderLabel.Text = O.Mode switch
    {
        "memorable" => T("{0} mots", (int)slider.Value),
        "pin" => T("{0} chiffres", (int)slider.Value),
        _ => T("{0} caractères", (int)slider.Value),
    };

    public void Generate()
    {
        var o = O;
        // Règles du site (liste d'Apple, licence MIT) : caractères acceptés, longueur maximale…
        var rules = o.Mode == "random" ? PasswordRules.For(host, null) : null;
        Value = rules != null ? PasswordRules.Generate(rules, o) : Generator.Generate(o);
        rulesNote.Visibility = rules?.FromSite == true || rules != null && host != null && PasswordRules.KnownFor(host) != null ? ViewStates.Visible : ViewStates.Gone;
        rulesNote.Text = T("Règles de {0} appliquées", host ?? "");
        output.SetText(Colored(Value), TextView.BufferType.Spannable);
        meter.Update(Value);
    }

    /// <summary>Chiffres et symboles en couleur, pour relire le mot de passe facilement.</summary>
    SpannableString Colored(string pw)
    {
        var s = new SpannableString(pw);
        int digit = Ui.Primary(a), symbol = Ui.Attr(a, Resource.Attribute.colorTertiary);
        for (var i = 0; i < pw.Length; i++)
        {
            if (char.IsAsciiDigit(pw[i])) s.SetSpan(new ForegroundColorSpan(Ui.C(digit)), i, i + 1, SpanTypes.ExclusiveExclusive);
            else if (!char.IsAsciiLetter(pw[i])) s.SetSpan(new ForegroundColorSpan(Ui.C(symbol)), i, i + 1, SpanTypes.ExclusiveExclusive);
        }
        return s;
    }
}
