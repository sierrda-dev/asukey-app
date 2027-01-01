using System.Net;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.CoordinatorLayout.Widget;
using AndroidX.Core.Content;
using AndroidX.Core.Widget;
using Asukey.Core.Model;
using Asukey.Core.Passkeys;
using Asukey.Core.Security;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using Google.Android.Material.AppBar;
using Google.Android.Material.Behavior;
using Google.Android.Material.Chip;
using Google.Android.Material.FloatingActionButton;
using Google.Android.Material.FloatingToolbar;
using Google.Android.Material.ProgressIndicator;
using static Asukey.Droid.L10n;

namespace Asukey.Droid.UI;

/// <summary>
/// Fiche d'un élément (liste ou activité) : grand titre qui se replie, sécurité de connexion,
/// champs, 2FA, clés d'accès, pièces jointes, historique. Host = BaseActivity pour SAF / FileProvider.
/// </summary>
sealed class ItemDetailPage
{
    readonly BaseActivity a;
    readonly Action onClose;
    string id;

    /// <summary>Élément affiché (pour le rouvrir après un changement de disposition).</summary>
    public string ItemId => id;
    public View View { get; }
    LinearLayout body = null!;
    MaterialToolbar toolbar = null!;
    CollapsingToolbarLayout collapsing = null!;
    readonly LinearLayout dock;
    readonly Handler ticker = new(Looper.MainLooper!);
    readonly List<Action> perSecond = [];
    Java.Lang.Runnable? tick;
    bool built;
    bool ticking;

    VaultSession S => App.Session!;

    public ItemDetailPage(BaseActivity a, string id, Action onClose)
    {
        this.a = a;
        this.id = id;
        this.onClose = onClose;

        var coord = new CoordinatorLayout(a);
        coord.SetBackgroundColor(Ui.C(Ui.Page(a)));
        var appbar = new AppBarLayout(a);
        appbar.SetBackgroundColor(Ui.C(Ui.Page(a)));
        collapsing = new CollapsingToolbarLayout(a, null, Resource.Attribute.collapsingToolbarLayoutLargeStyle);
        toolbar = new MaterialToolbar(a);
        toolbar.SetNavigationIcon(Resource.Drawable.ms_arrow_back);
        toolbar.NavigationContentDescription = T("Retour");
        toolbar.NavigationClick += (_, _) => onClose();
        collapsing.AddView(toolbar, new CollapsingToolbarLayout.LayoutParams(Ui.Match, Ui.Dp(a, 64)) { CollapseMode = CollapsingToolbarLayout.LayoutParams.CollapseModePin });
        appbar.AddView(collapsing, new AppBarLayout.LayoutParams(Ui.Match, Ui.Wrap) { ScrollFlags = AppBarLayout.LayoutParams.ScrollFlagScroll | AppBarLayout.LayoutParams.ScrollFlagExitUntilCollapsed });
        coord.AddView(appbar, new CoordinatorLayout.LayoutParams(Ui.Match, Ui.Wrap));

        var scroll = new NestedScrollView(a);
        body = Ui.V(a, 0);
        Ui.Pad(body, 0, 8, 0, 120);
        scroll.AddView(body);
        coord.AddView(scroll, new CoordinatorLayout.LayoutParams(Ui.Match, Ui.Match) { Behavior = new AppBarLayout.ScrollingViewBehavior() });

        // Barre d'outils flottante (Material 3 Expressive) et bouton Modifier : se cachent quand on descend.
        dock = Ui.H(a, 12);
        var hide = new HideViewOnScrollBehavior();
        hide.SetViewEdge(HideViewOnScrollBehavior.EdgeBottom);
        coord.AddView(dock, new CoordinatorLayout.LayoutParams(Ui.Wrap, Ui.Wrap)
        {
            Gravity = (int)(GravityFlags.Bottom | GravityFlags.CenterHorizontal), BottomMargin = Ui.Dp(a, 16), Behavior = hide,
        });
        View = coord;
        built = true;
        App.Changed += Build;
        Build();
    }

    public void Show(string newId)
    {
        id = newId;
        Build();
        StartTicker();
    }

    public void Detach()
    {
        if (!built) return;
        StopTicker();
        App.Changed -= Build;
        built = false;
    }

    public void StartTicker()
    {
        if (ticking) return;
        ticking = true;
        tick = new Java.Lang.Runnable(() => { foreach (var act in perSecond.ToList()) act(); ticker.PostDelayed(tick!, 1000); });
        ticker.Post(tick);
    }

    public void StopTicker()
    {
        if (tick != null) ticker.RemoveCallbacks(tick);
        ticking = false;
    }

    void Build()
    {
        if (App.Session is not { } s) return;
        if (s.Get(id) is not { } it) { onClose(); return; }
        var canEdit = s.CanEdit(it.VaultId);
        perSecond.Clear();
        body.RemoveAllViews();
        collapsing.Title = it.Title;
        BuildMenu(it, canEdit);

        // En-tête : logo, catégorie, coffre.
        var chips = Ui.H(a, 8, Chip(Ui.CategoryLabel(it.Category), Ui.CategoryIcon(it.Category)), Chip(App.VaultName(it.VaultId), Resource.Drawable.ms_folder));
        var head = Ui.H(a, 16, Ui.Avatar(a, it, 56), chips);
        Ui.Pad(head, 20, 0, 20, 8);
        body.AddView(head);

        if (it.DeletedAt != null) body.AddView(TrashBanner(it, canEdit));
        else if (it.Archived == true) body.AddView(Banner(T("Élément archivé : il n'apparaît plus dans la liste ni dans le remplissage."), T("Désarchiver"), () => S.Archive(it.Id, false)));

        if (SignInSecurity(it, canEdit) is { } sec) body.AddView(sec);
        // Changement commencé : la fiche garde l'ancien mot de passe, on propose de finir.
        if (it.Pending != null && it.DeletedAt == null && canEdit)
            body.AddView(Banner(T("Changement de mot de passe commencé. Cette fiche garde l'ancien jusqu'à ta confirmation."), T("Reprendre"), () => ItemActions.ChangePassword(a, it.Id)));
        Issues(it, canEdit);

        // Champs principaux.
        var fields = new Ui.Group(a);
        foreach (var d in FieldDefs.For(it.Category))
        {
            var v = it.Field(d.Key);
            if (v.Length == 0) continue;
            fields.Add(FieldRow(it, d.Label, v, d.Kind, d.Key));
        }
        if (it.Category == Categories.Login && it.Passkeys is { Count: > 0 } pks)
            foreach (var pk in pks)
            {
                var k = pk;
                var row = Ui.Row(a, T("Clé d'accès"), $"{pk.RpId} · {(pk.UserName.Length > 0 ? pk.UserName + " · " : "")}{T("créée le {0}", Date(pk.Created))}",
                    Resource.Drawable.ms_passkey, canEdit ? Ui.IconButton(a, Resource.Drawable.ms_delete, T("Supprimer la clé d'accès"), () => _ = RemovePasskeyAsync(it, k)) : null, iconColor: Ui.StepPasskey(a));
                fields.Add(row);
            }
        if (fields.ChildCount > 0) { body.AddView(Ui.Space(a, 8)); body.AddView(fields); }

        // Champs personnalisés.
        if (it.Custom.Count > 0)
        {
            var custom = new Ui.Group(a);
            foreach (var cf in it.Custom.Where(x => x.Value.Length > 0))
                custom.Add(FieldRow(it, cf.Label.Length > 0 ? cf.Label : T("Champ"), cf.Value, cf.Type switch
                {
                    "secret" => FieldKind.Secret, "url" => FieldKind.Url, "email" => FieldKind.Email, "totp" => FieldKind.Totp, _ => FieldKind.Text,
                }, "custom:" + cf.Id));
            if (custom.ChildCount > 0) { body.AddView(Ui.SectionTitle(a, T("Autres champs"))); body.AddView(custom); }
        }

        // Notes.
        if (it.Notes.Length > 0)
        {
            body.AddView(Ui.SectionTitle(a, T("Notes")));
            var notes = Ui.Body(a, it.Notes);
            notes.SetTextIsSelectable(true);
            body.AddView(Ui.Margins(Ui.Card(a, Ui.Pad(notes, 20, 16, 20, 16)), a, 16, 0, 16, 0));
        }

        // Tags.
        if (it.Tags.Count > 0)
        {
            var group = new ChipGroup(a);
            foreach (var t in it.Tags) group.AddView(Chip("# " + t, 0));
            body.AddView(Ui.Pad(group, 20, 16, 20, 0));
        }

        Attachments(it, canEdit);
        Details(it, canEdit);
        BuildDock(it, canEdit);
    }

    /* ---------- Barre d'outils flottante ---------- */

    /// <summary>
    /// Les gestes les plus fréquents à portée de pouce : copier l'identifiant, le mot de passe, le code 2FA, ouvrir le
    /// site (ou les premiers champs utiles des autres catégories), et le bouton Modifier à côté, comme les apps Google.
    /// </summary>
    void BuildDock(VaultItem it, bool canEdit)
    {
        dock.RemoveAllViews();
        var actions = new List<View>();
        if (it.DeletedAt == null)
        {
            foreach (var d in FieldDefs.For(it.Category))
            {
                if (actions.Count == 3) break;
                if (d.Kind is FieldKind.SignIn or FieldKind.Url or FieldKind.Multiline) continue;
                if (d.Key == "email" && it.Field("username").Length > 0) continue;
                var raw = d.Kind == FieldKind.Totp ? Search.TotpSource(it) : it.Field(d.Key);
                if (raw.Length == 0) continue;
                var def = d;
                var icon = def.Key switch
                {
                    "username" => Resource.Drawable.ms_person, "email" => Resource.Drawable.ms_mail, "number" => Resource.Drawable.ms_credit_card,
                    "iban" => Resource.Drawable.ms_account_balance, "ssid" => Resource.Drawable.ms_wifi,
                    _ => def.Kind == FieldKind.Totp ? Resource.Drawable.ms_timer : FieldDefs.IsSecret(def) ? Resource.Drawable.ms_password : Resource.Drawable.ms_content_copy,
                };
                actions.Add(Ui.IconButton(a, icon, T("Copier : {0}", def.Label), () =>
                {
                    var v = def.Kind == FieldKind.Totp ? Search.Totp(raw)?.Code ?? "" : def.Key is "number" or "iban" ? raw.Replace(" ", "", StringComparison.Ordinal) : raw;
                    if (v.Length > 0) ItemActions.Copy(body, it, def.Label, v, FieldDefs.IsSecret(def));
                }));
            }
            if (it.Field("url") is { Length: > 0 } url)
                actions.Add(Ui.IconButton(a, Resource.Drawable.ms_open_in_new, T("Ouvrir le site"), () => Flows.OpenUrl(a, url)));
        }
        if (actions.Count > 0)
        {
            var bar = new FloatingToolbarLayout(a);
            var row = Ui.H(a, 4, [.. actions]);
            Ui.Pad(row, 8, 8, 8, 8);
            bar.AddView(row);
            dock.AddView(bar);
        }
        if (canEdit && it.DeletedAt == null)
        {
            var fab = new FloatingActionButton(a) { ContentDescription = T("Modifier"), TooltipText = T("Modifier") };
            fab.SetImageResource(Resource.Drawable.ms_edit);
            fab.Click += (_, _) => ItemActions.Edit(a, it.Id);
            dock.AddView(fab);
        }
        dock.Visibility = dock.ChildCount > 0 ? ViewStates.Visible : ViewStates.Gone;
    }

    View Chip(string text, int icon)
    {
        // Étiquette pleine et tonale (pas de contour) : informative, pas un bouton.
        var chip = new Chip(a, null, Resource.Attribute.chipStyle) { Text = text, Clickable = false, Focusable = false };
        chip.ChipStrokeWidth = 0;
        chip.ChipBackgroundColor = Android.Content.Res.ColorStateList.ValueOf(Ui.C(Ui.Attr(a, Resource.Attribute.colorSecondaryContainer)));
        chip.SetTextColor(Ui.C(Ui.Attr(a, Resource.Attribute.colorOnSecondaryContainer)));
        if (icon != 0)
        {
            chip.SetChipIconResource(icon);
            chip.ChipIconVisible = true;
            chip.ChipIconTint = Android.Content.Res.ColorStateList.ValueOf(Ui.C(Ui.Attr(a, Resource.Attribute.colorOnSecondaryContainer)));
        }
        return chip;
    }

    View Banner(string text, string action, Action act)
    {
        var card = Ui.Card(a, Ui.Pad(Ui.V(a, 8, Ui.Body(a, text), Ui.H(a, 0, Ui.Fill(a), Ui.Button(a, action, ButtonKind.Tonal, 0, act))), 20, 16, 16, 8),
            Ui.Attr(a, Resource.Attribute.colorSecondaryContainer));
        return Ui.Margins(card, a, 16, 8, 16, 8);
    }

    View TrashBanner(VaultItem it, bool canEdit)
    {
        var restore = Ui.Button(a, T("Restaurer"), ButtonKind.Tonal, Resource.Drawable.ms_restore_from_trash, () => S.Restore(it.Id));
        var purge = Ui.Button(a, T("Supprimer définitivement"), ButtonKind.Text, 0, async () =>
        {
            if (await Ui.ConfirmAsync(a, T("Supprimer définitivement ?"), T("« {0} » et ses pièces jointes seront effacés de tous tes appareils.", it.Title), T("Supprimer"), destructive: true))
            { S.Purge(it.Id); onClose(); }
        });
        purge.SetTextColor(Ui.C(Ui.Error(a)));
        var col = Ui.V(a, 8, Ui.Body(a, T("Dans la corbeille depuis le {0}.", Date(it.DeletedAt ?? 0))), canEdit ? Ui.H(a, 8, Ui.Fill(a), purge, restore) : null);
        return Ui.Margins(Ui.Card(a, Ui.Pad(col, 20, 16, 16, 8), Ui.Attr(a, Resource.Attribute.colorErrorContainer)), a, 16, 8, 16, 8);
    }

    /* ---------- Champs ---------- */
    View FieldRow(VaultItem it, string label, string value, FieldKind kind, string key)
    {
        var c = a;
        var secret = kind is FieldKind.Secret or FieldKind.Generated;
        var shown = !secret;
        var valueView = Ui.Body(c, "");
        valueView.SetTextIsSelectable(false);
        if (secret || kind == FieldKind.Totp) Ui.UseMono(valueView);
        var labelView = Ui.Small(c, label);
        var text = Ui.V(c, 2, labelView, valueView);
        text.LayoutParameters = Ui.Lp(0, Ui.Wrap, 1);
        var trailing = Ui.H(c, 0);
        var copyValue = value;
        void Render()
        {
            valueView.Text = kind switch
            {
                FieldKind.Totp => Search.Totp(value) is { } otp ? Search.Spaced(otp.Code) : T("Code 2FA invalide"),
                FieldKind.SignIn => T("Avec {0}", value),
                _ when secret && !shown => new string('•', Math.Min(12, Math.Max(8, value.Length))),
                _ => value,
            };
        }
        Render();

        if (kind == FieldKind.Totp && Search.Totp(value) is { } first)
        {
            var ring = new CircularProgressIndicator(c) { Max = first.Period, IndicatorSize = Ui.Dp(c, 28), TrackThickness = Ui.Dp(c, 4) };
            ring.SetProgressCompat(first.Left, false);
            trailing.AddView(ring);
            perSecond.Add(() =>
            {
                if (Search.Totp(value) is not { } now) return;
                valueView.Text = Search.Spaced(now.Code);
                ring.SetProgressCompat(now.Left, true);
                ring.SetIndicatorColor(now.Left <= 5 ? Ui.Error(c) : Ui.Primary(c));
            });
        }
        if (secret)
        {
            Google.Android.Material.Button.MaterialButton eye = null!;
            eye = Ui.IconButton(c, Resource.Drawable.ms_visibility, T("Afficher"), () =>
            {
                shown = !shown;
                eye.SetIconResource(shown ? Resource.Drawable.ms_visibility_off : Resource.Drawable.ms_visibility);
                if (shown) S.LogAccess("reveal", it, label);
                Render();
            });
            trailing.AddView(eye);
        }
        if (kind == FieldKind.Url) trailing.AddView(Ui.IconButton(c, Resource.Drawable.ms_open_in_new, T("Ouvrir"), () => Flows.OpenUrl(c, value)));
        if (kind != FieldKind.SignIn)
            trailing.AddView(Ui.IconButton(c, Resource.Drawable.ms_content_copy, T("Copier"), () =>
            {
                var v = kind == FieldKind.Totp ? Search.Totp(value)?.Code ?? "" : key == "number" ? copyValue.Replace(" ", "", StringComparison.Ordinal) : copyValue;
                ItemActions.Copy(valueView, it, label, v, secret || kind == FieldKind.Totp);
            }));

        var col = Ui.V(c, 6, Ui.H(c, 12, text, trailing));
        // Robustesse sous le mot de passe : pastille teintée et jauge, comme sur Windows.
        if (key == "password")
        {
            var st = Strength.Evaluate(value);
            var color = st.Score >= 3 ? Ui.Good(c) : st.Score == 2 ? Ui.StepTwoFactor(c) : st.Score == 1 ? Ui.Warn(c) : Ui.Error(c);
            var pill = Ui.Text(c, T(st.Label), Resource.Attribute.textAppearanceLabelMediumEmphasized, color);
            pill.Background = Ui.Round(c, Ui.WithAlpha(color, 0x26), 10);
            Ui.Pad(pill, 10, 3, 10, 3);
            var pills = Ui.H(c, 8, pill);
            if (it.PwChanged is { } ch && ch > 0) pills.AddView(Ui.Small(c, T("changé le {0}", Date(ch))));
            col.AddView(pills);
        }
        Ui.Pad(col, 16, 12, 8, 12);
        col.SetMinimumHeight(Ui.Dp(c, 72));
        col.Clickable = true; col.Focusable = true;
        col.Click += (_, _) =>
        {
            var v = kind == FieldKind.Totp ? Search.Totp(value)?.Code ?? "" : kind == FieldKind.Url || kind == FieldKind.SignIn ? value : key == "number" ? value.Replace(" ", "", StringComparison.Ordinal) : value;
            if (kind == FieldKind.SignIn) return;
            ItemActions.Copy(valueView, it, label, v, secret || kind == FieldKind.Totp);
        };
        return col;
    }

    /* ---------- Sécurité de connexion (parcours mot de passe → 2FA → clé d'accès) ---------- */
    static (bool Accepts, string? Go) PasskeyOffer(VaultItem it)
    {
        var url = it.Field("url");
        var known = ServiceCatalog.ForUrl(url);
        var listed = PasskeyDirectory.ForUrl(url);
        if (known?.Passkey != true && listed == null) return (false, null);
        var target = listed?.Documentation ?? listed?.Url ?? (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url : null);
        return (true, target);
    }

    View? SignInSecurity(VaultItem it, bool canEdit)
    {
        if (it.Category != Categories.Login || it.DeletedAt != null) return null;
        var c = a;
        var hasPw = it.Field("password").Length > 0;
        var hasPk = (it.Passkeys?.Count ?? 0) > 0;
        var has2fa = Search.TotpSource(it).Length > 0;
        if (!hasPw && !hasPk) return null;
        var level = hasPk ? 3 : has2fa ? 2 : 1;
        var (pkAccepted, pkGo) = PasskeyOffer(it);
        var pkOpen = !hasPk && pkAccepted && it.Ignore?.Contains("passkey") != true;
        var tfaOpen = !has2fa && App.Report()?.TwoFactor.Contains(it.Id) == true && it.Ignore?.Contains("twofa") != true;
        var (title, line) = level switch
        {
            3 => (T("Connexion maximale"), T("Ta biométrie suffit, rien à retenir ni à voler.")),
            2 => (T("Connexion renforcée"), T("Un code à usage unique protège ton mot de passe.")),
            _ => (T("Connexion simple"), T("Seul le mot de passe protège ce compte.")),
        };
        var actionAt = level < 3 && pkOpen && pkGo != null ? 2 : level < 2 && tfaOpen && canEdit ? 1 : -1;
        var steps = new (string Label, bool On, int Color)[]
        {
            (T("Mot de passe"), hasPw, Ui.StepPassword(c)), ("2FA", has2fa, Ui.StepTwoFactor(c)), (T("Clé d'accès"), hasPk, Ui.StepPasskey(c)),
        };
        var row = Ui.H(c, 0);
        row.SetGravity(GravityFlags.Top);
        for (var i = 0; i < 3; i++)
        {
            if (i > 0)
            {
                // Trait qui relie deux étapes, coloré quand les deux sont configurées.
                var line2 = new View(c) { LayoutParameters = new LinearLayout.LayoutParams(0, Ui.Dp(c, 2), 1) };
                ((LinearLayout.LayoutParams)line2.LayoutParameters).TopMargin = Ui.Dp(c, 17);
                line2.Background = Ui.Round(c, steps[i].On && steps[i - 1].On ? Ui.WithAlpha(steps[i].Color, 0x80) : Ui.Attr(c, Resource.Attribute.colorOutlineVariant), 1);
                row.AddView(line2);
            }
            var s = steps[i];
            var isAction = i == actionAt;
            var dot = new FrameLayout(c);
            var size = Ui.Dp(c, 36);
            if (s.On)
            {
                dot.Background = Ui.Round(c, Ui.WithAlpha(s.Color, Ui.Dark(c) ? 0x38 : 0x1F), 18);
                dot.AddView(Ui.Icon(c, Resource.Drawable.ms_check, 18, s.Color), new FrameLayout.LayoutParams(Ui.Dp(c, 18), Ui.Dp(c, 18), GravityFlags.Center));
            }
            else
            {
                var ring = new Android.Graphics.Drawables.GradientDrawable();
                ring.SetShape(Android.Graphics.Drawables.ShapeType.Oval);
                ring.SetStroke(Ui.Dp(c, 1.5f), Ui.C(isAction ? Ui.Primary(c) : Ui.Attr(c, Resource.Attribute.colorOutline)), Ui.Dp(c, 3), Ui.Dp(c, 3));
                dot.Background = ring;
                if (isAction) dot.AddView(Ui.Icon(c, Resource.Drawable.ms_add, 18, Ui.Primary(c)), new FrameLayout.LayoutParams(Ui.Dp(c, 18), Ui.Dp(c, 18), GravityFlags.Center));
            }
            dot.LayoutParameters = new LinearLayout.LayoutParams(size, size) { Gravity = GravityFlags.CenterHorizontal };
            var label = Ui.Text(c, s.Label, s.On || isAction ? Resource.Attribute.textAppearanceLabelLargeEmphasized : Resource.Attribute.textAppearanceLabelLarge,
                s.On ? Ui.OnSurface(c) : isAction ? Ui.Primary(c) : Ui.Muted(c));
            label.Gravity = GravityFlags.CenterHorizontal;
            var step = Ui.V(c, 6, dot, label);
            step.SetGravity(GravityFlags.CenterHorizontal);
            step.LayoutParameters = new LinearLayout.LayoutParams(Ui.Dp(c, 84), Ui.Wrap);
            if (isAction)
            {
                Ui.Ripple(step);
                var kind = i == 2 ? "passkey" : "twofa";
                step.ContentDescription = i == 2 ? T("Ajouter une clé d'accès") : T("Activer le 2FA");
                step.Click += (_, _) =>
                {
                    if (kind == "passkey" && pkGo != null)
                        _ = Ui.InfoAsync(c, T("Ajouter une clé d'accès"), T("Crée-la dans les réglages de sécurité du site : asukey l'enregistrera ici si tu l'as choisi comme fournisseur de clés d'accès."))
                            .ContinueWith(_ => a.RunOnUiThread(() => Flows.OpenUrl(c, pkGo)));
                    else ItemActions.Edit(c, it.Id);
                };
                step.LongClick += async (_, _) =>
                {
                    if (canEdit && await Ui.ConfirmAsync(c, T("Ne plus proposer ?"), T("La suggestion est rangée avec les alertes ignorées de la Sentinelle."), T("Ne plus proposer")))
                    { S.SetAlertIgnored(it.Id, kind, true); App.InvalidateReport(); }
                };
            }
            row.AddView(step);
        }
        var head = Ui.V(c, 2, Ui.Title(c, title), Ui.Small(c, line));
        var col = Ui.V(c, 16, head, row);
        return Ui.Margins(Ui.Card(c, Ui.Pad(col, 20, 16, 20, 16)), c, 16, 8, 16, 0);
    }

    /* ---------- Alertes de la Sentinelle pour cet élément ---------- */
    void Issues(VaultItem it, bool canEdit)
    {
        if (App.Report() is not { } r || it.DeletedAt != null) return;
        var issues = r.IssuesFor(it.Id).Where(k => k is not ("twofa" or "passkey")).ToList();
        if (issues.Count == 0) return;
        var g = new Ui.Group(a, Ui.Attr(a, Resource.Attribute.colorErrorContainer));
        foreach (var k in issues)
        {
            var kind = k;
            var (title, sub) = k switch
            {
                "breached" => (T("Mot de passe compromis"), T("Il apparaît dans une fuite de données : change-le.")),
                "weak" => (T("Mot de passe faible"), T("Facile à deviner : génères-en un plus long.")),
                "reused" => (T("Mot de passe réutilisé"), T("Utilisé ailleurs : une fuite sur un site ouvre les autres.")),
                "insecure" => (T("Site non sécurisé"), T("L'adresse commence par http://.")),
                "old" => (T("Mot de passe ancien"), T("Pas changé depuis plus d'un an.")),
                "expiring" => (T("Expire bientôt"), T("Pense à le renouveler.")),
                "duplicate" => (T("Doublon"), T("Un autre élément a le même site et le même identifiant.")),
                _ => (k, ""),
            };
            g.Add(Ui.Row(a, title, sub, Resource.Drawable.ms_warning, canEdit ? Ui.Button(a, T("Ignorer"), ButtonKind.Text, 0, () => { S.SetAlertIgnored(it.Id, kind, true); App.InvalidateReport(); }) : null,
                iconColor: Ui.Attr(a, Resource.Attribute.colorOnErrorContainer)));
        }
        if (canEdit && it.Pending == null && issues.Any(k => k is "breached" or "weak" or "reused" or "old"))
            g.Add(Ui.Row(a, T("Changer ce mot de passe pas à pas"), null, Resource.Drawable.ms_lock_reset, Ui.Icon(a, Resource.Drawable.ms_chevron_right, 22), () => ItemActions.ChangePassword(a, it.Id),
                iconColor: Ui.Attr(a, Resource.Attribute.colorOnErrorContainer)));
        body.AddView(Ui.Space(a, 8));
        body.AddView(g);
    }

    /* ---------- Pièces jointes ---------- */
    void Attachments(VaultItem it, bool canEdit)
    {
        var list = it.Attachments ?? [];
        if (list.Count == 0 && (!canEdit || it.DeletedAt != null)) return;
        body.AddView(Ui.SectionTitle(a, T("Pièces jointes")));
        var g = new Ui.Group(a);
        foreach (var att in list)
        {
            var at = att;
            g.Add(Ui.Row(a, att.Name, Formatter(att.Size) + " · " + Date(att.Created), Resource.Drawable.ms_attach_file,
                Ui.IconButton(a, Resource.Drawable.ms_more_vert, T("Plus"), () => _ = AttachmentMenuAsync(it, at, canEdit)), () => OpenAttachment(it, at, share: false)));
        }
        if (canEdit && it.DeletedAt == null)
            g.Add(Ui.Row(a, T("Ajouter une pièce jointe"), T("50 Mo au plus, chiffrée comme le reste du coffre"), Resource.Drawable.ms_add, null, () => _ = AddAttachmentAsync(it)));
        body.AddView(g);
    }

    static string Formatter(long size) => size < 1024 ? $"{size} o" : size < 1024 * 1024 ? $"{size / 1024.0:0.#} Ko" : $"{size / 1048576.0:0.#} Mo";

    async Task AddAttachmentAsync(VaultItem it)
    {
        var uri = await a.PickFileAsync("*/*");
        if (uri == null) return;
        try
        {
            var bytes = a.ReadAll(uri);
            var mime = a.ContentResolver!.GetType(uri) ?? "application/octet-stream";
            S.AddAttachment(it.Id, a.DisplayName(uri), bytes, mime);
        }
        catch (Exception e) when (e is VaultException or IOException) { await Ui.InfoAsync(a, T("Pièce jointe refusée"), e.Message); }
    }

    async Task AttachmentMenuAsync(VaultItem it, AttachmentRef att, bool canEdit)
    {
        var options = new List<string> { T("Ouvrir"), T("Partager"), T("Enregistrer sur le téléphone") };
        if (canEdit) options.Add(T("Supprimer"));
        var i = await Ui.ChoiceAsync(a, att.Name, options);
        if (i == 0) OpenAttachment(it, att, share: false);
        else if (i == 1) OpenAttachment(it, att, share: true);
        else if (i == 2)
        {
            var uri = await a.CreateFileAsync(att.Name, att.Mime);
            if (uri != null) try { a.WriteAll(uri, S.ReadAttachment(it.Id, att.Id)); } catch (Exception e) when (e is VaultException or IOException) { await Ui.InfoAsync(a, T("Erreur"), e.Message); }
        }
        else if (i == 3 && await Ui.ConfirmAsync(a, T("Supprimer « {0} » ?", att.Name), T("La pièce jointe sera effacée de tous tes appareils."), T("Supprimer"), destructive: true))
            S.RemoveAttachment(it.Id, att.Id);
    }

    /// <summary>Copie déchiffrée dans le cache privé (effacée au verrouillage), ouverte par une autre app.</summary>
    void OpenAttachment(VaultItem it, AttachmentRef att, bool share)
    {
        try
        {
            var dir = System.IO.Path.Combine(a.CacheDir!.AbsolutePath, "partage", att.Id);
            Directory.CreateDirectory(dir);
            var file = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(att.Name));
            File.WriteAllBytes(file, S.ReadAttachment(it.Id, att.Id));
            var uri = FileProvider.GetUriForFile(a, a.PackageName + ".fichiers", new Java.IO.File(file))!;
            var intent = share ? new Intent(Intent.ActionSend).SetType(att.Mime).PutExtra(Intent.ExtraStream, uri)
                               : new Intent(Intent.ActionView).SetDataAndType(uri, att.Mime);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission);
            a.StartActivity(Intent.CreateChooser(intent, share ? T("Partager") : T("Ouvrir avec")));
        }
        catch (Exception e) when (e is VaultException or IOException or ActivityNotFoundException) { _ = Ui.InfoAsync(a, T("Impossible d'ouvrir"), e.Message); }
    }

    /* ---------- Historique, versions, détails ---------- */
    void Details(VaultItem it, bool canEdit)
    {
        body.AddView(Ui.SectionTitle(a, T("Détails")));
        var g = new Ui.Group(a);
        if (it.Category is Categories.Login or Categories.Password && ChangePasswordPage.CanOpen(it.Field("url")) && it.DeletedAt == null)
            g.Add(Ui.Row(a, T("Changer le mot de passe sur le site"), T("Ouvre la page du site prévue pour ça"), Resource.Drawable.ms_lock_reset, null, () => _ = OpenChangePageAsync(a, it)));
        if (it.History.Count > 0)
            g.Add(Ui.Row(a, T("Anciens mots de passe"), T("{0} mots de passe précédents", it.History.Count), Resource.Drawable.ms_history, null, () => _ = HistoryAsync(it)));
        if (it.Versions is { Count: > 0 } && canEdit)
            g.Add(Ui.Row(a, T("Versions précédentes"), T("{0} versions", it.Versions.Count), Resource.Drawable.ms_restart_alt, null, () => _ = VersionsAsync(it)));
        g.Add(Ui.Row(a, T("Modifié le {0}", Date(it.Updated)), it.By is { Length: > 0 } by ? T("par {0}", by) : null, Resource.Drawable.ms_schedule));
        g.Add(Ui.Row(a, T("Créé le {0}", Date(it.Created)), null, Resource.Drawable.ms_calendar_month));
        body.AddView(g);
    }

    static readonly Lazy<HttpClient> ChangeHttp = new(() =>
    {
        var handler = PublicNetwork.CreateHandler();
        handler.UseCookies = false; handler.AllowAutoRedirect = true; handler.MaxAutomaticRedirections = 5;
        handler.ConnectTimeout = TimeSpan.FromSeconds(5); handler.AutomaticDecompression = DecompressionMethods.All;
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
    });

    public static async Task OpenChangePageAsync(BaseActivity a, VaultItem it)
    {
        string? url;
        using (Flows.Wait(a, T("Recherche de la page…"))) url = await ChangePasswordPage.ResolveAsync(it.Field("url"), ChangeHttp.Value);
        if (url != null) Flows.OpenUrl(a, url);
    }

    async Task HistoryAsync(VaultItem it)
    {
        if (await Flows.ConfirmMasterPasswordAsync(a, T("Pour afficher les anciens mots de passe.")) == null) return;
        var list = it.History.OrderByDescending(h => h.T).ToList();
        var i = await Ui.ChoiceAsync(a, T("Touche pour copier"), list.Select(h => $"{h.V}\n{Date(h.T)}").ToList());
        if (i >= 0) ItemActions.Copy(body, it, T("Ancien mot de passe"), list[i].V, true);
    }

    async Task VersionsAsync(VaultItem it)
    {
        var versions = it.Versions!;
        var labels = versions.Select((v, i) => (v, i)).OrderByDescending(x => x.v.T).Select(x => (x.i, $"{Date(x.v.T)}{(x.v.By is { Length: > 0 } b ? " · " + b : "")}")).ToList();
        var pick = await Ui.ChoiceAsync(a, T("Revenir à une version"), labels.Select(l => l.Item2).ToList());
        if (pick < 0) return;
        if (await Ui.ConfirmAsync(a, T("Restaurer cette version ?"), T("La version actuelle est gardée dans l'historique."), T("Restaurer")))
            S.RestoreVersion(it.Id, labels[pick].i);
    }

    async Task RemovePasskeyAsync(VaultItem it, PasskeyRecord pk)
    {
        if (!await Ui.ConfirmAsync(a, T("Supprimer la clé d'accès ?"), T("Tu ne pourras plus te connecter à {0} avec elle. Pense à la retirer aussi dans les réglages du site.", pk.RpId), T("Supprimer"), destructive: true)) return;
        var c = it.Clone();
        c.Passkeys!.RemoveAll(x => x.Id == pk.Id);
        if (c.Passkeys.Count == 0) c.Passkeys = null;
        S.Upsert(c);
    }

    /* ---------- Menu de la barre ---------- */
    void BuildMenu(VaultItem it, bool canEdit)
    {
        var m = toolbar.Menu!;
        m.Clear();
        toolbar.MenuItemClick -= OnMenu;
        toolbar.MenuItemClick += OnMenu;
        // Lecture seule aussi (coffre partagé) : on peut toujours recopier un mot de passe à la main.
        if (it.DeletedAt == null && LargeType.Fields(it).Count > 0) m.Add(0, 7, 1, T("Afficher en grand"));
        if (!canEdit || it.DeletedAt != null) return;
        m.Add(0, 1, 0, it.Fav ? T("Retirer des favoris") : T("Ajouter aux favoris"))!.SetIcon(it.Fav ? Resource.Drawable.ms_star_fill : Resource.Drawable.ms_star)!.SetShowAsAction(ShowAsAction.Always);
        m.Add(0, 3, 2, T("Dupliquer"));
        m.Add(0, 4, 3, T("Déplacer vers un autre coffre"));
        m.Add(0, 5, 4, it.Archived == true ? T("Désarchiver") : T("Archiver"));
        m.Add(0, 6, 5, T("Mettre à la corbeille"));
    }

    async void OnMenu(object? sender, AndroidX.AppCompat.Widget.Toolbar.MenuItemClickEventArgs e)
    {
        if (App.Session?.Get(id) is not { } it) return;
        switch (e.Item?.ItemId)
        {
            case 1: S.SetFavorite(it.Id, !it.Fav); break;
            case 2: ItemActions.Edit(a, it.Id); break;
            case 3:
                var c = it.Clone();
                c.Id = Asukey.Core.Crypto.Enc.Id(); c.Title = T("{0} (copie)", it.Title); c.History.Clear(); c.Pending = null; c.Versions = null; c.Conflicts = null; c.Attachments = null; c.Passkeys = null; c.Created = 0;
                S.Upsert(c);
                ItemActions.OpenItem(a, c.Id);
                break;
            case 4:
                if (await Flows.PickVaultAsync(a, it.VaultId) is { } v && v != it.VaultId)
                {
                    var moved = it.Clone(); moved.VaultId = v; S.Upsert(moved);
                    Ui.Snack(body, T("Déplacé vers « {0} »", App.VaultName(v)));
                }
                break;
            case 5: S.Archive(it.Id, it.Archived != true); break;
            case 7: await LargeType.OfferAsync(a, it); break;
            case 6:
                S.Trash(it.Id);
                onClose();
                break;
        }
    }
}
