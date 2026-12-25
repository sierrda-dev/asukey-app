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
        _window.Suki.Ask = SukiAdviceNow;
        // « Plus tard » : la fiche retrouve son bouton « Changer ».
        _window.Suki.Dismissed = () => { if (_host.Session != null && ReferenceEquals(_main.Child, _browse)) RefreshDetail(); };
        UpdateSuki();
    }

    /// <summary>Élément ouvert et visible : pas en fenêtre étroite quand seule la liste est affichée.</summary>
    private VaultItem? SukiItem() =>
        _selected != null && ReferenceEquals(_main.Child, _browse) && (!_narrow || _narrowDetail) ? S.Get(_selected) : null;

    /// <summary>À chaque page, élément ou rapport nouveau : l'expression au repos, et le conseil urgent s'il y en a un.</summary>
    private void UpdateSuki()
    {
        if (_host.Session == null) return;
        // La Sentinelle a déjà son grand visage en tête de page ; en fenêtre étroite, la pilule cacherait les lignes de la liste.
        if (_main.Child is WatchtowerView || _narrow && SukiItem() == null) { _window.Suki.Settle(false, hero: _main.Child is WatchtowerView); return; }
        var it = SukiItem();
        var issues = it == null ? null : _report?.IssuesFor(it.Id).ToList();
        var toSay = issues is { Count: > 0 } || it?.Pending != null;
        _window.Suki.Settle(true, toSay ? Mood.Curious : Mood.Calm, it != null && LeakToSay(it) ? ItemAdvice(it) : null);
    }

    /// <summary>Mot de passe trouvé dans une fuite, que l'on peut changer : le seul cas où Suki parle sans qu'on lui demande.</summary>
    private bool LeakToSay(VaultItem it) =>
        it.DeletedAt == null && it.Pending == null && S.CanEdit(it.VaultId) && _report?.Breached.Contains(it.Id) == true;

    /// <summary>Suki propose déjà « Le changer » pour cet élément : la fiche garde la raison, sans répéter le bouton.</summary>
    internal bool SukiSpeaksFor(VaultItem it) => LeakToSay(it) && _window.Suki.Speaks(it.Id);

    private SukiAdvice? SukiAdviceNow()
    {
        if (_host.Session == null) return null;
        return SukiItem() is { DeletedAt: null } it ? ItemAdvice(it) : VaultAdvice();
    }

    private SukiAdvice ItemAdvice(VaultItem it)
    {
        var id = it.Id;
        var issues = CurrentReport()?.IssuesFor(id).ToHashSet() ?? [];
        var canEdit = S.CanEdit(it.VaultId);
        SukiAdvice Change(Mood mood, string title, string detail) => canEdit
            ? new(mood, title, detail, T("Le changer"), () => ChangePasswordGuided(id), id)
            : new(mood, title, T("Ce coffre est en lecture seule : son propriétaire peut le changer."), Key: id);

        if (it.Pending != null)
            return new(Mood.Focused, T("Changement commencé, à confirmer"), T("Ta fiche garde l'ancien mot de passe en attendant."),
                canEdit ? T("Reprendre") : null, () => ChangePasswordGuided(id), id);
        if (issues.Contains("breached")) return Change(Mood.Worried, T("Ce mot de passe a fuité"), T("On le change ensemble ? Une minute suffit."));
        if (issues.Contains("reused"))
        {
            var same = Watchtower.SamePassword(S.Items, it);
            return Change(Mood.Curious, same.Count == 1 ? T("Même mot de passe que {0}", same[0].Title) : T("Mot de passe utilisé sur plusieurs sites"), T("Si l'un des sites fuit, les autres tombent avec."));
        }
        if (issues.Contains("weak")) return Change(Mood.Curious, T("Ce mot de passe est facile à deviner"), T("asukey peut t'en proposer un solide."));
        if (issues.Contains("expiring") && Watchtower.ExpiryOf(it) is { } when)
            return new(Mood.Curious, when < DateTime.Today ? T("Expiré le {0}", when.ToString("d MMMM yyyy", Culture)) : T("Expire le {0}", when.ToString("d MMMM yyyy", Culture)), T("Mets la fiche à jour quand tu auras le nouveau."), Key: id);
        if (_report?.PasskeyAvailable.Contains(id) == true)
            return new(Mood.Curious, T("Ce site accepte les clés d'accès"), T("Rien à retenir, et rien à voler. Ajoute-la avec le « + » de la fiche."), Key: id);
        if (issues.Contains("twofa"))
            return new(Mood.Curious, T("Ajoute une deuxième étape ici"), T("Même volé, ton mot de passe ne suffira plus. Le « + » de la fiche t'aide."), Key: id);
        if (issues.Contains("insecure")) return new(Mood.Curious, T("L'adresse de ce site n'est pas sécurisée"), T("En http://, ce que tu saisis circule en clair"), Key: id);
        if (issues.Contains("old")) return Change(Mood.Calm, T("Ce mot de passe a plus d'un an"), T("À renouveler pour tes comptes importants"));
        return VaultAdvice(T("Rien à signaler ici"));
    }

    /// <summary>L'état du coffre entier ; <paramref name="here"/> : la fiche ouverte est en ordre, on le dit d'abord.</summary>
    private SukiAdvice VaultAdvice(string? here = null)
    {
        var alerts = CurrentReport()?.Alerts ?? 0;
        var toChange = alerts == 1 ? T("1 mot de passe à changer") : T("{0} mots de passe à changer", alerts);
        void Open() => Navigate("watchtower");
        if (alerts > 0)
            return here != null ? new(Mood.Calm, here, T("Dans la Sentinelle : {0}.", alerts == 1 ? T("1 mot de passe à changer") : T("{0} mots de passe à changer", alerts)), T("Voir"), Open)
                : new(Mood.Curious, toChange, T("La Sentinelle te dit par lequel commencer."), T("Voir"), Open);
        if (!S.HasRecovery)
            return new(Mood.Curious, T("Crée ton kit d'urgence"), T("Pour retrouver ton coffre si tu oublies le mot de passe maître"), T("Créer"), () => ShowSettings(T("Sécurité")));
        return new(Mood.Happy, here ?? T("Tout est en ordre"), T("Aucun mot de passe à changer. Je te préviens si ça change."));
    }
}
