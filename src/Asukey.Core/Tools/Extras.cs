using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Core.Tools;

/// <summary>Générateur de noms d'utilisateur (0.0.7) : mots, aléatoire, ou alias d'e-mail « +étiquette ».</summary>
public static class UsernameGenerator
{
    public const string Words = "words", RandomChars = "random", EmailAlias = "alias";

    /// <param name="mode">words : « tortue-agile42 » ; random : « k7mq2xw9 » ; alias : « prenom+site@domaine ».</param>
    /// <param name="email">Adresse de base pour le mode alias.</param>
    /// <param name="site">Site pour lequel l'alias est créé (nom d'hôte ou titre).</param>
    public static string Generate(string mode = Words, int length = 10, string? email = null, string? site = null)
    {
        switch (mode)
        {
            case RandomChars:
                {
                    const string set = "abcdefghjkmnpqrstuvwxyz23456789";
                    var n = Math.Clamp(length, 6, 32);
                    var chars = new char[n];
                    chars[0] = set[RandomNumberGenerator.GetInt32(23)]; // commence par une lettre
                    for (var i = 1; i < n; i++) chars[i] = set[RandomNumberGenerator.GetInt32(set.Length)];
                    return new string(chars);
                }
            case EmailAlias:
                {
                    var at = email?.IndexOf('@', StringComparison.Ordinal) ?? -1;
                    if (email is null || at <= 0) throw new FormatException("Adresse e-mail de base invalide");
                    var tag = Slug(site ?? "") is { Length: > 0 } s ? s : Generate(RandomChars, 6);
                    var local = email[..at];
                    var plus = local.IndexOf('+', StringComparison.Ordinal);
                    if (plus >= 0) local = local[..plus];
                    return $"{local}+{tag}{email[at..]}";
                }
            default:
                {
                    var a = WordList.Words[RandomNumberGenerator.GetInt32(WordList.Words.Length)];
                    var b = WordList.Words[RandomNumberGenerator.GetInt32(WordList.Words.Length)];
                    return $"{a}-{b}{RandomNumberGenerator.GetInt32(10, 100)}";
                }
        }
    }

    /// <summary>« Netflix France » → « netflix-france » ; « accounts.google.com » → « google ».</summary>
    public static string Slug(string s)
    {
        var host = Watchtower.HostOf(s);
        if (host.Length > 0 && host.Contains('.', StringComparison.Ordinal))
        {
            var parts = host.Split('.');
            s = parts.Length >= 2 ? parts[^2] : parts[0];
        }
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in norm)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().Trim('-') is var r && r.Length > 24 ? r[..24].TrimEnd('-') : r;
    }

    /// <summary>Réponse à une question de sécurité : trois mots aléatoires, faciles à dicter au téléphone.</summary>
    public static string SecurityAnswer() => Generator.Memorable(3, " ", false, false);
}

/// <summary>Service connu du catalogue : nom, adresse de connexion, catégorie, prise en charge de la 2FA et des passkeys.</summary>
public sealed record CatalogEntry(string Name, string Url, bool TwoFactor, bool Passkey, string Category = Categories.Login);

/// <summary>
/// Catalogue d'éléments (0.0.7) : en tapant le nom d'un service, Coffre propose de créer l'élément avec la bonne adresse.
/// Liste locale : rien n'est demandé sur Internet.
/// </summary>
public static class ServiceCatalog
{
    public static readonly IReadOnlyList<CatalogEntry> All =
    [
        new("Google", "https://accounts.google.com", true, true), new("Gmail", "https://mail.google.com", true, true),
        new("Microsoft", "https://login.live.com", true, true), new("Outlook", "https://outlook.live.com", true, true),
        new("Apple", "https://account.apple.com", true, true), new("iCloud", "https://www.icloud.com", true, true),
        new("Amazon", "https://www.amazon.fr", true, true), new("Facebook", "https://www.facebook.com", true, true),
        new("Instagram", "https://www.instagram.com", true, false), new("WhatsApp", "https://web.whatsapp.com", true, true),
        new("X (Twitter)", "https://x.com", true, true), new("LinkedIn", "https://www.linkedin.com", true, true),
        new("TikTok", "https://www.tiktok.com", true, true), new("Snapchat", "https://accounts.snapchat.com", true, false),
        new("Reddit", "https://www.reddit.com", true, false), new("Discord", "https://discord.com", true, true),
        new("Twitch", "https://www.twitch.tv", true, false), new("YouTube", "https://www.youtube.com", true, true),
        new("Netflix", "https://www.netflix.com", false, false), new("Disney+", "https://www.disneyplus.com", false, false),
        new("Prime Video", "https://www.primevideo.com", true, true), new("Spotify", "https://accounts.spotify.com", false, false),
        new("Deezer", "https://www.deezer.com", false, false), new("Canal+", "https://www.canalplus.com", false, false),
        new("PayPal", "https://www.paypal.com", true, true), new("Revolut", "https://app.revolut.com", true, false),
        new("Boursorama", "https://clients.boursobank.com", true, false), new("Crédit Agricole", "https://www.credit-agricole.fr", true, false),
        new("BNP Paribas", "https://mabanque.bnpparibas", true, false), new("Société Générale", "https://particuliers.sg.fr", true, false),
        new("La Banque Postale", "https://www.labanquepostale.fr", true, false), new("Caisse d'Épargne", "https://www.caisse-epargne.fr", true, false),
        new("impots.gouv.fr", "https://cfspart.impots.gouv.fr", true, false), new("Ameli", "https://assure.ameli.fr", true, false),
        new("FranceConnect", "https://franceconnect.gouv.fr", true, false), new("CAF", "https://wwwd.caf.fr", false, false),
        new("France Travail", "https://candidat.francetravail.fr", false, false), new("La Poste", "https://www.laposte.fr", false, false),
        new("SNCF Connect", "https://www.sncf-connect.com", false, false), new("Doctolib", "https://www.doctolib.fr", true, false),
        new("Leboncoin", "https://www.leboncoin.fr", true, false), new("Vinted", "https://www.vinted.fr", true, false),
        new("Cdiscount", "https://www.cdiscount.com", false, false), new("Fnac", "https://secure.fnac.com", false, false),
        new("Orange", "https://login.orange.fr", true, false), new("SFR", "https://www.sfr.fr", false, false),
        new("Free", "https://subscribe.free.fr", false, false), new("Bouygues Telecom", "https://www.bouyguestelecom.fr", false, false),
        new("EDF", "https://particulier.edf.fr", false, false), new("Airbnb", "https://www.airbnb.fr", true, false),
        new("Booking.com", "https://account.booking.com", true, true), new("Uber", "https://auth.uber.com", true, true),
        new("Dropbox", "https://www.dropbox.com", true, true), new("OneDrive", "https://onedrive.live.com", true, true),
        new("Proton", "https://account.proton.me", true, false), new("GitHub", "https://github.com", true, true),
        new("GitLab", "https://gitlab.com", true, true), new("Bitbucket", "https://bitbucket.org", true, false),
        new("Cloudflare", "https://dash.cloudflare.com", true, true), new("OVHcloud", "https://www.ovh.com/manager", true, false),
        new("AWS", "https://console.aws.amazon.com", true, true), new("Azure", "https://portal.azure.com", true, true),
        new("WordPress.com", "https://wordpress.com", true, true), new("Shopify", "https://accounts.shopify.com", true, true),
        new("Stripe", "https://dashboard.stripe.com", true, true), new("Brevo", "https://app.brevo.com", true, false),
        new("Slack", "https://slack.com", true, false), new("Notion", "https://www.notion.so", true, true),
        new("Figma", "https://www.figma.com", true, false), new("Canva", "https://www.canva.com", true, false),
        new("Adobe", "https://account.adobe.com", true, true), new("Zoom", "https://zoom.us", true, false),
        new("Steam", "https://store.steampowered.com", true, false), new("Epic Games", "https://www.epicgames.com", true, false),
        new("PlayStation", "https://www.playstation.com", true, true), new("Xbox", "https://www.xbox.com", true, true),
        new("Nintendo", "https://accounts.nintendo.com", true, true), new("Ubisoft", "https://account.ubisoft.com", true, false),
        new("EA", "https://myaccount.ea.com", true, false), new("Battle.net", "https://account.battle.net", true, false),
        new("Riot Games", "https://account.riotgames.com", true, false), new("Coinbase", "https://www.coinbase.com", true, true),
        new("Binance", "https://accounts.binance.com", true, true), new("OpenAI", "https://chatgpt.com", true, true),
        new("Claude", "https://claude.ai", false, false),
        // 0.1.9 : services courants en plus
        new("Hotmail", "https://outlook.live.com", true, true), new("Yahoo", "https://login.yahoo.com", true, true),
        new("Pinterest", "https://www.pinterest.fr", true, false), new("Telegram", "https://web.telegram.org", true, false),
        new("Signal", "https://signal.org", false, false), new("Bluesky", "https://bsky.app", true, false),
        new("Threads", "https://www.threads.net", true, false), new("Mastodon", "https://mastodon.social", true, false),
        new("Apple Music", "https://music.apple.com", true, true), new("YouTube Music", "https://music.youtube.com", true, true),
        new("Max", "https://auth.max.com", false, false), new("Paramount+", "https://www.paramountplus.com", false, false),
        new("Crunchyroll", "https://www.crunchyroll.com", false, false), new("Molotov", "https://www.molotov.tv", false, false),
        new("Qonto", "https://app.qonto.com", true, false), new("N26", "https://app.n26.com", true, false),
        new("Fortuneo", "https://mabanque.fortuneo.fr", true, false), new("Hello bank!", "https://www.hellobank.fr", true, false),
        new("LCL", "https://monespace.lcl.fr", true, false), new("Crédit Mutuel", "https://www.creditmutuel.fr", true, false),
        new("CIC", "https://www.cic.fr", true, false), new("Banque Populaire", "https://www.banquepopulaire.fr", true, false),
        new("Lydia", "https://lydia-app.com", true, false), new("Wise", "https://wise.com", true, false),
        new("Lyf", "https://www.lyf.eu", true, false), new("Kraken", "https://www.kraken.com", true, false),
        new("Ledger", "https://shop.ledger.com", true, false), new("Assurance retraite", "https://www.lassuranceretraite.fr", true, false),
        new("Mon espace santé", "https://www.monespacesante.fr", true, false), new("ANTS", "https://ants.gouv.fr", true, false),
        new("Service-Public.fr", "https://www.service-public.fr", true, false), new("Pôle emploi", "https://candidat.francetravail.fr", false, false),
        new("Mutuelle (MGEN)", "https://www.mgen.fr", false, false), new("Engie", "https://particuliers.engie.fr", false, false),
        new("TotalEnergies", "https://www.totalenergies.fr", false, false), new("Veolia", "https://www.service.eau.veolia.fr", false, false),
        new("Ouigo", "https://www.ouigo.com", false, false), new("Air France", "https://wwws.airfrance.fr", false, false),
        new("BlaBlaCar", "https://www.blablacar.fr", true, false), new("Free Mobile", "https://mobile.free.fr", false, false),
        new("Darty", "https://www.darty.com", false, false), new("Boulanger", "https://www.boulanger.com", false, false),
        new("Leroy Merlin", "https://www.leroymerlin.fr", false, false), new("IKEA", "https://www.ikea.com", false, false),
        new("Decathlon", "https://www.decathlon.fr", false, false), new("Carrefour", "https://www.carrefour.fr", false, false),
        new("E.Leclerc", "https://www.e.leclerc", false, false), new("Auchan", "https://www.auchan.fr", false, false),
        new("Zalando", "https://www.zalando.fr", false, false), new("Shein", "https://fr.shein.com", false, false),
        new("AliExpress", "https://login.aliexpress.com", true, false), new("Temu", "https://www.temu.com", false, false),
        new("eBay", "https://signin.ebay.fr", true, true), new("Rakuten", "https://fr.shopping.rakuten.com", false, false),
        new("Back Market", "https://www.backmarket.fr", true, false), new("Uber Eats", "https://www.ubereats.com", true, true),
        new("Deliveroo", "https://deliveroo.fr", false, false), new("Too Good To Go", "https://www.toogoodtogo.com", false, false),
        new("Strava", "https://www.strava.com", false, false), new("Garmin", "https://connect.garmin.com", true, false),
        new("Samsung", "https://account.samsung.com", true, false), new("Xiaomi", "https://account.xiaomi.com", true, false),
        new("Synology", "https://account.synology.com", true, false), new("Ubiquiti", "https://account.ui.com", true, false),
        new("Bitdefender", "https://central.bitdefender.com", true, false), new("Norton", "https://my.norton.com", true, false),
        new("NordVPN", "https://my.nordaccount.com", true, false), new("Proton VPN", "https://account.protonvpn.com", true, false),
        new("pCloud", "https://my.pcloud.com", true, false), new("Google Drive", "https://drive.google.com", true, true),
        new("Box", "https://account.box.com", true, false), new("Mega", "https://mega.nz", true, false),
        new("Trello", "https://trello.com", true, false), new("Asana", "https://app.asana.com", true, false),
        new("Jira", "https://id.atlassian.com", true, false), new("Microsoft 365", "https://www.office.com", true, true),
        new("Teams", "https://teams.microsoft.com", true, true), new("Google Workspace", "https://admin.google.com", true, true),
        new("Mailchimp", "https://login.mailchimp.com", true, false), new("HubSpot", "https://app.hubspot.com", true, false),
        new("Salesforce", "https://login.salesforce.com", true, false), new("WooCommerce", "https://woocommerce.com", true, false),
        new("Wix", "https://users.wix.com", true, false), new("Squarespace", "https://login.squarespace.com", true, false),
        new("o2switch", "https://www.o2switch.fr", false, false), new("Hostinger", "https://hpanel.hostinger.com", true, false),
        new("IONOS", "https://login.ionos.fr", true, false), new("Gandi", "https://admin.gandi.net", true, false),
        new("Namecheap", "https://www.namecheap.com", true, false), new("Vercel", "https://vercel.com", true, false),
        new("Netlify", "https://app.netlify.com", true, false), new("DigitalOcean", "https://cloud.digitalocean.com", true, false),
        new("Hetzner", "https://accounts.hetzner.com", true, false), new("Google Cloud", "https://console.cloud.google.com", true, true),
        new("Docker Hub", "https://hub.docker.com", true, false), new("npm", "https://www.npmjs.com", true, false),
        new("Hugging Face", "https://huggingface.co", true, false), new("Mistral AI", "https://console.mistral.ai", true, false),
        new("Gemini", "https://gemini.google.com", true, true), new("Perplexity", "https://www.perplexity.ai", false, false),
        new("Duolingo", "https://www.duolingo.com", false, false), new("Patreon", "https://www.patreon.com", true, false),
        new("Kick", "https://kick.com", true, false), new("GOG", "https://www.gog.com", true, false),
        new("Ankama", "https://account.ankama.com", true, false), new("Rockstar Games", "https://socialclub.rockstargames.com", true, false),
    ];

    /// <summary>
    /// Forme comparable d'un texte (0.1.9) : minuscules, sans accents ni espaces ni ponctuation. « credit agri » trouve
    /// « Crédit Agricole », « boursobank » trouve Boursorama par son adresse.
    /// </summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    public static IEnumerable<CatalogEntry> Search(string query, int max = 8)
    {
        var q = Normalize(query);
        if (q.Length == 0) return [];
        return All
            .Select(e => (Entry: e, Name: Normalize(e.Name), Host: Normalize(Watchtower.HostOf(e.Url))))
            .Where(x => x.Name.Contains(q, StringComparison.Ordinal) || x.Host.Contains(q, StringComparison.Ordinal))
            .GroupBy(x => x.Entry.Name).Select(g => g.First()) // un nom par service
            .OrderBy(x => x.Name.StartsWith(q, StringComparison.Ordinal) ? 0 : x.Host.StartsWith(q, StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(x => x.Entry.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(max).Select(x => x.Entry);
    }

    /// <summary>
    /// Saisie qui ressemble à une adresse (« exemple.fr », « https://compte.exemple.co.uk/login ») : élément proposé
    /// avec son adresse et un titre tiré du site (0.1.9). Null si ce n'est pas un nom de site.
    /// </summary>
    public static CatalogEntry? FromAddress(string text)
    {
        var t = text.Trim();
        if (t.Length < 4 || t.Contains(' ', StringComparison.Ordinal) || !t.Contains('.', StringComparison.Ordinal)) return null;
        var url = t.Contains("://", StringComparison.Ordinal) ? t : "https://" + t;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http") || u.HostNameType != UriHostNameType.Dns) return null;
        var host = u.IdnHost.ToLowerInvariant();
        if (Asukey.Core.Bridge.PublicSuffixList.RegistrableDomain(host) is null) return null; // « co.uk », « fr » seuls : pas un site
        if (ForUrl(url) is { } known) return known;
        return new CatalogEntry(TitleFor(url), $"{u.Scheme}://{u.Authority}", false, false);
    }

    /// <summary>
    /// Titre d'un identifiant d'après son adresse (0.1.9) : nom du service connu, sinon le nom du site avec une
    /// majuscule (« compte.exemple.co.uk » → « Exemple »).
    /// </summary>
    public static string TitleFor(string url)
    {
        if (ForUrl(url) is { } known) return known.Name;
        var host = Watchtower.HostOf(url);
        if (host.Length == 0) return "";
        var site = Registrable(host);
        var label = site.Split('.')[0];
        return label.Length == 0 ? host : char.ToUpper(label[0], CultureInfo.CurrentCulture) + label[1..];
    }

    /// <summary>Entrée du catalogue correspondant à une adresse (pour Watchtower : 2FA et passkeys disponibles).</summary>
    public static CatalogEntry? ForUrl(string url)
    {
        var h = Watchtower.HostOf(url);
        if (h.Length == 0) return null;
        // Index préparé une fois (0.1.5) : avant, chaque recherche analysait l'adresse de toutes les entrées du
        // catalogue. Même résultat : la première entrée du catalogue dont l'hôte est h, ou dont le domaine est h
        // ou un suffixe de h.
        var (exact, site) = Index.Value;
        var best = int.MaxValue;
        if (exact.TryGetValue(h, out var i)) best = i;
        for (var s = h; ; )
        {
            if (site.TryGetValue(s, out var j) && j < best) best = j;
            var dot = s.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0) break;
            s = s[(dot + 1)..];
        }
        return best == int.MaxValue ? null : All[best];
    }

    private static readonly Lazy<(Dictionary<string, int> Exact, Dictionary<string, int> Site)> Index = new(() =>
    {
        var exact = new Dictionary<string, int>(StringComparer.Ordinal);
        var site = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < All.Count; i++)
        {
            var eh = Watchtower.HostOf(All[i].Url);
            if (eh.Length == 0) continue;
            exact.TryAdd(eh, i);
            site.TryAdd(Registrable(eh), i);
        }
        return (exact, site);
    });

    // Domaine enregistrable selon la liste des suffixes publics (0.1.6.1) : « amazon.co.uk » ne couvre plus tout « co.uk ».
    private static string Registrable(string host) => Asukey.Core.Bridge.PublicSuffixList.RegistrableDomain(host) ?? host;
}
