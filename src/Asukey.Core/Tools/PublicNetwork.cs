using System.Net;
using System.Net.Sockets;

namespace Asukey.Core.Tools;

/// <summary>
/// Connexions vers Internet seulement (0.1.6.1). Les logos des sites sont téléchargés depuis des adresses que le
/// coffre contient ou qu'une page web indique ; un nom public peut pourtant pointer vers ton réseau local
/// (box, NAS, imprimante) ou être redirigé vers lui. Ce gestionnaire vérifie l'adresse IP réellement contactée et
/// refuse tout ce qui n'est pas une adresse publique.
/// </summary>
public static class PublicNetwork
{
    /// <summary>Vrai pour une adresse joignable sur Internet ; faux pour le local, le privé, le réservé.</summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127                    // « ce réseau », privé, boucle locale
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)                   // 100.64/10 : opérateur (CGNAT)
                || (b[0] == 169 && b[1] == 254)                                 // lien local
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)                    // privé
                || (b[0] == 192 && b[1] == 0 && b[2] == 0)                      // réservé IETF
                || (b[0] == 192 && b[1] == 0 && b[2] == 2)                      // documentation
                || (b[0] == 192 && b[1] == 168)                                 // privé
                || (b[0] == 198 && (b[1] == 18 || b[1] == 19))                  // bancs d'essai
                || (b[0] == 198 && b[1] == 51 && b[2] == 100) || (b[0] == 203 && b[1] == 0 && b[2] == 113) // documentation
                || b[0] >= 224);                                                // multidiffusion, réservé, diffusion
        }
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6None) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast) return false;
            var b = address.GetAddressBytes();
            if ((b[0] & 0xFE) == 0xFC) return false;                            // fc00::/7 : adresses locales uniques
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) return false; // 2001:db8::/32 : documentation
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B)   // 64:ff9b::/96 : traduction NAT64 → IPv4
                return IsPublicAddress(new IPAddress(b.AsSpan(12, 4)));
            return (b[0] & 0xE0) == 0x20;                                       // 2000::/3 : seules adresses globales
        }
        return false;
    }

    /// <summary>
    /// Gestionnaire HTTP qui ne se connecte qu'à des adresses publiques (y compris après une redirection) :
    /// le nom est résolu, les adresses non publiques sont écartées, et la connexion échoue s'il n'en reste aucune.
    /// </summary>
    public static SocketsHttpHandler CreateHandler()
    {
        return new SocketsHttpHandler
        {
            ConnectCallback = (context, ct) => FastConnect.Guard(async () =>
            {
                var host = context.DnsEndPoint.Host;
                var addresses = IPAddress.TryParse(host.Trim('[', ']'), out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
                var allowed = addresses.Where(IsPublicAddress).ToArray();
                if (allowed.Length == 0) throw new HttpRequestException($"{host} : adresse non publique, connexion refusée");
                // IPv6 et IPv4 en alternance (0.1.9) : une IPv6 injoignable ne fait plus attendre de longues secondes.
                var socket = await FastConnect.ConnectAsync(allowed, context.DnsEndPoint.Port, ct).ConfigureAwait(false);
                return (Stream)new NetworkStream(socket, ownsSocket: true);
            }),
        };
    }
}
