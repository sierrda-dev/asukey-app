using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using AndroidX.Core.View;
using AndroidX.Core.View.Accessibility;
using AndroidX.Core.Widget;
using Asukey.Core.Model;
using Google.Android.Material.Button;
using Google.Android.Material.Card;
using Google.Android.Material.Dialog;
using Google.Android.Material.Shape;
using Google.Android.Material.Snackbar;
using Google.Android.Material.TextField;
using static Asukey.Droid.L10n;
using Color = Android.Graphics.Color;

namespace Asukey.Droid.UI;

enum ButtonKind { Filled, Tonal, Outlined, Text, Elevated }

/// <summary>
/// Constructeurs d'interface (l'UI Android est écrite en C#, comme celle de Windows) : composants Material 3
/// Expressive, couleurs du thème, listes segmentées aux coins arrondis.
/// </summary>
static class Ui
{
    public const int Match = ViewGroup.LayoutParams.MatchParent, Wrap = ViewGroup.LayoutParams.WrapContent;

    public static int Dp(Context c, float dp) => (int)Math.Round(TypedValue.ApplyDimension(ComplexUnitType.Dip, dp, c.Resources!.DisplayMetrics));

    /* ---------- Thème ---------- */
    public static int Attr(Context c, int attr)
    {
        var tv = new TypedValue();
        return c.Theme!.ResolveAttribute(attr, tv, true) ? (tv.ResourceId != 0 && tv.Type is < DataType.FirstColorInt or > DataType.LastColorInt ? c.GetColor(tv.ResourceId) : tv.Data) : Color.Magenta;
    }

    public static int ResId(Context c, int attr)
    {
        var tv = new TypedValue();
        return c.Theme!.ResolveAttribute(attr, tv, true) ? tv.ResourceId : 0;
    }

    public static Color C(int argb) => new(argb);
    public static int Primary(Context c) => Attr(c, Resource.Attribute.colorPrimary);
    public static int OnSurface(Context c) => Attr(c, Resource.Attribute.colorOnSurface);
    public static int Muted(Context c) => Attr(c, Resource.Attribute.colorOnSurfaceVariant);
    public static int Surface(Context c) => Attr(c, Resource.Attribute.colorSurface);
    public static int Container(Context c) => Attr(c, Resource.Attribute.colorSurfaceContainer);
    public static int ContainerHigh(Context c) => Attr(c, Resource.Attribute.colorSurfaceContainerHigh);

    /* Surfaces étagées (comme les Réglages d'Android 16) : le fond de page est un cran en retrait et les cartes,
       groupes et la barre de recherche ressortent. Clair : fond gris bleuté, cartes blanches. Sombre : fond presque
       noir, cartes un cran plus claires. Les couleurs viennent du thème, donc suivent aussi Material You. */
    /// <summary>Fond des pages (liste, fiche, éditeur, Sentinelle, Réglages).</summary>
    public static int Page(Context c) => Dark(c) ? Surface(c) : Container(c);
    /// <summary>Cartes et groupes de lignes posés sur <see cref="Page"/>.</summary>
    public static int Raised(Context c) => Dark(c) ? ContainerHigh(c) : Attr(c, Resource.Attribute.colorSurfaceContainerLowest);
    public static int Error(Context c) => Attr(c, Resource.Attribute.colorError);
    public static bool Dark(Context c) => (c.Resources!.Configuration!.UiMode & UiMode.NightMask) == UiMode.NightYes;

    public static int WithAlpha(int color, int alpha) => (color & 0x00FFFFFF) | (alpha << 24);

    /* ---------- Couleurs d'asukey (mêmes teintes que Windows, Theme.cs) ---------- */
    public static int CategoryColor(string c) => unchecked((int)(c switch
    {
        "login" => 0xFF0A66F0, "password" => 0xFF5B5BD6, "card" => 0xFF0F8A6A, "identity" => 0xFFC2410C, "wifi" => 0xFF0E7490,
        "bank" => 0xFF7C3AED, "apikey" => 0xFF475569, "sshkey" => 0xFF334155, "environment" => 0xFF0F766E, "document" => 0xFF2563EB, "note" => 0xFFB7791F, _ => 0xFF52525B,
    }));

    /// <summary>Étapes du parcours « Sécurité de connexion » : mot de passe orange, 2FA jaune, clé d'accès vert (choix de design du 12 déc.).</summary>
    public static int StepPassword(Context c) => unchecked((int)(Dark(c) ? 0xFFF08A1C : 0xFFC25E00));
    public static int StepTwoFactor(Context c) => unchecked((int)(Dark(c) ? 0xFFF2C230 : 0xFFA87C00));
    public static int StepPasskey(Context c) => unchecked((int)(Dark(c) ? 0xFF3CC56E : 0xFF0F7B0F));
    public static int Good(Context c) => StepPasskey(c);
    public static int Warn(Context c) => StepPassword(c);

    /// <summary>Icônes de catégorie en Material Symbols Rounded filled (pastilles / chips Material 3).</summary>
    public static int CategoryIcon(string c) => c switch
    {
        "login" => Resource.Drawable.ms_key_fill, "password" => Resource.Drawable.ms_password_fill, "card" => Resource.Drawable.ms_credit_card_fill,
        "note" => Resource.Drawable.ms_sticky_note_2_fill, "identity" => Resource.Drawable.ms_badge_fill, "wifi" => Resource.Drawable.ms_wifi_fill,
        "bank" => Resource.Drawable.ms_account_balance_fill, "apikey" => Resource.Drawable.ms_api_fill, "sshkey" => Resource.Drawable.ms_terminal_fill,
        "document" => Resource.Drawable.ms_description_fill, "environment" => Resource.Drawable.ms_dns_fill, _ => Resource.Drawable.ms_key_fill,
    };

    public static string CategoryLabel(string c) => c switch
    {
        "login" => T("Identifiant"), "password" => T("Mot de passe"), "card" => T("Carte bancaire"), "note" => T("Note sécurisée"),
        "identity" => T("Identité"), "wifi" => T("Wi-Fi"), "bank" => T("Compte bancaire"), "apikey" => T("Clé d'API"),
        "sshkey" => T("Clé SSH"), "document" => T("Document"), "environment" => T("Environnement"), _ => c,
    };

    /// <summary>Icônes de coffre filled (pastilles Réglages › Coffres).</summary>
    public static int VaultIcon(string key) => key switch
    {
        "briefcase" => Resource.Drawable.ms_work_fill, "home" => Resource.Drawable.ms_home_fill, "people" => Resource.Drawable.ms_group_fill,
        "heart" => Resource.Drawable.ms_favorite_fill, "card" => Resource.Drawable.ms_credit_card_fill, "code" => Resource.Drawable.ms_code_fill,
        "game" => Resource.Drawable.ms_sports_esports_fill, "plane" => Resource.Drawable.ms_flight_fill, "school" => Resource.Drawable.ms_school_fill,
        "star" => Resource.Drawable.ms_star_fill, "shield" => Resource.Drawable.ms_shield_fill, _ => Resource.Drawable.ms_lock_fill,
    };

    public static int ParseColor(string? hex, int fallback)
    {
        try { return hex is { Length: 7 } && hex[0] == '#' ? Color.ParseColor(hex).ToArgb() : fallback; }
        catch (Java.Lang.IllegalArgumentException) { return fallback; }
    }

    /* ---------- Formes ---------- */
    public static MaterialShapeDrawable Shape(Context c, int color, float tl, float tr, float br, float bl)
    {
        var model = new ShapeAppearanceModel.Builder()
            .SetTopLeftCorner(CornerFamily.Rounded, Dp(c, tl)).SetTopRightCorner(CornerFamily.Rounded, Dp(c, tr))
            .SetBottomRightCorner(CornerFamily.Rounded, Dp(c, br)).SetBottomLeftCorner(CornerFamily.Rounded, Dp(c, bl)).Build();
        return new MaterialShapeDrawable(model) { FillColor = ColorStateList.ValueOf(C(color)) };
    }

    public static MaterialShapeDrawable Round(Context c, int color, float radius) => Shape(c, color, radius, radius, radius, radius);

    /// <summary>Fond pressable (ondulation) posé sur une forme.</summary>
    public static Drawable Pressable(Context c, Drawable shape)
    {
        var ripple = ColorStateList.ValueOf(C(WithAlpha(OnSurface(c), 0x1F)));
        return new RippleDrawable(ripple, shape, shape);
    }

    public static void Ripple(View v)
    {
        var tv = new TypedValue();
        v.Context!.Theme!.ResolveAttribute(Android.Resource.Attribute.SelectableItemBackground, tv, true);
        v.Foreground = v.Context.GetDrawable(tv.ResourceId);
        v.Clickable = true;
    }

    /// <summary>
    /// Pression « Expressive » : la ligne se tasse légèrement sous le doigt puis revient avec un petit rebond, comme
    /// les listes et boutons de Material 3 Expressive.
    /// </summary>
    public static void PressScale(View v, float scale = 0.97f)
    {
        static Android.Animation.Animator To(View v, float s, long ms, Android.Animation.ITimeInterpolator i)
        {
            var a = Android.Animation.ObjectAnimator.OfPropertyValuesHolder(v,
                Android.Animation.PropertyValuesHolder.OfFloat("scaleX", s)!, Android.Animation.PropertyValuesHolder.OfFloat("scaleY", s)!)!;
            a.SetDuration(ms);
            a.SetInterpolator(i);
            return a;
        }
        var states = new Android.Animation.StateListAnimator();
        states.AddState([Android.Resource.Attribute.StatePressed], To(v, scale, 120, new Android.Views.Animations.DecelerateInterpolator()));
        states.AddState([], To(v, 1f, 350, new Android.Views.Animations.OvershootInterpolator(2.5f)));
        v.StateListAnimator = states;
    }

    /// <summary>
    /// Fond en forme de « cookie » à 9 lobes (formes Material 3 Expressive), qui peut tourner sur lui-même : le
    /// niveau du drawable (0 à 10 000) donne l'angle.
    /// </summary>
    public static Drawable Cookie(Context c, int color)
    {
        // Contour polaire r(θ) = 0,9 + 0,1·cos(9θ) dans un carré de 100 : neuf lobes arrondis (MaterialShapes est interne).
        var path = new Android.Graphics.Path();
        for (var i = 0; i <= 360; i++)
        {
            var t = i * Math.PI / 180;
            var r = 50 * (0.9 + 0.1 * Math.Cos(9 * t));
            float x = (float)(50 + r * Math.Cos(t)), y = (float)(50 + r * Math.Sin(t));
            if (i == 0) path.MoveTo(x, y); else path.LineTo(x, y);
        }
        path.Close();
        var shape = new ShapeDrawable(new Android.Graphics.Drawables.Shapes.PathShape(path, 100, 100));
        shape.Paint!.Color = C(color);
        shape.Paint.AntiAlias = true;
        return new RotateDrawable { Drawable = shape, FromDegrees = 0, ToDegrees = 360, PivotX = 0.5f, PivotY = 0.5f, PivotXRelative = true, PivotYRelative = true };
    }

    /* ---------- Mise en page ---------- */
    public static LinearLayout V(Context c, int spacing = 0, params View?[] kids) => Box(c, Android.Widget.Orientation.Vertical, spacing, kids);
    public static LinearLayout H(Context c, int spacing = 0, params View?[] kids)
    {
        var l = Box(c, Android.Widget.Orientation.Horizontal, spacing, kids);
        l.SetGravity(GravityFlags.CenterVertical);
        return l;
    }

    static LinearLayout Box(Context c, Android.Widget.Orientation o, int spacing, View?[] kids)
    {
        var l = new LinearLayout(c) { Orientation = o };
        if (spacing > 0)
        {
            var gap = new GradientDrawable();
            if (o == Android.Widget.Orientation.Vertical) gap.SetSize(1, Dp(c, spacing)); else gap.SetSize(Dp(c, spacing), 1);
            l.SetDividerDrawable(gap);
            l.ShowDividers = ShowDividers.Middle;
        }
        foreach (var k in kids) if (k != null) l.AddView(k);
        return l;
    }

    public static LinearLayout.LayoutParams Lp(int w = Match, int h = Wrap, float weight = 0) => new(w, h, weight);

    public static T Margins<T>(T v, Context c, int l, int t, int r, int b) where T : View
    {
        var lp = v.LayoutParameters as ViewGroup.MarginLayoutParams ?? new LinearLayout.LayoutParams(Match, Wrap);
        lp.SetMargins(Dp(c, l), Dp(c, t), Dp(c, r), Dp(c, b));
        v.LayoutParameters = lp;
        return v;
    }

    public static T Pad<T>(T v, int l, int t, int r, int b) where T : View
    {
        var c = v.Context!;
        v.SetPadding(Dp(c, l), Dp(c, t), Dp(c, r), Dp(c, b));
        return v;
    }

    public static View Space(Context c, int dp) => new(c) { LayoutParameters = new LinearLayout.LayoutParams(Dp(c, dp), Dp(c, dp)) };
    public static View Fill(Context c) => new(c) { LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1) };

    /// <summary>
    /// Marges des barres système (affichage bord à bord), découpes et zones de geste, plus clavier.
    /// Le bas combine barres système et gestes pour garder FAB / nav hors de la zone de swipe.
    /// </summary>
    public static void Insets(View v, bool top, bool bottom, bool ime = false, bool sides = true)
    {
        int l = v.PaddingLeft, t = v.PaddingTop, r = v.PaddingRight, b = v.PaddingBottom;
        ViewCompat.SetOnApplyWindowInsetsListener(v, new InsetsListener((view, insets) =>
        {
            var bars = WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout() | (ime ? WindowInsetsCompat.Type.Ime() : 0);
            var i = insets.GetInsets(bars)!;
            var bottomPad = 0;
            if (bottom)
            {
                var gestures = insets.GetInsets(WindowInsetsCompat.Type.SystemGestures())!;
                bottomPad = Math.Max(i.Bottom, gestures.Bottom);
            }
            view.SetPadding(l + (sides ? i.Left : 0), t + (top ? i.Top : 0), r + (sides ? i.Right : 0), b + bottomPad);
            return insets;
        }));
    }

    /// <summary>Bandeau surface sous la barre d'état : le scroll peut passer derrière, le contenu reste lisible.</summary>
    public static View StatusBarProtection(Context c)
    {
        var scrim = new View(c);
        scrim.SetBackgroundColor(C(Page(c)));
        scrim.LayoutParameters = new FrameLayout.LayoutParams(Match, 0);
        ViewCompat.SetOnApplyWindowInsetsListener(scrim, new InsetsListener((view, insets) =>
        {
            var top = insets.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout())!.Top;
            var lp = (FrameLayout.LayoutParams)view.LayoutParameters!;
            lp.Height = top;
            view.LayoutParameters = lp;
            return insets;
        }));
        return scrim;
    }

    sealed class InsetsListener(Func<View, WindowInsetsCompat, WindowInsetsCompat> f) : Java.Lang.Object, IOnApplyWindowInsetsListener
    {
        public WindowInsetsCompat? OnApplyWindowInsets(View? v, WindowInsetsCompat? insets) => f(v!, insets!);
    }

    /* ---------- Textes ---------- */
    public static TextView Text(Context c, string text, int appearanceAttr, int? color = null, bool bold = false)
    {
        var tv = new TextView(c) { Text = text };
        var res = ResId(c, appearanceAttr);
        if (res != 0) SetAppearance(tv, res);
        tv.SetTextColor(C(color ?? OnSurface(c)));
        if (bold) tv.SetTypeface(Typeface.Create(tv.Typeface, TypefaceStyle.Bold), TypefaceStyle.Bold);
        return tv;
    }

    /// <summary>
    /// Applique un style de texte, police comprise. TextView.setTextAppearance ignore la police d'un style quand
    /// c'est une ressource (res/font) : on la charge nous-mêmes, sinon le texte reste en Roboto.
    /// </summary>
    public static void SetAppearance(TextView tv, int styleRes)
    {
        TextViewCompat.SetTextAppearance(tv, styleRes);
        using var a = tv.Context!.ObtainStyledAttributes(styleRes, [Resource.Attribute.fontFamily, Android.Resource.Attribute.FontFamily]);
        var font = a.GetResourceId(0, 0);
        if (font == 0) font = a.GetResourceId(1, 0);
        if (font == 0) return;
        // On charge directement le fichier de la graisse voulue : via la famille XML, Android retombait sur le 400.
        if (font == Resource.Font.gsf_text) font = Resource.Font.google_sans_flex_regular;
        else if (font == Resource.Font.gsf_medium) font = Resource.Font.google_sans_flex_medium;
        else if (font == Resource.Font.gsf_semibold) font = Resource.Font.google_sans_flex_semibold;
        try { if (tv.Context.Resources!.GetFont(font) is { } tf) tv.Typeface = tf; }
        catch (Android.Content.Res.Resources.NotFoundException) { }
    }

    static Typeface? mono;
    /// <summary>
    /// Chasse fixe des mots de passe, codes 2FA et clés : Google Sans Code, de la même famille que le texte. Sur un
    /// champ de saisie, le libellé et l'aide restent dans la police du texte (sinon ils passent aussi en chasse fixe).
    /// </summary>
    public static void UseMono(TextView tv)
    {
        mono ??= tv.Context!.Resources!.GetFont(Resource.Font.google_sans_code);
        tv.Typeface = mono;
        for (var p = tv.Parent; p != null; p = p.Parent)
            if (p is TextInputLayout til) { til.Typeface = tv.Context!.Resources!.GetFont(Resource.Font.google_sans_flex_regular); break; }
    }

    public static TextView Display(Context c, string t) => Text(c, t, Resource.Attribute.textAppearanceDisplaySmallEmphasized);
    public static TextView Headline(Context c, string t) => Text(c, t, Resource.Attribute.textAppearanceHeadlineSmallEmphasized);
    public static TextView Title(Context c, string t) => Text(c, t, Resource.Attribute.textAppearanceTitleMediumEmphasized);
    public static TextView Body(Context c, string t, bool muted = false) => Text(c, t, Resource.Attribute.textAppearanceBodyLarge, muted ? Muted(c) : null);
    public static TextView Small(Context c, string t, bool muted = true) => Text(c, t, Resource.Attribute.textAppearanceBodyMedium, muted ? Muted(c) : null);
    public static TextView Label(Context c, string t, int? color = null) => Text(c, t, Resource.Attribute.textAppearanceLabelLargeEmphasized, color ?? Primary(c));

    public static TextView OneLine(TextView tv) { tv.SetMaxLines(1); tv.Ellipsize = TextUtils.TruncateAt.End; return tv; }

    /// <summary>Titre de section au-dessus d'un groupe de lignes.</summary>
    /// <remarks>Aligné sur le texte des lignes en dessous (marge du groupe 16 dp + marge intérieure 16 dp).</remarks>
    public static TextView SectionTitle(Context c, string t) => Pad(Label(c, t), 32, 20, 32, 8);

    /* ---------- Icônes et boutons ---------- */
    /// <summary>
    /// Glyphe Material Symbols vectoriel : taille optique fixe, FitCenter (pas d'étirement),
    /// anti-aliasing logiciel pour rester net sur densités elevées.
    /// </summary>
    public static ImageView Icon(Context c, int res, int sizeDp = 24, int? color = null)
    {
        var px = Dp(c, sizeDp);
        var iv = new ImageView(c) { LayoutParameters = new LinearLayout.LayoutParams(px, px) };
        iv.SetScaleType(ImageView.ScaleType.FitCenter);
        iv.SetAdjustViewBounds(true);
        // Vecteurs Material Symbols : rendu logiciel = contours nets (évite le flou GPU sur petits glyphes).
        iv.SetLayerType(LayerType.Software, null);
        iv.SetImageResource(res);
        iv.ImageTintList = ColorStateList.ValueOf(C(color ?? Muted(c)));
        // Glyphe décoratif : le libellé adjacent porte le sens (a11y).
        iv.ImportantForAccessibility = ImportantForAccessibility.No;
        return iv;
    }

    public static MaterialButton Button(Context c, string text, ButtonKind kind = ButtonKind.Filled, int icon = 0, Action? click = null)
    {
        var attr = kind switch
        {
            ButtonKind.Tonal => Resource.Attribute.materialButtonTonalStyle,
            ButtonKind.Outlined => Resource.Attribute.materialButtonOutlinedStyle,
            ButtonKind.Text => Resource.Attribute.borderlessButtonStyle,
            ButtonKind.Elevated => Resource.Attribute.materialButtonElevatedStyle,
            _ => Resource.Attribute.materialButtonStyle,
        };
        var b = new MaterialButton(c, null, attr) { Text = text };
        if (icon != 0)
        {
            b.SetIconResource(icon);
            b.IconSize = Dp(c, 24);
        }
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    /// <summary>
    /// Bouton principal d'un écran plein (déverrouiller, étapes du démarrage) : taille « M » de Material 3 Expressive,
    /// 56 dp de haut et texte plus grand, pour qu'on sache tout de suite quoi toucher.
    /// </summary>
    public static MaterialButton Large(MaterialButton b)
    {
        var c = b.Context!;
        b.SetMinHeight(Dp(c, 56));
        b.InsetTop = b.InsetBottom = 0;
        b.CornerRadius = Dp(c, 28);
        // Taille et police seulement : un style de texte complet remplacerait aussi la couleur du bouton.
        b.TextSize = 16;
        b.Typeface = c.Resources!.GetFont(Resource.Font.google_sans_flex_medium);
        b.SetPadding(Dp(c, 24), 0, Dp(c, 24), 0);
        return b;
    }

    public static MaterialButton IconButton(Context c, int icon, string description, Action? click = null, ButtonKind kind = ButtonKind.Text)
    {
        var attr = kind switch
        {
            ButtonKind.Filled => Resource.Attribute.materialIconButtonFilledStyle,
            ButtonKind.Tonal => Resource.Attribute.materialIconButtonFilledTonalStyle,
            ButtonKind.Outlined => Resource.Attribute.materialIconButtonOutlinedStyle,
            _ => Resource.Attribute.materialIconButtonStyle,
        };
        var b = new MaterialButton(c, null, attr) { ContentDescription = description, TooltipText = description };
        b.SetIconResource(icon);
        // 24 dp : taille Material Symbols standard (évite le sous-échantillonnage flou des icônes trop petites).
        b.IconSize = Dp(c, 24);
        b.IconPadding = 0;
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    /* ---------- Champs de saisie ---------- */
    public static TextInputLayout Field(Context c, string hint, out TextInputEditText edit, string value = "", bool secret = false, bool multiline = false, InputTypes? input = null, string? helper = null)
    {
        var layout = new TextInputLayout(c, null, Resource.Attribute.textInputOutlinedStyle) { Hint = hint };
        // Champ plein sur la surface en retrait des pages : il ressort comme les cartes (voir Page / Raised).
        layout.BoxBackgroundColor = Raised(c);
        edit = new TextInputEditText(layout.Context!);
        edit.Text = value;
        if (secret)
        {
            edit.InputType = InputTypes.ClassText | InputTypes.TextVariationPassword;
            layout.EndIconMode = TextInputLayout.EndIconPasswordToggle;
        }
        else if (multiline)
        {
            edit.InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine | InputTypes.TextFlagCapSentences;
            edit.SetMinLines(3);
            edit.Gravity = GravityFlags.Top | GravityFlags.Start;
        }
        else edit.InputType = input ?? (InputTypes.ClassText | InputTypes.TextFlagCapSentences);
        if (helper != null) layout.HelperText = helper;
        layout.AddView(edit, new LinearLayout.LayoutParams(Match, Wrap));
        if (secret) UseMono(edit); // une fois dans le cadre : le libellé reste dans la police du texte
        layout.LayoutParameters = Lp();
        return layout;
    }

    /* ---------- Listes segmentées (Material 3 Expressive) ---------- */

    /// <summary>
    /// Groupe de lignes : coins très arrondis aux extrémités (20 dp), légers entre les lignes (4 dp), 2 dp d'écart,
    /// comme les réglages d'Android 16.
    /// </summary>
    public sealed class Group : LinearLayout
    {
        readonly int color;
        public Group(Context c, int? color = null) : base(c)
        {
            Orientation = Android.Widget.Orientation.Vertical;
            this.color = color ?? Raised(c);
            LayoutParameters = Margins(new View(c), c, 16, 0, 16, 0).LayoutParameters;
        }

        public T Add<T>(T row) where T : View
        {
            AddView(row);
            Reshape();
            return row;
        }

        public void Reshape()
        {
            var visible = Enumerable.Range(0, ChildCount).Select(GetChildAt).Where(v => v!.Visibility == ViewStates.Visible).ToList();
            for (var i = 0; i < visible.Count; i++)
            {
                var v = visible[i]!;
                float top = i == 0 ? 20 : 4, bottom = i == visible.Count - 1 ? 20 : 4;
                var shape = Shape(Context!, color, top, top, bottom, bottom);
                v.Background = v.Clickable ? Pressable(Context!, shape) : shape;
                var lp = v.LayoutParameters as LayoutParams ?? new LayoutParams(Match, Wrap);
                lp.TopMargin = i == 0 ? 0 : Dp(Context!, 2);
                v.LayoutParameters = lp;
                v.ClipToOutline = true;
            }
        }
    }

    /// <summary>
    /// Icône dans un disque teinté (réglages / catégories façon Material 3 « lively ») :
    /// fond pastel + glyphe monochrome de la même teinte.
    /// </summary>
    public static View TintedCircle(Context c, int icon, int tint, int sizeDp = 40, int iconDp = 24)
    {
        // Glyphe 24 dp dans un disque 40 dp : proportion Material Symbols (avant : 22 dp, un peu trop petit / flou).
        var frame = new FrameLayout(c) { LayoutParameters = new LinearLayout.LayoutParams(Dp(c, sizeDp), Dp(c, sizeDp)) };
        frame.Background = Round(c, WithAlpha(tint, Dark(c) ? 0x55 : 0x28), sizeDp / 2f);
        var iv = Icon(c, icon, iconDp, Dark(c) ? Lighten(tint) : tint);
        frame.AddView(iv, new FrameLayout.LayoutParams(Dp(c, iconDp), Dp(c, iconDp), GravityFlags.Center));
        return frame;
    }

    /// <summary>Fond pastel soft (bandeaux d'état) dérivé d'une teinte.</summary>
    public static int Pastel(Context c, int tint) => WithAlpha(tint, Dark(c) ? 0x33 : 0x22);

    /// <summary>Ligne : icône, titre (titleMedium), sous-titre (bodyMedium muted) et élément de fin.</summary>
    public static LinearLayout Row(Context c, string title, string? subtitle = null, int icon = 0, View? trailing = null, Action? click = null, int? iconColor = null, View? leading = null, bool tintedIcon = false)
    {
        View? lead = leading;
        if (lead == null && icon != 0)
            lead = tintedIcon && iconColor is int tint
                ? TintedCircle(c, icon, tint)
                : Icon(c, icon, 24, iconColor);
        var titleTv = OneLine(Text(c, title, Resource.Attribute.textAppearanceTitleMediumEmphasized));
        var subTv = subtitle is { Length: > 0 } ? OneLine(Small(c, subtitle)) : null;
        var text = V(c, 4, titleTv, subTv);
        text.LayoutParameters = Lp(0, Wrap, 1);
        var row = H(c, 16, lead, text, trailing);
        row.SetMinimumHeight(Dp(c, subtitle is { Length: > 0 } ? 72 : 56));
        Pad(row, 16, 12, trailing != null ? 8 : 16, 12);
        if (click != null)
        {
            row.Clickable = true;
            row.Focusable = true;
            row.Click += (_, _) => click();
            // Une seule annonce TalkBack (titre + sous-titre) ; rôle bouton.
            row.ContentDescription = subtitle is { Length: > 0 } ? $"{title}, {subtitle}" : title;
            titleTv.ImportantForAccessibility = ImportantForAccessibility.No;
            if (subTv != null) subTv.ImportantForAccessibility = ImportantForAccessibility.No;
            ViewCompat.SetAccessibilityDelegate(row, ButtonRole);
            PressScale(row, 0.98f);
        }
        return row;
    }

    /// <summary>
    /// « Fondu enchaîné » Material 3 sur une zone dont tout le contenu change (fiche du volet tablette, par
    /// exemple) : l'ancien contenu s'efface en 90 ms, le nouveau apparaît en 210 ms en grandissant de 92 à 100 %.
    /// </summary>
    public static void FadeThrough(View v, Action change)
    {
        if (ReduceMotion(v.Context!) || !v.IsAttachedToWindow || v.Width == 0) { change(); return; }
        v.Animate()!.Cancel();
        v.Animate()!.Alpha(0f).SetDuration(90).SetInterpolator(new Android.Views.Animations.LinearInterpolator()).WithEndAction(new Java.Lang.Runnable(() =>
        {
            change();
            v.ScaleX = v.ScaleY = 0.92f;
            v.Animate()!.Alpha(1f).ScaleX(1f).ScaleY(1f).SetDuration(210)
                .SetInterpolator(new AndroidX.Interpolator.View.Animation.LinearOutSlowInInterpolator()).Start();
        }))!.Start();
    }

    /// <summary>True si l'utilisateur a désactivé les animations système (durée = 0).</summary>
    public static bool ReduceMotion(Context c)
    {
        try
        {
            return Android.Provider.Settings.Global.GetFloat(c.ContentResolver!,
                Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
        }
        catch (Java.Lang.Throwable) { return false; }
    }

    /// <summary>Annonce une carte / ligne cliquable comme un bouton (TalkBack).</summary>
    public static void AsButton(View v, string description)
    {
        v.Clickable = true;
        v.Focusable = true;
        v.ContentDescription = description;
        ViewCompat.SetAccessibilityDelegate(v, ButtonRole);
    }

    static readonly AccessibilityDelegateCompat ButtonRole = new ButtonRoleA11y();

    sealed class ButtonRoleA11y : AccessibilityDelegateCompat
    {
        public override void OnInitializeAccessibilityNodeInfo(View? host, AccessibilityNodeInfoCompat? info)
        {
            base.OnInitializeAccessibilityNodeInfo(host, info);
            if (info != null) info.ClassName = "android.widget.Button";
        }
    }

    /// <summary>Titre large Material 3 (écrans Sentinelle / Réglages), scrollable avec le contenu.</summary>
    public static TextView LargeTitle(Context c, string t)
    {
        var tv = Text(c, t, Resource.Attribute.textAppearanceHeadlineLarge);
        return Pad(tv, 16, 4, 16, 4);
    }

    /// <summary>
    /// Sur largeur ≥ 600 dp, centre <paramref name="content"/> avec largeur max (~840 dp).
    /// Téléphone : renvoie le contenu tel quel (pas de redesign).
    /// </summary>
    public static View WideContent(Context c, View content, int maxDp = 840)
    {
        if ((c.Resources?.Configuration?.ScreenWidthDp ?? 0) < 600) return content;
        var outer = new FrameLayout(c);
        var maxPx = Dp(c, maxDp);
        content.LayoutParameters = new FrameLayout.LayoutParams(Match, Match, GravityFlags.CenterHorizontal);
        outer.AddView(content);
        outer.LayoutChange += (_, e) =>
        {
            var w = Math.Min(Math.Max(0, e.Right - e.Left), maxPx);
            if (content.LayoutParameters is FrameLayout.LayoutParams lp && lp.Width != w)
            {
                lp.Width = w;
                content.LayoutParameters = lp;
            }
        };
        return outer;
    }

    /// <summary>Carte remplie, coins arrondis Expressive.</summary>
    public static MaterialCardView Card(Context c, View content, int? color = null, float radiusDp = 24)
    {
        var card = new MaterialCardView(c, null, Resource.Attribute.materialCardViewFilledStyle) { Radius = Dp(c, radiusDp) };
        card.SetCardBackgroundColor(C(color ?? Raised(c)));
        card.StrokeWidth = 0;
        card.CardElevation = 0;
        card.AddView(content);
        return card;
    }

    /// <summary>Titre de section avec pastille colorée (listes / Sentinelle).</summary>
    public static View SectionHeader(Context c, string title, int icon, int tint)
    {
        var label = Text(c, title, Resource.Attribute.textAppearanceTitleMediumEmphasized);
        var row = H(c, 12, TintedCircle(c, icon, tint, 32, 20), label);
        return Pad(row, 20, 16, 20, 8);
    }

    /* ---------- Messages et dialogues ---------- */
    public static void Snack(View anchor, string text, string? action = null, Action? onAction = null)
    {
        var s = Snackbar.Make(anchor, text, onAction != null ? Snackbar.LengthLong : Snackbar.LengthShort);
        if (action != null && onAction != null) s.SetAction(action, _ => onAction());
        s.Show();
    }

    public static Task<bool> ConfirmAsync(Context c, string title, string message, string ok, bool destructive = false, string? cancel = null)
    {
        var tcs = new TaskCompletionSource<bool>();
        var d = new MaterialAlertDialogBuilder(c).SetTitle(title)!.SetMessage(message)!
            .SetPositiveButton(ok, (_, _) => tcs.TrySetResult(true))!
            .SetNegativeButton(cancel ?? T("Annuler"), (_, _) => tcs.TrySetResult(false))!
            .SetOnCancelListener(new CancelListener(() => tcs.TrySetResult(false)))!
            .Show()!;
        if (destructive) d.GetButton((int)DialogButtonType.Positive)?.SetTextColor(C(Error(c)));
        return tcs.Task;
    }

    public static Task InfoAsync(Context c, string title, string message)
    {
        var tcs = new TaskCompletionSource();
        new MaterialAlertDialogBuilder(c).SetTitle(title)!.SetMessage(message)!
            .SetPositiveButton(T("OK"), (_, _) => tcs.TrySetResult())!
            .SetOnCancelListener(new CancelListener(() => tcs.TrySetResult()))!.Show();
        return tcs.Task;
    }

    public static Task<string?> PromptAsync(Context c, string title, string hint, string value = "", bool secret = false, string? ok = null, string? message = null, InputTypes? input = null)
    {
        var tcs = new TaskCompletionSource<string?>();
        var field = Field(c, hint, out var edit, value, secret, input: input);
        var box = V(c, 12, message != null ? Body(c, message, muted: true) : null, field);
        Pad(box, 24, 8, 24, 0);
        var d = new MaterialAlertDialogBuilder(c).SetTitle(title)!.SetView(box)!
            .SetPositiveButton(ok ?? T("OK"), (_, _) => tcs.TrySetResult(edit.Text ?? ""))!
            .SetNegativeButton(T("Annuler"), (_, _) => tcs.TrySetResult(null))!
            .SetOnCancelListener(new CancelListener(() => tcs.TrySetResult(null)))!.Create();
        d.Window?.SetSoftInputMode(SoftInput.StateVisible);
        d.Show();
        edit.RequestFocus();
        return tcs.Task;
    }

    /// <summary>
    /// Choix dans une liste : feuille du bas (Material 3) plutôt qu'une boîte de dialogue, comme les apps Google.
    /// Le choix en cours est coché. Renvoie l'index choisi, ou -1 si la feuille est fermée sans choisir.
    /// </summary>
    public static Task<int> ChoiceAsync(Context c, string title, IReadOnlyList<string> items, int selected = -1)
    {
        var tcs = new TaskCompletionSource<int>();
        var sheet = new Google.Android.Material.BottomSheet.BottomSheetDialog(c);
        var group = new Group(c, ContainerHigh(c));
        for (var i = 0; i < items.Count; i++)
        {
            var k = i;
            var check = i == selected ? Icon(c, Resource.Drawable.ms_check, 24, Primary(c)) : null;
            var row = group.Add(Row(c, items[i], trailing: check, click: () => { tcs.TrySetResult(k); sheet.Dismiss(); }));
            if (i == selected) row.Selected = true;
        }
        var header = Pad(Text(c, title, Resource.Attribute.textAppearanceTitleLarge), 24, 4, 24, 16);
        group.LayoutParameters = Lp();
        Margins(group, c, 16, 0, 16, 24);
        var scroll = new AndroidX.Core.Widget.NestedScrollView(c);
        scroll.AddView(V(c, 0, header, group));
        sheet.SetContentView(scroll);
        sheet.DismissEvent += (_, _) => tcs.TrySetResult(-1);
        sheet.Show();
        return tcs.Task;
    }

    /// <summary>Choix d'une feuille à groupes : section (null = sans titre), libellé, pastille de couleur, nombre, appui long.</summary>
    public sealed record ChoiceItem(string? Section, string Label, int? Swatch = null, int Count = -1, Action? LongPress = null);

    /// <summary>
    /// Feuille du bas à groupes (0.4.2, « Afficher ») : un bloc arrondi par section, son titre au-dessus, coche sur
    /// le choix en cours, nombre d'éléments à droite. Un changement de section ouvre un nouveau bloc.
    /// </summary>
    public static Task<int> SectionedChoiceAsync(Context c, string title, IReadOnlyList<ChoiceItem> items, int selected = -1)
    {
        var tcs = new TaskCompletionSource<int>();
        var sheet = new Google.Android.Material.BottomSheet.BottomSheetDialog(c);
        var column = V(c, 0, Pad(Text(c, title, Resource.Attribute.textAppearanceTitleLarge), 24, 4, 24, 16));
        Group? group = null;
        string? section = "\0";
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (group == null || it.Section != section)
            {
                section = it.Section;
                if (section is { Length: > 0 }) column.AddView(SectionTitle(c, section));
                else if (group != null) column.AddView(Space(c, 12));
                group = new Group(c, ContainerHigh(c));
                column.AddView(group);
            }
            var k = i;
            View? lead = null;
            if (it.Swatch is int sw)
            {
                lead = new View(c) { Background = Round(c, sw, 4), ImportantForAccessibility = ImportantForAccessibility.No };
                lead.LayoutParameters = new LinearLayout.LayoutParams(Dp(c, 12), Dp(c, 12)) { Gravity = GravityFlags.CenterVertical };
            }
            View? trail = i == selected ? Icon(c, Resource.Drawable.ms_check, 24, Primary(c))
                : it.Count >= 0 ? Small(c, it.Count.ToString(System.Globalization.CultureInfo.CurrentCulture)) : null;
            var row = group.Add(Row(c, it.Label, leading: lead, trailing: trail, click: () => { tcs.TrySetResult(k); sheet.Dismiss(); }));
            if (i == selected) row.Selected = true;
            if (it.LongPress is { } lp)
            {
                row.LongClickable = true;
                row.LongClick += (_, e) => { e.Handled = true; sheet.Dismiss(); lp(); };
            }
        }
        if (group != null) Margins(group, c, 16, 0, 16, 24);
        var scroll = new AndroidX.Core.Widget.NestedScrollView(c);
        scroll.AddView(column);
        sheet.SetContentView(scroll);
        sheet.DismissEvent += (_, _) => tcs.TrySetResult(-1);
        sheet.Show();
        return tcs.Task;
    }

    sealed class CancelListener(Action a) : Java.Lang.Object, IDialogInterfaceOnCancelListener
    {
        public void OnCancel(IDialogInterface? dialog) => a();
    }

    /* ---------- Avatars ---------- */

    /// <summary>Pastille d'un élément : logo du site s'il est en cache, sinon tuile de couleur avec l'icône de la catégorie.</summary>
    public static View Avatar(Context c, VaultItem it, int sizeDp = 44)
    {
        var size = Dp(c, sizeDp);
        var frame = new FrameLayout(c) { LayoutParameters = new LinearLayout.LayoutParams(size, size) };
        var color = CategoryColor(it.Category);
        if (SiteLogos.Get(it) is { } bmp)
        {
            frame.Background = Round(c, unchecked((int)0xFFFFFFFF), sizeDp * 0.3f);
            frame.ClipToOutline = true;
            var iv = new ImageView(c);
            iv.SetImageBitmap(bmp);
            iv.SetScaleType(ImageView.ScaleType.FitCenter);
            var pad = Dp(c, sizeDp / 6f);
            iv.SetPadding(pad, pad, pad, pad);
            frame.AddView(iv, new FrameLayout.LayoutParams(Match, Match));
            if (Dark(c) == false) frame.Background = Round(c, unchecked((int)0xFFFFFFFF), sizeDp * 0.3f);
            frame.Elevation = 0;
            frame.Foreground = Stroke(c, sizeDp * 0.3f);
        }
        else
        {
            frame.Background = Round(c, WithAlpha(color, Dark(c) ? 0x40 : 0x22), sizeDp * 0.3f);
            var icon = Icon(c, CategoryIcon(it.Category), (int)(sizeDp * 0.5), Dark(c) ? Lighten(color) : color);
            frame.AddView(icon, new FrameLayout.LayoutParams(Dp(c, sizeDp * 0.5f), Dp(c, sizeDp * 0.5f), GravityFlags.Center));
        }
        return frame;
    }

    static Drawable Stroke(Context c, float radius)
    {
        var d = new GradientDrawable();
        d.SetCornerRadius(Dp(c, radius));
        d.SetStroke(Dp(c, 1), C(Attr(c, Resource.Attribute.colorOutlineVariant)));
        return d;
    }

    public static int Lighten(int color)
    {
        var hsv = new float[3];
        Color.ColorToHSV(C(color), hsv);
        hsv[2] = Math.Min(1f, hsv[2] + 0.3f);
        hsv[1] *= 0.8f;
        return Color.HSVToColor(hsv);
    }

    /// <summary>Initiales sur un disque (profil).</summary>
    public static TextView Initials(Context c, string name, int sizeDp = 40)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        var tv = Text(c, initials.Length > 0 ? initials : "?", Resource.Attribute.textAppearanceTitleMediumEmphasized, Attr(c, Resource.Attribute.colorOnPrimaryContainer));
        tv.Gravity = GravityFlags.Center;
        tv.Background = Round(c, Attr(c, Resource.Attribute.colorPrimaryContainer), sizeDp / 2f);
        tv.LayoutParameters = new LinearLayout.LayoutParams(Dp(c, sizeDp), Dp(c, sizeDp));
        return tv;
    }
}

/// <summary>Écouteur de clic Java pour les API sans événement C#.</summary>
sealed class ClickListener(Action a) : Java.Lang.Object, Android.Views.View.IOnClickListener
{
    public void OnClick(Android.Views.View? v) => a();
}
