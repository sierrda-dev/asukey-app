import CommonCrypto
import CryptoKit
import Foundation

/// Envoi sécurisé sans serveur : même page HTML et même chiffrement que SecureSend.cs (Windows).
/// Le fichier et le code passent par deux canaux différents. L'expiration est vérifiée par la page.
public enum SecureSend {
    public static let iterations = 600_000

    public struct Field: Sendable {
        public var label: String
        public var value: String
        public var secret: Bool
        public init(label: String, value: String, secret: Bool) {
            self.label = label; self.value = value; self.secret = secret
        }
    }

    /// Champs d'un élément qu'on peut envoyer : ceux qui sont remplis, sans les secrets 2FA, libellés avec une majuscule.
    public static func choices(for item: Item) -> [Field] {
        let own = item.category.fields.compactMap { f -> Field? in
            let value = item.field(f.key)
            guard f.key != "totp", !value.isEmpty else { return nil }
            return Field(label: f.label.prefix(1).uppercased() + f.label.dropFirst(), value: value, secret: f.secret)
        }
        let extra = item.custom.filter { !$0.value.isEmpty && $0.type != "totp" }
            .map { Field(label: $0.label.isEmpty ? L("Champ") : $0.label, value: $0.value, secret: $0.isSecret) }
        return own + extra
    }

    public struct Package: Sendable {
        public var html: String
        public var codes: [String: String]
        public var expires: Date
        public var code: String { codes.values.first ?? "" }
    }

    /// Crée la page. Sans destinataire nommé, un seul code est produit.
    public static func create(title: String, fields: [Field], note: String, validity: TimeInterval, sender: String, recipients: [String] = []) throws -> Package {
        var names = recipients.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        var seen = Set<String>()
        names = names.filter { seen.insert($0.lowercased()).inserted }
        if names.count > 20 { names = Array(names.prefix(20)) }
        if names.isEmpty { names = [""] }
        let expires = Date().addingTimeInterval(validity)
        let expMs = Int64(expires.timeIntervalSince1970 * 1000)
        let payload = JSON.object([
            "title": .string(title), "note": .string(note), "sender": .string(sender), "expires": .number(Double(expMs)),
            "fields": .array(fields.map { .object(["label": .string($0.label), "value": .string($0.value), "secret": .bool($0.secret)]) }),
        ])
        var contentKey = Bytes.random(32)
        let iv = Bytes.random(12)
        let plain = Data(payload.serialized().utf8)
        let box = try AES.GCM.seal(plain, using: SymmetricKey(data: contentKey), nonce: AES.GCM.Nonce(data: Data(iv)), authenticating: Data("coffre-send-v2".utf8))
        var codes: [String: String] = [:]
        var keys: [JSON] = []
        for name in names {
            let code = String(recoveryCode().prefix(23))
            codes[name] = code
            let salt = Bytes.random(16)
            let kiv = Bytes.random(12)
            var kk = try pbkdf2(normalize(code), salt: salt, iterations: iterations)
            let wrapped = try AES.GCM.seal(Data(contentKey), using: SymmetricKey(data: kk), nonce: AES.GCM.Nonce(data: Data(kiv)), authenticating: Data("coffre-send-key".utf8))
            Bytes.wipe(&kk)
            let wk = Array(wrapped.ciphertext) + Array(wrapped.tag)
            keys.append(.object([
                "n": .string(name), "salt": .string(Bytes.base64(salt)), "iv": .string(Bytes.base64(kiv)), "wk": .string(Bytes.base64(wk)),
            ]))
        }
        Bytes.wipe(&contentKey)
        let blob = JSON.object([
            "v": .number(2), "it": .number(Double(iterations)),
            "iv": .string(Bytes.base64(iv)),
            "ct": .string(Bytes.base64(Array(box.ciphertext) + Array(box.tag))),
            "exp": .number(Double(expMs)),
            "keys": .array(keys),
        ])
        let script = scriptTexts.reduce(Self.script) { $0.replacingOccurrences(of: "%\($1.0)%", with: JSON.string($1.1).serialized()) }
        let hash = Data(SHA256.hash(data: Data(script.utf8))).base64EncodedString()
        let formatter = DateFormatter()
        formatter.locale = Lang.locale
        formatter.dateFormat = L("d MMMM yyyy 'à' HH:mm")
        let until = formatter.string(from: expires)
        let html = template
            .replacingOccurrences(of: "%%CSP%%", with: hash)
            .replacingOccurrences(of: "%%SCRIPT%%", with: script)
            .replacingOccurrences(of: "%%BLOB%%", with: blob.serialized())
            .replacingOccurrences(of: "%%LANG%%", with: Lang.current)
            .replacingOccurrences(of: "%%TITLE%%", with: L("Envoi sécurisé asukey"))
            .replacingOccurrences(of: "%%HEAD%%", with: L("Envoi sécurisé"))
            .replacingOccurrences(of: "%%CODE%%", with: L("Code"))
            .replacingOccurrences(of: "%%OPEN%%", with: L("Déchiffrer"))
            .replacingOccurrences(of: "%%INTRO%%", with: L("De la part de \(htmlEscape(sender)). Disponible jusqu'au \(until). Saisis le code reçu séparément."))
        return Package(html: html, codes: codes, expires: expires)
    }

    public static func normalize(_ code: String) -> String {
        String(code.uppercased().filter { $0.isLetter || $0.isNumber })
    }

    /// Déchiffre une page reçue. Renvoie le contenu et le nom du destinataire s'il y en a un.
    public static func open(html: String, code: String) throws -> JSON {
        let marker = "id=\"blob\" type=\"application/json\">"
        guard let start = html.range(of: marker), let end = html.range(of: "</script>", range: start.upperBound..<html.endIndex) else {
            throw VaultError("FORMAT", L("Ce fichier n'est pas un envoi asukey"))
        }
        let blob = try JSON.parse(String(html[start.upperBound..<end.lowerBound]))
        let iterations = blob["it"]?.int ?? 0
        guard (100_000...10_000_000).contains(iterations),
              let iv = b64(blob["iv"]), let all = b64(blob["ct"]), all.count > 16 else { throw VaultError("FORMAT") }
        let secret = normalize(code)
        if blob["v"]?.int == 2 {
            for key in blob["keys"]?.array ?? [] {
                guard let salt = b64(key["salt"]), let kiv = b64(key["iv"]), let wk = b64(key["wk"]), wk.count == 48 else { continue }
                var kk = try pbkdf2(secret, salt: Array(salt), iterations: iterations)
                defer { Bytes.wipe(&kk) }
                do {
                    let keyBox = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: kiv), ciphertext: wk.prefix(32), tag: wk.suffix(16))
                    let contentKey = try AES.GCM.open(keyBox, using: SymmetricKey(data: kk), authenticating: Data("coffre-send-key".utf8))
                    let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: iv), ciphertext: all.prefix(all.count - 16), tag: all.suffix(16))
                    let plain = try AES.GCM.open(box, using: SymmetricKey(data: contentKey), authenticating: Data("coffre-send-v2".utf8))
                    var result = try JSON.parse(plain)
                    result["recipient"] = JSON.string(key["n"]?.string ?? "")
                    return result
                } catch { continue }
            }
            throw VaultError("PASSWORD", L("Code incorrect"))
        }
        guard let salt = b64(blob["salt"]) else { throw VaultError("FORMAT") }
        var key = try pbkdf2(secret, salt: Array(salt), iterations: iterations)
        defer { Bytes.wipe(&key) }
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: iv), ciphertext: all.prefix(all.count - 16), tag: all.suffix(16))
            let plain = try AES.GCM.open(box, using: SymmetricKey(data: key), authenticating: Data("coffre-send-v1".utf8))
            return try JSON.parse(plain)
        } catch {
            throw VaultError("PASSWORD", L("Code incorrect"))
        }
    }

    static func recoveryCode() -> String {
        let alphabet = Array("ABCDEFGHJKMNPQRSTUVWXYZ23456789")
        let chars = (0..<25).map { _ in alphabet[Bytes.randomInt(alphabet.count)] }
        return stride(from: 0, to: 25, by: 5).map { String(chars[$0..<$0 + 5]) }.joined(separator: "-")
    }

    private static func pbkdf2(_ password: String, salt: [UInt8], iterations: Int) throws -> [UInt8] {
        var out = [UInt8](repeating: 0, count: 32)
        let status = password.withCString { pw in
            out.withUnsafeMutableBytes { outBuf in
                salt.withUnsafeBytes { saltBuf in
                    CCKeyDerivationPBKDF(
                        CCPBKDFAlgorithm(kCCPBKDF2),
                        pw, strlen(pw),
                        saltBuf.bindMemory(to: UInt8.self).baseAddress, salt.count,
                        CCPseudoRandomAlgorithm(kCCPRFHmacAlgSHA256),
                        UInt32(iterations),
                        outBuf.bindMemory(to: UInt8.self).baseAddress, 32)
                }
            }
        }
        guard status == kCCSuccess else { throw VaultError("CRYPTO", L("Dérivation de clé impossible")) }
        return out
    }

    private static func b64(_ j: JSON?) -> Data? {
        guard let s = j?.string else { return nil }
        return Data(base64Encoded: s)
    }

    private static func htmlEscape(_ s: String) -> String {
        s.replacingOccurrences(of: "&", with: "&amp;")
            .replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;")
            .replacingOccurrences(of: "\"", with: "&quot;")
    }

    /// Textes du script, entre « % » dans `script` : la page est dans la langue de l'expéditeur.
    private static var scriptTexts: [(String, String)] {
        [("Cet envoi a expiré. Demande un nouvel envoi à l'expéditeur.", L("Cet envoi a expiré. Demande un nouvel envoi à l'expéditeur.")),
         ("Déchiffrement…", L("Déchiffrement…")),
         ("Code incorrect.", L("Code incorrect.")),
         ("Copie ces informations dans ton gestionnaire de mots de passe, puis supprime ce fichier.", L("Copie ces informations dans ton gestionnaire de mots de passe, puis supprime ce fichier.")),
         ("Afficher", L("Afficher")),
         ("Masquer", L("Masquer")),
         ("Copier", L("Copier")),
         ("Copié", L("Copié")),
         ("Copie impossible", L("Copie impossible"))]
    }

    private static let script = """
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
"""

    private static let template = """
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
"""
}
