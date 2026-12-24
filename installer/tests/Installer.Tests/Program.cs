using System.Security.Cryptography;
using System.Text;
using InstallLauncher.Core;

// Tests isolés (Linux) de la logique pure. Chaque échec fait sortir
// avec un code non nul et un message clair.
int passed = 0;
int failed = 0;

void Check(string name, bool condition)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"OK   {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"FAIL {name}");
    }
}

void CheckThrows(string name, Action action)
{
    try
    {
        action();
        Check(name, false);
    }
    catch (Exception)
    {
        Check(name, true);
    }
}

var folders = new KnownFolders(
    UserProfile: @"C:\Users\test",
    LocalApplicationData: @"C:\Users\test\AppData\Local",
    Desktop: @"C:\Users\test\Desktop",
    Documents: @"C:\Users\test\Documents",
    Downloads: @"C:\Users\test\Downloads",
    ProgramFiles: @"C:\Program Files",
    ProgramFilesX86: @"C:\Program Files (x86)",
    WindowsDirectory: @"C:\Windows");

// Destination par défaut : dossiers utilisateur, pas Téléchargements/Documents.
string defaultDest = DestinationPolicy.DefaultDestination(folders);
Check("destination par défaut dans AppData\\Local\\Programs",
    defaultDest == @"C:\Users\test\AppData\Local\Programs\Launcher");
Check("destination par défaut acceptée",
    DestinationPolicy.Validate(defaultDest, folders) is null);

// Résolution : ajout du nom d'application si absent.
Check("dossier parent -> sous-dossier Launcher",
    DestinationPolicy.ResolveDestination(@"D:\Jeux") == @"D:\Jeux\Launcher");
Check("dossier déjà nommé Launcher inchangé",
    DestinationPolicy.ResolveDestination(@"D:\Jeux\Launcher\") == @"D:\Jeux\Launcher");
Check("casse ignorée pour le nom final",
    DestinationPolicy.ResolveDestination(@"D:\Jeux\launcher") == @"D:\Jeux\launcher");

// Refus.
Check("Téléchargements refusé",
    DestinationPolicy.Validate(@"C:\Users\test\Downloads\Launcher", folders) is not null);
Check("Documents refusé",
    DestinationPolicy.Validate(@"C:\Users\test\Documents\Launcher", folders) is not null);
Check("sous-dossier de Documents refusé",
    DestinationPolicy.Validate(@"C:\Users\test\Documents\Jeux\Launcher", folders) is not null);
Check("Bureau refusé",
    DestinationPolicy.Validate(@"C:\Users\test\Desktop\Launcher", folders) is not null);
Check("profil refusé",
    DestinationPolicy.Validate(@"C:\Users\test", folders) is not null);
Check("racine de disque refusée",
    DestinationPolicy.Validate(@"C:\", folders) is not null);
Check("Program Files refusé",
    DestinationPolicy.Validate(@"C:\Program Files\Launcher", folders) is not null);
Check("Windows refusé",
    DestinationPolicy.Validate(@"C:\Windows\Launcher", folders) is not null);
Check("chemin relatif refusé",
    DestinationPolicy.Validate(@"Jeux\Launcher", folders) is not null);
Check("chemin réseau refusé",
    DestinationPolicy.Validate(@"\\serveur\partage\Launcher", folders) is not null);
Check("autre disque accepté",
    DestinationPolicy.Validate(@"D:\Jeux\Launcher", folders) is null);
Check("préfixe trompeur accepté (Documents2)",
    DestinationPolicy.Validate(@"C:\Users\test\Documents2\Launcher", folders) is null);

// Manifeste.
string sha = new string('a', 64);
string manifestJson = $$"""
    {
      "appName": "Launcher",
      "version": "1.2.3",
      "exeName": "Launcher.exe",
      "payloadUrl": "launcher-payload-1.2.3.zip",
      "sha256": "{{sha}}",
      "sizeBytes": 4242,
      "uninstallerFileName": "Uninstall Launcher.exe",
      "dataDirectoryName": "Launcher"
    }
    """;
var manifestUrl = new Uri("https://example.org/launcher/manifest.json");
DistributionManifest manifest = ManifestParser.Parse(
    Encoding.UTF8.GetBytes(manifestJson), manifestUrl);
Check("manifeste parsé (version)", manifest.Version == "1.2.3");
Check("payloadUrl relative résolue",
    manifest.PayloadUrl.ToString() ==
    "https://example.org/launcher/launcher-payload-1.2.3.zip");
Check("taille lue", manifest.SizeBytes == 4242);

CheckThrows("payload HTTP public refusé", () =>
    ManifestParser.Parse(
        Encoding.UTF8.GetBytes(manifestJson.Replace(
            "launcher-payload-1.2.3.zip", "http://example.org/p.zip")),
        manifestUrl));
CheckThrows("hash invalide refusé", () =>
    ManifestParser.Parse(
        Encoding.UTF8.GetBytes(manifestJson.Replace(sha, "xyz")), manifestUrl));
CheckThrows("exeName avec chemin refusé", () =>
    ManifestParser.Parse(
        Encoding.UTF8.GetBytes(manifestJson.Replace(
            "\"Launcher.exe\"", "\"sous/Launcher.exe\"")), manifestUrl));

// Hash.
byte[] data = Encoding.UTF8.GetBytes("payload de test");
string hash = Integrity.Sha256Hex(data);
Check("sha256 correct",
    hash == "b480fa64dbed7940f0794a019b55d67ed32d853ae9a861bec3af2a581cebaac1");
using (var stream = new MemoryStream(data))
{
    string streamHash = await Integrity.Sha256HexAsync(stream);
    Check("sha256 flux = sha256 mémoire", streamHash == hash);
}
Check("comparaison de hash insensible à la casse",
    Integrity.HashMatches(hash.ToUpperInvariant(), hash));

// Signature ECDSA P-256 du manifeste (format DER, comme openssl).
using (ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256))
{
    byte[] manifestBytes = Encoding.UTF8.GetBytes(manifestJson);
    byte[] signature = ecdsa.SignData(
        manifestBytes, HashAlgorithmName.SHA256,
        DSASignatureFormat.Rfc3279DerSequence);
    string publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
    Check("signature valide acceptée",
        Integrity.VerifyManifestSignature(manifestBytes, signature, publicPem));
    byte[] tampered = Encoding.UTF8.GetBytes(
        manifestJson.Replace("1.2.3", "9.9.9"));
    Check("manifeste modifié refusé",
        !Integrity.VerifyManifestSignature(tampered, signature, publicPem));
}

// Zip slip.
string dest = Path.Combine(Path.GetTempPath(), "launcher-test-dest");
Check("entrée zip normale acceptée",
    ZipSafety.SafeDestinationPath(dest, "Launcher.exe") is not null);
Check("entrée zip sous-dossier acceptée",
    ZipSafety.SafeDestinationPath(dest, "assets/logo.png") is not null);
Check("zip slip .. refusé",
    ZipSafety.SafeDestinationPath(dest, "../evil.exe") is null);
Check("zip slip profond refusé",
    ZipSafety.SafeDestinationPath(dest, "a/../../evil.exe") is null);
Check("chemin absolu zip refusé",
    ZipSafety.SafeDestinationPath(dest, "/etc/passwd") is null);
Check("lecteur zip refusé",
    ZipSafety.SafeDestinationPath(dest, "C:/Windows/evil.exe") is null);

// Trace d'installation : aller-retour.
var record = new InstallRecord(
    "Launcher", "1.2.3", "Launcher.exe", "Uninstall Launcher.exe",
    "Launcher", @"C:\Users\test\AppData\Local\Programs\Launcher",
    ["Launcher.exe", "Uninstall Launcher.exe"],
    [@"C:\Users\test\Desktop\Launcher.lnk"],
    DateTimeOffset.UtcNow);
InstallRecord? roundTrip = InstallRecord.TryParse(record.ToJson());
Check("trace aller-retour",
    roundTrip is not null
    && roundTrip.Version == "1.2.3"
    && roundTrip.Files.Count == 2
    && roundTrip.Shortcuts.Count == 1);
Check("trace illisible -> null", InstallRecord.TryParse("{pas du json") is null);

Console.WriteLine();
Console.WriteLine($"{passed} réussis, {failed} échoués");
return failed == 0 ? 0 : 1;
