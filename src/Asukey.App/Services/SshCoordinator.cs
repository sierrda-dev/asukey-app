using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Ssh;
using Asukey.Core.Vault;
using Microsoft.UI.Dispatching;
using static Asukey.Core.L10n.Strings;

namespace Asukey.App.Services;

/// <summary>
/// Coordination de l'agent SSH Windows : expose les clés du coffre sur \\.\pipe\openssh-ssh-agent, identifie le
/// processus client appelant et gère les approbations ponctuelles ou temporaires (10 min).
/// </summary>
internal sealed class SshCoordinator(
    AppSettings settings,
    Func<VaultSession?> session,
    DispatcherQueue ui,
    Func<Func<List<SshKey>>, Task<List<SshKey>>> runOnUi,
    Func<SshKey, string, Task<SshApproval>> promptApproval,
    Action<string> notifyError)
{
    private CancellationTokenSource? _cts;
    private SshAgent? _agent;

    public List<SshKey> Keys()
    {
        var list = new List<SshKey>();
        var s = session();
        if (s == null) return list;
        foreach (var it in s.Items.Where(i => i.IsActive && i.Category == Categories.SshKey && i.Field("privateKey").Length > 0))
        {
            try { var k = SshKey.Parse(it.Field("privateKey")); k.Comment = it.Title; list.Add(k); }
            catch (SshException) { }
        }
        return list;
    }

    public void Start()
    {
        Stop();
        if (!settings.SshAgent || session() == null) return;
        _cts = new CancellationTokenSource();
        var agent = _agent = new SshAgent(() => runOnUi(Keys).GetAwaiter().GetResult(), ApproveAsync);
        agent.Used += (k, ok) => ui.TryEnqueue(() => session()?.Log(ok ? "ssh_sign" : "ssh_refused", null, k.Comment));
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            try { await agent.ServeNamedPipeAsync(SshAgent.WindowsPipeName, ct, Native.PipeClientName); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Diagnostics.Log("Agent SSH : " + e.Message);
                notifyError(T("L'agent SSH n'a pas pu démarrer. Arrête le service Windows « OpenSSH Authentication Agent »."));
            }
        }, ct);
    }

    public void Stop()
    {
        _agent?.ClearApprovals();
        _agent = null;
        _cts?.Cancel();
        _cts = null;
    }

    private Task<SshApproval> ApproveAsync(SshKey key, string client)
    {
        if (!settings.SshConfirmEachUse) return Task.FromResult(SshApproval.AllowOnce);
        return promptApproval(key, client);
    }
}
