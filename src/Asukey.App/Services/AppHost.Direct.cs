using Asukey.Core.Sync;
using Asukey.Core.Tools;
using Asukey.Core.Vault;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>Synchronisation directe par le réseau local (1.0.2), tant que le coffre est ouvert et si elle est activée.</summary>
public sealed partial class AppHost
{
    public DirectService? Direct { get; private set; }
    /// <summary>Dernier échec, effacé par l'échange suivant.</summary>
    public string? DirectError { get; private set; }
    /// <summary>Un appareil vient d'être synchronisé ou ajouté, ou un échange a échoué.</summary>
    public event Action? DirectChanged;
    /// <summary>Un nouvel appareil a reçu le coffre : la fenêtre du code se ferme.</summary>
    public event Action? DirectJoined;
    private HashSet<(string, long)> _directKnown = [];

    public void SetDirectSync(bool on)
    {
        Settings.DirectSync = on; SaveSettings();
        if (on) StartDirect(); else StopDirect();
    }

    private static HashSet<(string, long)> Conflicts(VaultSession s) => [.. s.Items.SelectMany(i => (i.Conflicts ?? []).Select(c => (i.Id, c.T)))];

    private void StartDirect()
    {
        if (!Settings.DirectSync || Direct != null || Session is not { } s || Asukey.App.App.SmokeTest) return;
        _directKnown = Conflicts(s);
        var d = new DirectService(s, Environment.MachineName);
        void OnUi(Action work) => _ui.TryEnqueue(() => { if (ReferenceEquals(Direct, d) && ReferenceEquals(Session, s)) { work(); DirectChanged?.Invoke(); } });
        d.Synced += r => OnUi(() =>
        {
            DirectError = null;
            if (!r.Changed) return;
            var now = Conflicts(s);
            Toast?.Invoke(!now.IsSubsetOf(_directKnown) ? T("Une fiche a été modifiée sur deux appareils : asukey garde les deux versions.")
                : r.Device.Length == 0 ? T("Ton coffre a été mis à jour depuis un autre appareil") : T("Ton coffre a été mis à jour depuis {0}", r.Device));
            _directKnown = now;
        });
        d.Joined += name => OnUi(() =>
        {
            DirectJoined?.Invoke();
            Toast?.Invoke(name.Length == 0 ? T("Ton coffre est arrivé sur le nouvel appareil") : T("Ton coffre est arrivé sur {0}", name));
        });
        d.Failed += code => OnUi(() => { DirectError = DirectMessage(code); Diagnostics.Log("Synchronisation directe : " + code); });
        Direct = d;
    }

    private void StopDirect()
    {
        Direct?.Dispose(); Direct = null;
        DirectError = null;
        DirectChanged?.Invoke();
    }

    public static string DirectMessage(string code) => code switch
    {
        "NOT_FOUND" => T("Aucun appareil ne répond à ce code. Vérifie que les deux sont sur le même réseau et que le code est toujours affiché."),
        "TRAVEL_CONFLICT" => T("Le Mode voyage a changé sur l'autre appareil : la synchronisation directe attend qu'il soit dans le même état ici."),
        _ => T("L'échange avec l'autre appareil s'est mal passé. Réessaie."),
    };
}
