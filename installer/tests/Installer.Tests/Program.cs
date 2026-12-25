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
    WindowsDirectory: @"C:\Windows",
    Programs: @"C:\Users\test\AppData\Roaming\Microsoft\Windows\Start Menu\Programs",
    CommonDesktop: @"C:\Users\Public\Desktop",
    CommonPrograms: @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs",
    CommonApplicationData: @"C:\ProgramData");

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
Check("Program Files accepté (zone machine v0.9.2)",
    DestinationPolicy.Validate(@"C:\Program Files\Launcher", folders) is null);
Check("Program Files lui-même refusé (sous-dossier requis)",
    DestinationPolicy.Validate(@"C:\Program Files", folders) is not null);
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
      "uninstallerFileName": "Uninstaller.exe",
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
Check("désinstallateur déclaré dans le payload",
    manifest.UninstallerFileName == "Uninstaller.exe");
// Ancien manifeste v0.9.2 avec asset désinstallateur séparé : les
// champs sont ignorés, aucun téléchargement séparé possible.
string legacyManifestJson = manifestJson.Replace(
    "\"dataDirectoryName\"",
    "\"uninstallerUrl\": \"https://example.org/Uninstaller.exe\","
    + "\"uninstallerSha256\": \"" + sha + "\","
    + "\"dataDirectoryName\"");
DistributionManifest legacyManifest = ManifestParser.Parse(
    Encoding.UTF8.GetBytes(legacyManifestJson), manifestUrl);
Check("anciens champs désinstallateur séparé ignorés",
    legacyManifest.PayloadUrl == manifest.PayloadUrl
    && typeof(DistributionManifest).GetProperty("UninstallerUrl") is null
    && typeof(DistributionManifest).GetProperty("UninstallerSha256") is null);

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
    "Launcher", "1.2.3", "Launcher.exe", "Uninstaller.exe",
    "Launcher", @"C:\Users\test\AppData\Local\Programs\Launcher",
    ["Launcher.exe", "Uninstaller.exe"],
    [@"C:\Users\test\Desktop\Launcher.lnk"],
    DateTimeOffset.UtcNow);
InstallRecord? roundTrip = InstallRecord.TryParse(record.ToJson());
Check("trace aller-retour",
    roundTrip is not null
    && roundTrip.Version == "1.2.3"
    && roundTrip.Files.Count == 2
    && roundTrip.Shortcuts.Count == 1);
Check("trace illisible -> null", InstallRecord.TryParse("{pas du json") is null);


// ---- Installation classique v0.9.2 : portée, registre, raccourcis ----

// Portée : utilisateur par défaut, machine dans les zones système.
Check("portée utilisateur (défaut AppData)",
    DestinationPolicy.ClassifyScope(defaultDest, folders) == InstallScope.PerUser);
Check("portée utilisateur (autre disque)",
    DestinationPolicy.ClassifyScope(@"D:\Jeux\Launcher", folders)
        == InstallScope.PerUser);
Check("portée machine (Program Files)",
    DestinationPolicy.ClassifyScope(@"C:\Program Files\Launcher", folders)
        == InstallScope.Machine);
Check("portée machine (Program Files x86)",
    DestinationPolicy.ClassifyScope(@"C:\Program Files (x86)\Launcher", folders)
        == InstallScope.Machine);
Check("portée machine (ProgramData)",
    DestinationPolicy.ClassifyScope(@"C:\ProgramData\Launcher", folders)
        == InstallScope.Machine);
Check("préfixe trompeur pas machine (Program Files2)",
    DestinationPolicy.ClassifyScope(@"C:\Program Files2\Launcher", folders)
        == InstallScope.PerUser);

// Élévation : machine sans admin seulement, avant téléchargement.
Check("élévation requise machine sans admin",
    DestinationPolicy.RequiresElevation(
        @"C:\Program Files\Launcher", folders, isAdministrator: false));
Check("pas d'élévation machine avec admin",
    !DestinationPolicy.RequiresElevation(
        @"C:\Program Files\Launcher", folders, isAdministrator: true));
Check("pas d'élévation utilisateur sans admin",
    !DestinationPolicy.RequiresElevation(
        defaultDest, folders, isAdministrator: false));

// Nom exact du désinstallateur + compatibilité historique.
Check("nom actuel exact Uninstaller.exe",
    UninstallerNames.Current == "Uninstaller.exe"
    && ManifestParser.DefaultUninstallerFileName == "Uninstaller.exe");
Check("ancien nom reconnu",
    UninstallerNames.IsUninstallerName("Uninstall Launcher.exe")
    && UninstallerNames.IsUninstallerName("Uninstaller.exe")
    && !UninstallerNames.IsUninstallerName("Launcher.exe"));
Check("candidats désinstallateur (trace historique)",
    UninstallerNames.Candidates("Uninstall Launcher.exe").Count == 2
    && UninstallerNames.Candidates("Uninstall Launcher.exe")[0]
        == "Uninstall Launcher.exe"
    && UninstallerNames.Candidates(null).Contains("Uninstaller.exe"));

// Entrée registre HKCU (utilisateur) : valeurs exactes.
string installDir = @"C:\Users\test\AppData\Local\Programs\Launcher";
UninstallRegistryEntry hkcu = UninstallRegistryEntry.Build(
    InstallScope.PerUser, "Launcher", "0.9.2", installDir,
    installDir + @"\Launcher.exe", installDir + @"\Uninstaller.exe",
    123456, new DateTime(2026, 12, 24));
var hkcuValues = hkcu.Values.ToDictionary(v => v.Key, v => v.Value);
Check("registre HKCU ruche et clé",
    hkcu.HiveName == "HKCU"
    && hkcu.KeyPath
        == @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Launcher");
Check("registre HKCU DisplayName/Version/Publisher",
    (string)hkcuValues["DisplayName"] == "Launcher"
    && (string)hkcuValues["DisplayVersion"] == "0.9.2"
    && (string)hkcuValues["Publisher"] == "Laboratoire Lumiz");
Check("registre HKCU InstallLocation/DisplayIcon",
    (string)hkcuValues["InstallLocation"] == installDir
    && (string)hkcuValues["DisplayIcon"] == installDir + @"\Launcher.exe,0");
Check("registre HKCU UninstallString lance Uninstaller.exe",
    (string)hkcuValues["UninstallString"]
        == "\"" + installDir + @"\Uninstaller.exe" + "\"");
Check("registre HKCU QuietUninstallString silencieux",
    (string)hkcuValues["QuietUninstallString"]
        == "\"" + installDir + @"\Uninstaller.exe" + "\" --silencieux");
Check("registre HKCU EstimatedSize/InstallDate/NoModify/NoRepair",
    (int)hkcuValues["EstimatedSize"] == 123456
    && (string)hkcuValues["InstallDate"] == "20261224"
    && (int)hkcuValues["NoModify"] == 1
    && (int)hkcuValues["NoRepair"] == 1);

// Entrée registre HKLM (machine) : même contrat, autre ruche/dossier.
string machineDir = @"C:\Program Files\Launcher";
UninstallRegistryEntry hklm = UninstallRegistryEntry.Build(
    InstallScope.Machine, "Launcher", "0.9.2", machineDir,
    machineDir + @"\Launcher.exe", machineDir + @"\Uninstaller.exe",
    123456, new DateTime(2026, 12, 24));
Check("registre HKLM ruche et UninstallString",
    hklm.HiveName == "HKLM"
    && (string)hklm.Values.ToDictionary(v => v.Key, v => v.Value)
        ["UninstallString"]
        == "\"" + machineDir + @"\Uninstaller.exe" + "\"");

// Retrait d'entrée : seulement si elle désigne cette installation.
Check("retrait entrée même dossier",
    UninstallRegistryEntry.ShouldRemoveExistingEntry(
        installDir, null, installDir));
Check("retrait entrée commande actuelle",
    UninstallRegistryEntry.ShouldRemoveExistingEntry(
        null, "\"" + installDir + @"\Uninstaller.exe" + "\"", installDir));
Check("retrait entrée commande historique",
    UninstallRegistryEntry.ShouldRemoveExistingEntry(
        null,
        "\"" + installDir + @"\Uninstall Launcher.exe" + "\"",
        installDir));
Check("entrée autre dossier jamais retirée",
    !UninstallRegistryEntry.ShouldRemoveExistingEntry(
        @"D:\Autre\Launcher",
        "\"" + @"D:\Autre\Launcher\Uninstaller.exe" + "\"",
        installDir));

// Raccourcis : Démarrer toujours, Bureau option, portée respectée.
var perUserShortcuts = ShortcutPlan.Build(
    InstallScope.PerUser, folders, "Launcher", createDesktopShortcut: false);
Check("Démarrer toujours créé sans Bureau",
    perUserShortcuts.Count == 1
    && perUserShortcuts[0].Kind == ShortcutPlan.StartMenuKind
    && perUserShortcuts[0].Path.EndsWith(
        @"Start Menu\Programs\Launcher.lnk", StringComparison.Ordinal));
var perUserDesktop = ShortcutPlan.Build(
    InstallScope.PerUser, folders, "Launcher", createDesktopShortcut: true);
Check("Bureau utilisateur en option",
    perUserDesktop.Count == 2
    && perUserDesktop.Any(t => t.Path == @"C:\Users\test\Desktop\Launcher.lnk"));
var machineShortcuts = ShortcutPlan.Build(
    InstallScope.Machine, folders, "Launcher", createDesktopShortcut: true);
Check("raccourcis communs en portée machine",
    machineShortcuts.Any(t => t.Path
        == @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Launcher.lnk")
    && machineShortcuts.Any(t => t.Path == @"C:\Users\Public\Desktop\Launcher.lnk"));
Check("emplacements par défaut désinstallation (4)",
    ShortcutPlan.DefaultShortcutPaths(folders, "Launcher").Count == 4);

// Relance élevée : arguments aller-retour.
string[] elevatedArgs = InstallerLaunchArguments.BuildElevatedArguments(
    machineDir, createDesktopShortcut: true,
    "https://example.org/manifest.json");
InstallerLaunchArguments parsedArgs = InstallerLaunchArguments.Parse(elevatedArgs);
Check("arguments élévation aller-retour",
    parsedArgs.ElevatedInstall
    && parsedArgs.Destination == machineDir
    && parsedArgs.CreateDesktopShortcut == true
    && parsedArgs.ManifestUrl == "https://example.org/manifest.json");

// Données : préservées par défaut, supprimées seulement sur choix.
Check("données gardées par défaut",
    !UninstallDataPlan.DefaultDeleteData
    && UninstallDataPlan.DirectoriesToDelete(
        deleteData: false,
        @"C:\Users\test\AppData\Local",
        @"C:\Users\test\AppData\Roaming",
        "Launcher").Count == 0);
var dataToDelete = UninstallDataPlan.DirectoriesToDelete(
    deleteData: true,
    @"C:\Users\test\AppData\Local",
    @"C:\Users\test\AppData\Roaming",
    "Launcher");
Check("données supprimées sur choix explicite",
    dataToDelete.Count == 3
    && dataToDelete[0] == @"C:\Users\test\AppData\Local\Launcher"
    && dataToDelete.Any(d => d.Contains("UserSecrets")));
Check("nom de données dangereux refusé",
    UninstallDataPlan.DirectoriesToDelete(
        true, @"C:\Users\test\AppData\Local",
        @"C:\Users\test\AppData\Roaming", @"..\evil").Count == 0);
Check("autostart retiré seulement si pointe sur nous",
    UninstallDataPlan.ShouldRemoveAutostartValue(
        "\"" + installDir + @"\Launcher.exe" + "\" --background",
        installDir + @"\Launcher.exe")
    && !UninstallDataPlan.ShouldRemoveAutostartValue(
        @"C:\Autre\Launcher.exe", installDir + @"\Launcher.exe"));

// Trace v0.9.2 : portée aller-retour ; ancienne trace sans portée.
var machineRecord = new InstallRecord(
    "Launcher", "0.9.2", "Launcher.exe", "Uninstaller.exe",
    "Launcher", machineDir,
    ["Launcher.exe", "Uninstaller.exe"],
    [@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Launcher.lnk"],
    DateTimeOffset.UtcNow,
    InstallScopeNames.Machine);
InstallRecord? machineRoundTrip = InstallRecord.TryParse(machineRecord.ToJson());
Check("trace portée machine aller-retour",
    machineRoundTrip is not null
    && machineRoundTrip.Scope == InstallScopeNames.Machine
    && machineRoundTrip.UninstallerFileName == "Uninstaller.exe");
string legacyJson = """
    {
      "appName": "Launcher",
      "version": "0.9.1",
      "exeName": "Launcher.exe",
      "uninstallerFileName": "Uninstall Launcher.exe",
      "dataDirectoryName": "Launcher",
      "installDirectory": "C:\\Users\\test\\AppData\\Local\\Programs\\Launcher",
      "files": ["Launcher.exe", "Uninstall Launcher.exe"],
      "shortcuts": ["C:\\Users\\test\\Desktop\\Launcher.lnk"]
    }
    """;
InstallRecord? legacyRecord = InstallRecord.TryParse(legacyJson);
Check("ancienne trace v0.9.1 lisible (perUser, nom historique)",
    legacyRecord is not null
    && legacyRecord.Scope == InstallScopeNames.PerUser
    && legacyRecord.UninstallerFileName == "Uninstall Launcher.exe"
    && legacyRecord.Files.Contains("Uninstall Launcher.exe"));


// ---- Régression v0.9.4 : double-clic sans fenêtre + README ----
// La v0.9.3 (WinForms + PublishTrimmed + suppression de l'erreur
// SDK) pouvait se fermer silencieusement au double-clic. Ces tests
// lisent les sources du dépôt et verrouillent le correctif.
string? repoRoot = null;
foreach (string start in new[]
         { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
{
    string? dir = start;
    while (dir is not null && repoRoot is null)
    {
        if (File.Exists(Path.Combine(
                dir, "installer", "InstallLauncher",
                "InstallLauncher.csproj")))
            repoRoot = dir;
        dir = Directory.GetParent(dir)?.FullName;
    }
}
Check("racine du dépôt retrouvée pour les tests de régression",
    repoRoot is not null);
if (repoRoot is not null)
{
    string ReadRepo(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { repoRoot }.Concat(parts).ToArray()));

    string installerCsproj = ReadRepo(
        "installer", "InstallLauncher", "InstallLauncher.csproj");
    string uninstallerCsproj = ReadRepo(
        "installer", "UninstallLauncher", "UninstallLauncher.csproj");
    Check("installateur : PublishTrimmed=false (WinForms non trimmé)",
        installerCsproj.Contains("<PublishTrimmed>false</PublishTrimmed>"));
    Check("installateur : aucun _SuppressWinFormsTrimError",
        !installerCsproj.Contains("_SuppressWinFormsTrimError>true"));
    Check("installateur : single-file compressé conservé",
        installerCsproj.Contains("<PublishSingleFile>true</PublishSingleFile>")
        && installerCsproj.Contains(
            "<EnableCompressionInSingleFile>true</EnableCompressionInSingleFile>"));
    Check("désinstallateur : PublishTrimmed=false aussi",
        uninstallerCsproj.Contains("<PublishTrimmed>false</PublishTrimmed>")
        && !uninstallerCsproj.Contains("_SuppressWinFormsTrimError>true"));

    string program = ReadRepo(
        "installer", "InstallLauncher", "Program.cs");
    Check("handlers globaux ThreadException + UnhandledException",
        program.Contains("Application.ThreadException")
        && program.Contains("AppDomain.CurrentDomain.UnhandledException")
        && program.Contains("UnhandledExceptionMode.CatchException"));
    Check("erreur fatale : dialogue propre + journal installer-error.log",
        program.Contains("LauncherDialog.Show")
        && program.Contains("installer-error.log"));

    string mainForm = ReadRepo(
        "installer", "InstallLauncher", "MainForm.cs");
    int loadStart = mainForm.IndexOf("private void LoadDefaults()");
    int loadEnd = mainForm.IndexOf("private void OnBrowse");
    string loadDefaults = loadStart >= 0 && loadEnd > loadStart
        ? mainForm[loadStart..loadEnd] : string.Empty;
    Check("LoadDefaults : aucun réseau/manifeste à l'ouverture",
        loadDefaults.Length > 0
        && !loadDefaults.Contains("HttpClient")
        && !loadDefaults.Contains("InstallAsync")
        && !loadDefaults.Contains("Download"));
    Check("LoadDefaults : exceptions capturées, statut affiché",
        loadDefaults.Contains("catch (Exception")
        && loadDefaults.Contains("SetStatus"));
    Check("manifeste lu seulement après clic Installer (OnInstall)",
        mainForm.IndexOf("engine.InstallAsync")
            > mainForm.IndexOf("private async void OnInstall"));

    // Désinstallateur public : arrêt tray via événement Quit (v0.9.5).
    Check("événement Quit identique à l'app publique",
        AppQuitSignal.QuitEventName == @"Local\Launcher.SingleInstance.Quit");
    {
        string uninstaller = ReadRepo(
            "installer", "UninstallLauncher", "Program.cs");
        Check("désinstallateur signale Quit avant CloseMainWindow",
            uninstaller.IndexOf("AppQuitSignal.Signal()")
                < uninstaller.IndexOf("process.CloseMainWindow()"));
        Check("désinstallateur vérifie la suppression avant succès",
            uninstaller.Contains("Désinstallation incomplète"));
        // Cycle de vie v0.9.6 : trois Uninstaller restaient ouverts
        // à 0 % (aucune instance unique, dialogue modal invisible
        // dans la barre des tâches, attente parent sans timeout).
        Check("désinstallateur instance unique mutex nommé",
            UninstallerLifecycle.MutexName
                == @"Local\Launcher.Uninstaller.SingleInstance"
            && uninstaller.Contains("TryAcquire()")
            && uninstaller.Contains("AcquireAfterHandover()")
            && uninstaller.Contains("return 2;"));
        Check("relais mutex parent vers copie temporaire borné",
            uninstaller.Contains("ready.WaitOne(UninstallerLifecycle.StagedReadyTimeout)")
            && uninstaller.Contains("ReleaseForHandover()")
            && UninstallerLifecycle.HandoverTimeout
                == TimeSpan.FromSeconds(30));
        Check("parent silencieux attente bornée puis arrêt arbre",
            uninstaller.Contains("SilentWaitTimeout")
            && uninstaller.Contains("process.Kill(entireProcessTree: true)")
            && !uninstaller.Contains("process.WaitForExit();"));
        Check("dialogues désinstallateur fermeture automatique",
            uninstaller.Contains("ShowAutoClose")
            && UninstallerLifecycle.SuccessDialogSeconds == 5
            && UninstallerLifecycle.FailureDialogSeconds == 20);
        string dialog = ReadRepo(
            "installer", "InstallLauncher", "Core", "LauncherDialog.cs");
        Check("dialogue visible barre des tâches et premier plan",
            dialog.Contains("ShowInTaskbar = true")
            && dialog.Contains("TopMost = true")
            && !dialog.Contains("ShowInTaskbar = false"));
        Check("auto-suppression seulement copie temporaire bornée",
            UninstallerLifecycle.IsStagedTempCopy(
                @"C:\Users\test\AppData\Local\Temp\Uninstaller-abc123.exe",
                @"C:\Users\test\AppData\Local\Temp")
            && !UninstallerLifecycle.IsStagedTempCopy(
                @"C:\Users\test\AppData\Local\Programs\Launcher\Uninstaller.exe",
                @"C:\Users\test\AppData\Local\Temp")
            && UninstallerLifecycle.SelfDeleteCommand(
                    @"C:\Temp\Uninstaller-abc123.exe")
                .Contains("for /L %i in (1,1,30)"));
        Check("auto-suppression succès échec annulation finally",
            uninstaller.Contains("finally")
            && uninstaller.IndexOf("ScheduleSelfDelete();")
                > uninstaller.IndexOf("La désinstallation n'a pas pu se faire."));
        Check("clics répétés désinstaller ignorés pendant préparation",
            uninstaller.Contains("if (_staging)")
            && uninstaller.Contains("_uninstallButton.Enabled = false"));
        Check("nom événement relais validé",
            UninstallerLifecycle.IsValidHandoverEventName(
                UninstallerLifecycle.NewHandoverEventName())
            && !UninstallerLifecycle.IsValidHandoverEventName(
                @"Local\Autre.Evenement"));
    }

    string readme = ReadRepo("README.md");
    Check("README : chemin par défaut exact %LocalAppData%\\Programs\\Launcher",
        readme.Contains(@"%LocalAppData%\Programs\Launcher"));
    Check("README : commande cd PowerShell dossier par défaut",
        readme.Contains(@"cd ""$env:LocalAppData\Programs\Launcher"""));
    Check("README : variante Program Files exacte",
        readme.Contains(@"cd ""C:\Program Files\Launcher"""));
    Check("README : commandes nom affiché complètes",
        readme.Contains(@".\Launcher.exe --set-display-name ""Mon Nom""")
        && readme.Contains(@".\Launcher.exe --get-display-name")
        && readme.Contains(@".\Launcher.exe --reset-display-name"));
}

Console.WriteLine();
Console.WriteLine($"{passed} réussis, {failed} échoués");
return failed == 0 ? 0 : 1;
