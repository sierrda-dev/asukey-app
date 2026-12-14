using System.Text.Json.Serialization;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;

namespace Asukey.Core.Json;

/// <summary>
/// Sérialisation générée à la compilation (0.1.5) pour les types enregistrés sur disque : plus rapide que la
/// réflexion (enregistrement du coffre, copies d'éléments, réglages) et compatible avec la compilation native.
/// Mêmes règles que <see cref="Canon.Options"/> : noms camelCase, valeurs nulles omises. Un test vérifie que le
/// résultat est identique octet pour octet à l'ancienne sérialisation.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    NumberHandling = JsonNumberHandling.AllowReadingFromString)]
[JsonSerializable(typeof(VaultData))]
[JsonSerializable(typeof(VaultItem))]
[JsonSerializable(typeof(List<VaultItem>))]
[JsonSerializable(typeof(List<VaultRef>))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, string>>))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Policy))]
public sealed partial class AsukeyJsonContext : JsonSerializerContext;
