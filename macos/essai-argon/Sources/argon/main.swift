import Foundation
// Essai temporaire : la même dérivation qu'à l'ouverture d'un coffre, en boucle, hors du fil principal.
let a = CommandLine.arguments
let mode = a[1], seconds = Double(a[2])!, lanes = Int(a[3])!, memory = Int(a[4])!
let password = Array("Un-mot-de-passe-solide-1".utf8), salt = [UInt8](repeating: 7, count: 16)
@Sendable func one() -> [UInt8] { Argon2.hashId(password: password, salt: salt, memoryKiB: memory, iterations: 2, parallelism: lanes) }
let expected = one(), start = Date()
var n = 0
while Date().timeIntervalSince(start) < seconds {
    let got = mode == "direct" ? one() : await Task.detached(priority: .userInitiated) { one() }.value
    n += 1
    if got != expected { FileHandle.standardError.write(Data("RÉSULTAT FAUX au tour \(n)\n".utf8)); exit(3) }
}
FileHandle.standardError.write(Data("\(mode) \(lanes) voies : \(n) dérivations, aucun arrêt\n".utf8))
