// Vérifie que la version Electron relit un coffre partagé écrit par Asukey.Core (après `dotnet run --project tests/Asukey.Tests`).
const path = require('path'), os = require('os'), fs = require('fs');
const S = require(path.join(process.env.COFFRE_ELECTRON_SRC || path.join(__dirname, '../../../coffre-win/src'), 'sharing.js'));
const v = require('../../tests/Asukey.Tests/Vectors/compat.json');
const r = S.decodeShared(fs.readFileSync(path.join(os.tmpdir(), 'coffre-csharp-shared.json'), 'utf8'), v.shared.alice);
if (!r.payload.items.some(i => i.title === 'Ajouté par C#')) { console.error('ÉCHEC'); process.exit(1); }
console.log('ok   la version Electron relit le fichier écrit par Asukey.Core (auteur : ' + r.writer.name + ')');
