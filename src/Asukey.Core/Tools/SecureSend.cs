using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.L10n;
using Asukey.Core.Vault;

namespace Asukey.Core.Tools;

public sealed record SendField(string Label, string Value, bool Secret);
/// <summary>Page à envoyer ; un code par destinataire (clé vide « » quand l'envoi n'est pas nominatif).</summary>
public sealed record SendPackage(string Html, IReadOnlyDictionary<string, string> Codes, DateTimeOffset Expires)
{
    public string Code => Codes.Values.First();
}

/// <summary>
/// Envoi sécurisé sans serveur : une page HTML autonome, chiffrée (AES-256-GCM, clé PBKDF2-SHA256 du code),
/// qui se déchiffre dans le navigateur du destinataire. Le fichier et le code doivent passer par deux canaux différents.
/// L'expiration est indicative (vérifiée par la page, sur l'horloge du destinataire).
/// </summary>
public static class SecureSend
{
    public const int Iterations = 600_000;

    /// <summary>
    /// Crée la page. Avec des destinataires nommés (0.0.7), chacun reçoit son propre code : le contenu est chiffré
    /// une fois avec une clé aléatoire, enveloppée pour chaque code (PBKDF2-SHA256 + AES-256-GCM).
    /// </summary>
    public static SendPackage Create(string title, IReadOnlyList<SendField> fields, string note, TimeSpan validity, string sender, IReadOnlyList<string>? recipients = null)
    {
        var names = (recipients ?? []).Select(r => r.Trim()).Where(r => r.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).Take(20).ToList();
        if (names.Count == 0) names.Add("");
        var expires = DateTimeOffset.UtcNow + validity;
        var payload = new JsonObject
        {
            ["title"] = title, ["note"] = note, ["sender"] = sender, ["expires"] = expires.ToUnixTimeMilliseconds(),
            ["fields"] = new JsonArray(fields.Select(f => (JsonNode)new JsonObject { ["label"] = f.Label, ["value"] = f.Value, ["secret"] = f.Secret }).ToArray()),
        };
        var contentKey = Enc.Random(32); var iv = Enc.Random(12);
        var plain = Enc.Utf8(payload.ToJsonString());
        var ct = new byte[plain.Length]; var tag = new byte[16];
        using (var gcm = new AesGcm(contentKey, 16)) gcm.Encrypt(iv, plain, ct, tag, Enc.Utf8("coffre-send-v2"));
        CryptographicOperations.ZeroMemory(plain);
        var codes = new Dictionary<string, string>();
        var keys = new JsonArray();
        foreach (var name in names)
        {
            var code = Recovery.NewCode()[..23]; // 4 groupes de 5 caractères ≈ 99 bits
            codes[name] = code;
            var salt = Enc.Random(16); var kiv = Enc.Random(12);
            var kk = Rfc2898DeriveBytes.Pbkdf2(Normalize(code), salt, Iterations, HashAlgorithmName.SHA256, 32);
            var wk = new byte[32]; var wtag = new byte[16];
            using (var gcm = new AesGcm(kk, 16)) gcm.Encrypt(kiv, contentKey, wk, wtag, Enc.Utf8("coffre-send-key"));
            CryptographicOperations.ZeroMemory(kk);
            keys.Add(new JsonObject { ["n"] = name, ["salt"] = Enc.B64(salt), ["iv"] = Enc.B64(kiv), ["wk"] = Enc.B64([.. wk, .. wtag]) });
        }
        CryptographicOperations.ZeroMemory(contentKey);
        var blob = new JsonObject { ["v"] = 2, ["it"] = Iterations, ["iv"] = Enc.B64(iv), ["ct"] = Enc.B64([.. ct, .. tag]), ["exp"] = expires.ToUnixTimeMilliseconds(), ["keys"] = keys };
        // La page est dans la langue de l'expéditeur : empreinte du script recalculée, donc.
        var script = ScriptTexts.Aggregate(Script, (s, fr) => s.Replace("%" + fr + "%", JsonSerializer.Serialize(Strings.T(fr)), StringComparison.Ordinal));
        var until = expires.ToLocalTime().ToString(Strings.T("d MMMM yyyy 'à' HH:mm"), Strings.Culture);
        var html = Template
            .Replace("%%CSP%%", Convert.ToBase64String(SHA256.HashData(Enc.Utf8(script))), StringComparison.Ordinal)
            .Replace("%%SCRIPT%%", script, StringComparison.Ordinal)
            .Replace("%%LANG%%", Strings.Language, StringComparison.Ordinal)
            .Replace("%%TITLE%%", Strings.T("Envoi sécurisé asukey"), StringComparison.Ordinal)
            .Replace("%%HEAD%%", Strings.T("Envoi sécurisé"), StringComparison.Ordinal)
            .Replace("%%CODE%%", Strings.T("Code"), StringComparison.Ordinal)
            .Replace("%%OPEN%%", Strings.T("Déchiffrer"), StringComparison.Ordinal)
            .Replace("%%BLOB%%", blob.ToJsonString(), StringComparison.Ordinal)
            .Replace("%%INTRO%%", Strings.T("De la part de {0}. Disponible jusqu'au {1}. Saisis le code reçu séparément.", WebUtility.HtmlEncode(sender), until), StringComparison.Ordinal);
        return new SendPackage(html, codes, expires);
    }

    public static string Normalize(string code) => new(code.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Déchiffre une page (utilisé par les tests et par « Ouvrir un envoi reçu »).</summary>
    public static JsonObject Open(string html, string code)
    {
        const string marker = "id=\"blob\" type=\"application/json\">";
        var i = html.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) throw new VaultException("FORMAT", "Ce fichier n'est pas un envoi asukey");
        var j = html.IndexOf("</script>", i, StringComparison.Ordinal);
        var blob = JsonNode.Parse(html[(i + marker.Length)..j])!.AsObject();
        var it = blob["it"]!.GetValue<int>();
        if (it is < 100_000 or > 10_000_000) throw new VaultException("FORMAT");
        var all = Enc.UnB64(blob["ct"]!.GetValue<string>());
        var plain = new byte[all.Length - 16];
        if (blob["v"]?.GetValue<int>() == 2)
        {
            // Chaque destinataire a sa clé : on essaie le code sur chacune.
            foreach (var k in blob["keys"]!.AsArray())
            {
                var kk = Rfc2898DeriveBytes.Pbkdf2(Normalize(code), Enc.UnB64(k!["salt"]!.GetValue<string>()), it, HashAlgorithmName.SHA256, 32);
                var wk = Enc.UnB64(k["wk"]!.GetValue<string>());
                var ck = new byte[32];
                try
                {
                    using (var g = new AesGcm(kk, 16)) g.Decrypt(Enc.UnB64(k["iv"]!.GetValue<string>()), wk.AsSpan(0, 32), wk.AsSpan(32), ck, Enc.Utf8("coffre-send-key"));
                    using (var g = new AesGcm(ck, 16)) g.Decrypt(Enc.UnB64(blob["iv"]!.GetValue<string>()), all.AsSpan(0, plain.Length), all.AsSpan(plain.Length), plain, Enc.Utf8("coffre-send-v2"));
                    var r = JsonNode.Parse(plain)!.AsObject();
                    r["recipient"] = k["n"]!.GetValue<string>();
                    return r;
                }
                catch (CryptographicException) { }
                finally { CryptographicOperations.ZeroMemory(kk); CryptographicOperations.ZeroMemory(ck); }
            }
            throw new VaultException("PASSWORD", "Code incorrect");
        }
        var key = Rfc2898DeriveBytes.Pbkdf2(Normalize(code), Enc.UnB64(blob["salt"]!.GetValue<string>()), it, HashAlgorithmName.SHA256, 32);
        try
        {
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(Enc.UnB64(blob["iv"]!.GetValue<string>()), all.AsSpan(0, plain.Length), all.AsSpan(plain.Length), plain, Enc.Utf8("coffre-send-v1"));
        }
        catch (CryptographicException) { throw new VaultException("PASSWORD", "Code incorrect"); }
        finally { CryptographicOperations.ZeroMemory(key); }
        return JsonNode.Parse(plain, documentOptions: new JsonDocumentOptions())!.AsObject();
    }

    /// <summary>Textes du script, entre « % » dans <see cref="Script"/> ; remplacés par une chaîne JavaScript échappée.</summary>
    private static readonly string[] ScriptTexts =
    [
        "Cet envoi a expiré. Demande un nouvel envoi à l'expéditeur.", "Déchiffrement…", "Code incorrect.",
        "Copie ces informations dans ton gestionnaire de mots de passe, puis supprime ce fichier.",
        "Afficher", "Masquer", "Copier", "Copié", "Copie impossible",
    ];

    private const string Script = """
(()=>{const B=JSON.parse(document.getElementById('blob').textContent);const $=id=>document.getElementById(id);
const u=s=>Uint8Array.from(atob(s),c=>c.charCodeAt(0));const te=new TextEncoder();
$('f').addEventListener('submit',async ev=>{ev.preventDefault();$('e').textContent='';
if(Date.now()>B.exp){$('e').textContent=%Cet envoi a expiré. Demande un nouvel envoi à l'expéditeur.%;return;}
const code=$('c').value.toUpperCase().replace(/[^A-Z0-9]/g,'');$('e').textContent=%Déchiffrement…%;
try{const k0=await crypto.subtle.importKey('raw',te.encode(code),'PBKDF2',false,['deriveKey']);
let p=null;for(const K of B.keys){try{const kk=await crypto.subtle.deriveKey({name:'PBKDF2',hash:'SHA-256',salt:u(K.salt),iterations:B.it},k0,{name:'AES-GCM',length:256},false,['decrypt']);
const raw=await crypto.subtle.decrypt({name:'AES-GCM',iv:u(K.iv),additionalData:te.encode('coffre-send-key')},kk,u(K.wk));
const ck=await crypto.subtle.importKey('raw',raw,'AES-GCM',false,['decrypt']);
p=await crypto.subtle.decrypt({name:'AES-GCM',iv:u(B.iv),additionalData:te.encode('coffre-send-v2')},ck,u(B.ct));break;}catch(_){}}
if(!p)throw new Error('code');
show(JSON.parse(new TextDecoder().decode(p)));}catch(_){$('e').textContent=%Code incorrect.%;}});
const el=(t,c,x)=>{const e=document.createElement(t);if(c)e.className=c;if(x!=null)e.textContent=x;return e;};
function show(d){const m=$('app');m.replaceChildren(el('h1',null,d.title),el('p',null,%Copie ces informations dans ton gestionnaire de mots de passe, puis supprime ce fichier.%));
for(const f of d.fields){const b=el('div','f');const c=el('code',null,f.secret?'••••••••':f.value);b.append(el('small',null,f.label),c);
if(f.secret){const r=el('button',null,%Afficher%);r.type='button';r.onclick=()=>{const v=c.textContent===f.value;c.textContent=v?'••••••••':f.value;r.textContent=v?%Afficher%:%Masquer%;};b.append(r,' ');}
const cp=el('button',null,%Copier%);cp.type='button';cp.onclick=()=>navigator.clipboard.writeText(f.value).then(()=>{cp.textContent=%Copié%;setTimeout(()=>cp.textContent=%Copier%,1500);},()=>{cp.textContent=%Copie impossible%;});b.append(cp);m.append(b);}
if(d.note)m.append(el('div','f note',d.note));}})();
""";

    private const string Template = """
<!DOCTYPE html>
<html lang="%%LANG%%"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'sha256-%%CSP%%'; style-src 'unsafe-inline'">
<meta name="referrer" content="no-referrer"><meta name="robots" content="noindex">
<title>%%TITLE%%</title>
<style>
:root{color-scheme:light dark;--bg:#f6f7fb;--card:#fff;--fg:#14161c;--mut:#667;--acc:#1a6ef5;--bd:#e3e5ec}
@media(prefers-color-scheme:dark){:root{--bg:#111318;--card:#1a1d24;--fg:#eceef3;--mut:#9aa;--bd:#2a2e38}}
*{box-sizing:border-box}body{margin:0;font:15px/1.5 "Segoe UI Variable","Segoe UI",system-ui,sans-serif;background:var(--bg);color:var(--fg);display:grid;place-items:center;min-height:100vh;padding:24px}
main{background:var(--card);border:1px solid var(--bd);border-radius:16px;padding:28px;max-width:480px;width:100%}
h1{font-size:20px;margin:0 0 4px}p{color:var(--mut);margin:0 0 18px}label{display:block;font-weight:600;margin-bottom:6px}
input{width:100%;padding:11px 12px;border-radius:10px;border:1px solid var(--bd);background:transparent;color:inherit;font:16px ui-monospace,Consolas,monospace;letter-spacing:.05em}
button{margin-top:14px;width:100%;padding:11px;border:0;border-radius:10px;background:var(--acc);color:#fff;font-weight:600;font-size:15px;cursor:pointer}
.f{border:1px solid var(--bd);border-radius:10px;padding:10px 12px;margin-bottom:10px}.f small{color:var(--mut);display:block}.f code{font:15px ui-monospace,Consolas,monospace;word-break:break-all}
.f button{width:auto;margin:6px 0 0;padding:5px 12px;font-size:13px}.err{color:#d33;margin-top:10px;min-height:1.4em}.note{white-space:pre-wrap;color:inherit}
</style></head><body><main id="app">
<h1>%%HEAD%%</h1><p>%%INTRO%%</p>
<form id="f"><label for="c">%%CODE%%</label><input id="c" autocomplete="off" autocapitalize="characters" spellcheck="false" required><button>%%OPEN%%</button><div class="err" id="e" role="alert"></div></form>
</main>
<script id="blob" type="application/json">%%BLOB%%</script>
<script>%%SCRIPT%%</script>
</body></html>
""";
}
