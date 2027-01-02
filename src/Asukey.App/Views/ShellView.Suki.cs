using Asukey.Core.Model;
using Asukey.Core.Security;
using Microsoft.UI.Xaml;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Views;

/// <summary>Ce que Suki voit du coffre ouvert (1.0.0) : la page, l'élément ouvert et le dernier rapport de la Sentinelle.</summary>
public sealed partial class ShellView
{
    private void InitSuki()
    {
        _window.Suki.Ask = SukiAdviceNow; _window.Suki.Unfold = () => FoldSuki(false); _window.Suki.Call = () => _window.Pill.Call(null);
        UpdateSuki();
    }

    /// <summary>Repliée d'un clic (1.0.1) : ses pilules quittent les pages et elle attend en bas à droite, jusqu'au clic suivant.</summary>
    internal bool SukiFolded => _host.Settings.HasSuki && _host.Settings.SukiFolded;

    internal void FoldSuki(bool on)
    {
        _host.Settings.SukiFolded = on;
        _host.SaveSettings();
        switch (_main.Child)
        {
            case HomeView: break;
            case WatchtowerView watch: watch.Redraw(); break;
            default: RefreshDetail(); break;
        }
        UpdateSuki();
    }

    /// <summary>Élément ouvert et visible : pas en fenêtre étroite quand seule la liste est affichée.</summary>
    private VaultItem? SukiItem() =>
        _selected != null && ReferenceEquals(_main.Child, _browse) && (!_narrow || _narrowDetail) ? S.Get(_selected) : null;

    /// <summary>À chaque page, élément ou rapport nouveau : la place de Suki et son expression au repos. Un seul visage à la fois.</summary>
    private void UpdateSuki()
    {
        if (_host.Session == null) return;
        if (_main.Child is SettingsView) { _window.Suki.Settle(false, away: true); return; }
        // L'accueil : toujours en bas à droite, elle ne se déplace pas.
        if (_main.Child is HomeView) { _window.Suki.Settle(true, HomeAdvice().Mood); return; }
        // La Sentinelle a déjà son visage en tête de page.
        if (_main.Child is WatchtowerView)
        {
            if (!SukiFolded) { _window.Suki.Settle(false, hero: true); return; }
            _window.Suki.Settle(true, CurrentReport()?.Alerts > 0 ? Mood.Curious : Mood.Calm, folded: true);
            return;
        }
        // En fenêtre étroite, elle cacherait les lignes de la liste.
        var it = SukiItem();
        if (_narrow && it == null) { _window.Suki.Settle(false); return; }
        // Un problème à montrer : elle est en tête de la fiche.
        if (it != null && (it.Pending != null && it.DeletedAt == null || ProblemsOf(it).Count > 0))
        {
            if (!SukiFolded) { _window.Suki.Settle(false, hero: true); return; }
            _window.Suki.Settle(true, it.Pending != null ? Mood.Focused : ProblemAdvice(it, ProblemsOf(it)[0]).Mood, folded: true);
            return;
        }
        var toSay = it is { IsActive: true } && (_report?.PasskeyAvailable.Contains(it.Id) == true || _report?.TwoFactor.Contains(it.Id) == true);
        _window.Suki.Settle(true, toSay ? Mood.Curious : Mood.Calm);
    }

    private static readonly string[] BySeverity = ["breached", "reused", "weak", "predictable", "similar", "expiring", "insecure", "old", "duplicate"];

    /// <summary>Problèmes d'un élément, du plus grave au moins grave. La 2FA et la clé d'accès sont dans « Sécurité de connexion ».</summary>
    internal List<string> ProblemsOf(VaultItem it)
    {
        var issues = CurrentReport()?.IssuesFor(it.Id).ToHashSet() ?? [];
        return BySeverity.Where(issues.Contains).ToList();
    }

    private SukiAdvice? SukiAdviceNow()
    {
        if (_host.Session == null) return null;
        if (_main.Child is HomeView) return HomeAdvice();
        return SukiItem() switch
        {
            { DeletedAt: null } it => ItemAdvice(it),
            { } gone => TrashedAdvice(gone),
            null => ScreenAdvice() ?? VaultAdvice(),
        };
    }

    private static SukiAdvice WaitingAdvice() => new(Mood.Focused, T("Je regarde ton coffre"), T("Un instant, l'analyse se termine."), Key: Suki.Waiting);

    /// <summary>Ce que Suki dit d'un problème, en tête de la fiche.</summary>
    internal SukiAdvice ProblemAdvice(VaultItem it, string problem)
    {
        var id = it.Id;
        var canEdit = S.CanEdit(it.VaultId);
        SukiAdvice Change(Mood mood, string title, string detail) => canEdit
            ? new(mood, title, detail, T("Le changer"), () => ChangePasswordGuided(id), id)
            : new(mood, title, T("Ce coffre est en lecture seule : son propriétaire peut le changer."), Key: id);
        SukiAdvice Edit(string title, string detail, string action) => canEdit
            ? new(Mood.Curious, title, detail, action, () => EditNow(id), id)
            : new(Mood.Curious, title, detail, Key: id);
        switch (problem)
        {
            case "breached": return Change(Mood.Worried, T("Ce mot de passe a fuité"), T("Change-le dès maintenant."));
            case "reused":
                var same = Watchtower.SamePassword(S.Items, it);
                return Change(Mood.Curious, same.Count == 1 ? T("Même mot de passe que {0}", same[0].Title) : T("Mot de passe utilisé sur plusieurs sites"), T("Si l'un des sites fuit, les autres tombent avec."));
            case "weak": return Change(Mood.Curious, T("Ce mot de passe est facile à deviner"), T("asukey peut t'en proposer un solide."));
            case "predictable":
                var tok = Watchtower.PredictableToken(it, it.Field("password"));
                return Change(Mood.Curious, tok != null ? T("Contient « {0} »", tok) : T("Mot de passe prévisible"), T("Un mot de passe qui reprend le site ou l'identifiant est facile à deviner."));
            case "similar":
                var sim = Watchtower.SimilarPasswords(S.Items, it);
                return Change(Mood.Curious, sim.Count == 1 ? T("Proche du mot de passe de {0}", sim[0].Title) : T("Variante d'un autre mot de passe"), T("Une variante proche d'un autre compte reste facile à retrouver."));
            case "expiring" when Watchtower.ExpiryOf(it) is { } when:
                return Edit(when < DateTime.Today ? T("Expiré le {0}", when.ToString("d MMMM yyyy", Culture)) : T("Expire le {0}", when.ToString("d MMMM yyyy", Culture)), T("Mets la fiche à jour quand tu auras le nouveau."), T("Mettre à jour"));
            case "insecure": return Edit(T("L'adresse de ce site n'est pas sécurisée"), T("En http://, ce que tu saisis circule en clair."), T("Modifier l'adresse"));
            case "old": return Change(Mood.Calm, T("Ce mot de passe a plus d'un an"), T("À renouveler pour tes comptes importants."));
            default: return new(Mood.Curious, T("Cette fiche existe peut-être en double"), T("Une autre a le même site et le même identifiant."), Key: id);
        }
    }

    private void EditNow(string id) { if (_host.Session?.Get(id) is { } now) _host.Run(EditAsync(now)); }

    internal SukiAdvice PendingAdvice(VaultItem it, bool named = false)
    {
        var id = it.Id;
        return new(Mood.Focused, named ? T("{0} : changement commencé", it.Title) : T("Changement commencé, à confirmer"), T("Ta fiche garde l'ancien mot de passe en attendant."),
            S.CanEdit(it.VaultId) ? T("Reprendre") : null, () => ChangePasswordGuided(id), id);
    }

    /// <summary>Phrase de l'accueil : un changement resté en plan, puis l'état du coffre.</summary>
    internal SukiAdvice HomeAdvice() =>
        S.Items.FirstOrDefault(i => i.IsActive && i.Pending != null && S.CanEdit(i.VaultId)) is { } begun ? PendingAdvice(begun, named: true) : VaultAdvice();

    private SukiAdvice ItemAdvice(VaultItem it)
    {
        var id = it.Id;
        var canEdit = S.CanEdit(it.VaultId);
        if (it.Archived == true)
            return new(Mood.Calm, T("Cet élément est dans les archives"), T("La Sentinelle ne le surveille plus."),
                canEdit ? T("Le sortir") : null, () => _host.Run(LeaveAsync(id, s => s.Archive(id, false))), id);
        if (CurrentReport() is not { } report) return WaitingAdvice();
        if (report.PasskeyAvailable.Contains(id))
        {
            var go = ItemDetail.PasskeyOffer(it).Go;
            return new(Mood.Curious, T("Ce site accepte les clés d'accès"), T("Rien à retenir, et rien à voler. Crée-la dans les réglages du site."),
                go != null ? T("Ouvrir le site") : null, () => { if (go != null) _ = Windows.System.Launcher.LaunchUriAsync(go); }, id);
        }
        if (report.TwoFactor.Contains(id))
            return new(Mood.Curious, T("Ajoute une deuxième étape ici"), T("Même volé, ton mot de passe ne suffira plus."), canEdit ? T("Ajouter la 2FA") : null, () => EditNow(id), id);
        return VaultAdvice(T("Rien à signaler ici"));
    }

    private SukiAdvice TrashedAdvice(VaultItem it)
    {
        var id = it.Id;
        return new(Mood.Calm, T("Cet élément est dans la corbeille"), T("Tu peux le restaurer pendant 30 jours."),
            S.CanEdit(it.VaultId) ? T("Restaurer") : null, () => _host.Run(LeaveAsync(id, s => s.Restore(id))), id);
    }

    /// <summary>L'élément quitte la corbeille ou les archives : la liste passe au suivant.</summary>
    private async Task LeaveAsync(string id, Action<Asukey.Core.Vault.VaultSession> work)
    {
        if (_host.Session is not { } s) return;
        var at = PlaceOf(id);
        await _host.VaultAsync(() => work(s));
        if (ReferenceEquals(_host.Session, s)) AfterRemoval(at);
    }

    /// <summary>Ce que Suki dit de la page affichée, quand elle a son propre sujet.</summary>
    private SukiAdvice? ScreenAdvice()
    {
        switch (_filter)
        {
            case "profile":
                return new(Mood.Calm, T("Ton profil"), T("Ton nom et ta photo restent dans ton coffre chiffré."));
            case "sharing":
                var shared = S.Vaults.Count(v => v.Shared);
                return new(Mood.Calm, shared == 0 ? T("Aucun coffre partagé") : shared == 1 ? T("1 coffre partagé") : T("{0} coffres partagés", shared),
                    T("Avant d'inviter quelqu'un, vérifie son empreinte de vive voix."));
            case "trash":
                var trashed = S.Items.Count(i => i.DeletedAt != null);
                return trashed == 0 ? new(Mood.Calm, T("La corbeille est vide"), T("Les éléments supprimés y attendent 30 jours."))
                    : new(Mood.Calm, trashed == 1 ? T("1 élément dans la corbeille") : T("{0} éléments dans la corbeille", trashed), T("Ouvre-en un pour le restaurer. Ils y restent 30 jours."));
            case "archived":
                var archived = S.Items.Count(i => i.DeletedAt == null && i.Archived == true);
                return archived == 0 ? new(Mood.Calm, T("Les archives sont vides"), T("Archive ce que tu n'utilises plus : la Sentinelle le laisse de côté."))
                    : new(Mood.Calm, archived == 1 ? T("1 élément dans les archives") : T("{0} éléments dans les archives", archived), T("La Sentinelle ne les surveille plus. Ouvre-en un pour le sortir."));
            case "fav" when !S.Items.Any(i => i.IsActive && i.Fav) && S.Items.Any(i => i.IsActive):
                return new(Mood.Calm, T("Pas encore de favoris"), T("L'étoile d'une fiche la range ici."));
        }
        if (_filter.StartsWith("vault:", StringComparison.Ordinal) && !S.CanEdit(_filter[6..]))
            return new(Mood.Calm, T("Ce coffre est en lecture seule"), T("Son propriétaire peut modifier ses éléments."));
        if (_filter.StartsWith("cat:", StringComparison.Ordinal) && _filter[4..] is var cat && !S.Items.Any(i => i.IsActive && i.Category == cat) && S.Items.Any(i => i.IsActive))
            return new(Mood.Curious, T("Rien ici pour l'instant"), T("Ajoute une fiche « {0} ».", Ui.CategoryLabel(cat)), T("Ajouter"), () => _host.Run(NewItemAsync(cat)));
        return null;
    }

    private SukiAdvice KitAdvice() =>
        new(Mood.Curious, T("Crée ton kit d'urgence"), T("Pour retrouver ton coffre si tu oublies le mot de passe maître."), T("Créer"), () => ShowSettings(T("Sécurité")));

    /// <summary>L'état du coffre entier ; <paramref name="here"/> : la fiche ouverte est en ordre, on le dit d'abord.</summary>
    private SukiAdvice VaultAdvice(string? here = null)
    {
        if (here == null && !S.Items.Any(i => i.IsActive))
            return new(Mood.Curious, T("Ton coffre est vide"), T("Ajoute un premier identifiant, ou importe tes mots de passe depuis les Réglages."), T("Ajouter"), () => _host.Run(NewItemAsync(Categories.Login)));
        if (CurrentReport() is not { } report) return WaitingAdvice();
        var alerts = report.Alerts;
        var toChange = alerts == 1 ? T("1 mot de passe à changer") : T("{0} mots de passe à changer", alerts);
        void Open() => Navigate("watchtower");
        if (alerts > 0)
            return here != null ? new(Mood.Calm, here, T("Dans la Sentinelle : {0}.", toChange), T("Voir"), Open)
                : new(Mood.Curious, toChange, T("La Sentinelle te dit par lequel commencer."), T("Voir"), Open);
        if (!S.HasRecovery) return KitAdvice();
        return new(Mood.Happy, here ?? T("Tout est en ordre"), T("Aucun mot de passe à changer. Je te préviens si ça change."));
    }
}
