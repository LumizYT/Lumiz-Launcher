using LumizLauncher.Core.Data;
using LumizLauncher.Core.Models;
using LumizLauncher.Core.Services;
using LumizLauncher.UI.ViewModels;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LumizLauncher.Tests;

/// <summary>
/// v0.8.2, bugs de notifications signalés par Liam le 21/12 au soir
/// après le test réel de la v0.8.0 : « marquer comme lu » doit faire
/// disparaître la carte immédiatement comme sur WhatsApp, les
/// notifications supprimées ou lues reviennent car la réponse n'est
/// pas enregistrée, le message de bienvenue réapparaît à chaque
/// lancement, et l'effacement depuis les Paramètres vide la base
/// sans vider l'écran. Règle de Liam : une réponse est enregistrée
/// durablement, la même question n'est jamais reposée.
/// </summary>
public sealed class V081Tests
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "lumiz-v081-" + Guid.NewGuid().ToString("N"));

    private LumizDatabase NewDatabase() => new(_root);

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(typeof(V081Tests).Assembly.Location)!);
        while (dir is not null &&
               !Directory.Exists(Path.Combine(dir.FullName, "LumizLauncher")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "LumizLauncher");
    }

    private static string ReadSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { SourceRoot() }.Concat(parts).ToArray()));

    [Fact]
    public void Marquer_comme_lu_disparait_immediatement_et_ne_revient_pas()
    {
        var db = NewDatabase();
        db.AddNotification("Titre 1", "Message 1");
        db.AddNotification("Titre 2", "Message 2", dedupeKey: "game-review:x");

        var vm = new NotificationsViewModel(db);
        vm.LoadPersisted();
        Assert.Equal(2, vm.Notifications.Count);

        var lu = vm.Notifications[0];
        vm.MarkRead(lu);
        // Disparition immédiate à l'écran et en base affichée.
        Assert.Single(vm.Notifications);
        Assert.DoesNotContain(vm.Notifications, n => n.Id == lu.Id);
        Assert.Equal(1, vm.UnreadCount);
        Assert.Single(db.LoadNotifications());
        // Réponse enregistrée durablement : jamais re-signalée.
        Assert.True(db.HasNotificationDedupeKey("game-review:x"));
        Assert.False(NotificationCenter.Publish(
            db, "Titre 2", "Message 2", dedupeKey: "game-review:x"));

        // Redémarrage simulé : nouvelle instance, même base.
        var vm2 = new NotificationsViewModel(NewDatabase());
        vm2.LoadPersisted();
        Assert.Single(vm2.Notifications);
        Assert.Equal("Titre 1", vm2.Notifications[0].Title);

        vm2.MarkRead(vm2.Notifications[0]);
        Assert.Empty(vm2.Notifications);
        Assert.False(vm2.HasUnread);

        var vm3 = new NotificationsViewModel(NewDatabase());
        vm3.LoadPersisted();
        Assert.Empty(vm3.Notifications);
    }

    [Fact]
    public void Bienvenue_persistee_une_seule_fois_lue_ne_revient_plus()
    {
        var vm = new NotificationsViewModel(NewDatabase());
        vm.LoadPersisted();
        var bienvenue = Assert.Single(vm.Notifications);
        Assert.Equal(NotificationCenter.WelcomeTitle, bienvenue.Title);
        Assert.True(bienvenue.Id > 0); // persistée, pas un message de session
        Assert.Equal(1, vm.UnreadCount);

        // Pas encore lue : elle reste au lancement suivant.
        var vm2 = new NotificationsViewModel(NewDatabase());
        vm2.LoadPersisted();
        Assert.Single(vm2.Notifications);

        vm2.MarkRead(vm2.Notifications[0]);
        Assert.Empty(vm2.Notifications);

        // Lue : plus jamais de retour, effacement compris.
        var db = NewDatabase();
        var vm3 = new NotificationsViewModel(db);
        vm3.LoadPersisted();
        Assert.Empty(vm3.Notifications);
        vm3.Clear();
        var vm4 = new NotificationsViewModel(NewDatabase());
        vm4.LoadPersisted();
        Assert.Empty(vm4.Notifications);
        Assert.True(db.HasNotificationDedupeKey(NotificationCenter.WelcomeDedupeKey));
    }

    [Fact]
    public void Bienvenue_effacee_sans_lecture_ne_revient_plus()
    {
        var vm = new NotificationsViewModel(NewDatabase());
        vm.LoadPersisted();
        Assert.Single(vm.Notifications);

        vm.Clear(); // « Tout effacer »
        Assert.Empty(vm.Notifications);

        var vm2 = new NotificationsViewModel(NewDatabase());
        vm2.LoadPersisted();
        Assert.Empty(vm2.Notifications);
    }

    [Fact]
    public void Bienvenue_pas_reaffichee_pour_un_utilisateur_existant()
    {
        // Base d'une version précédente : Liam a déjà vu la bienvenue
        // (message de session), la mise à jour ne doit pas la
        // réafficher une fois de plus, même historique vide.
        var db = NewDatabase();
        db.SetBoolSetting(LumizSettingKeys.AutostartEnabled, true);
        db.AddNotification("Ancienne", "Déjà traitée", dedupeKey: "game-review:y");
        db.ClearNotifications();

        var vm = new NotificationsViewModel(db);
        vm.LoadPersisted();
        Assert.Empty(vm.Notifications);
        Assert.True(db.HasNotificationDedupeKey(NotificationCenter.WelcomeDedupeKey));

        var vm2 = new NotificationsViewModel(NewDatabase());
        vm2.LoadPersisted();
        Assert.Empty(vm2.Notifications);
    }

    [Fact]
    public void Effacement_parametres_vide_aussi_l_ecran()
    {
        var db = NewDatabase();
        db.AddNotification("Titre", "Message", dedupeKey: "game-review:z");
        var vm = new NotificationsViewModel(db);
        vm.LoadPersisted();
        Assert.Single(vm.Notifications);
        Assert.True(vm.HasUnread);

        // Même abonnement que MainView (v0.8.2).
        void OnCleared() => vm.Clear();
        NotificationCenter.HistoryCleared += OnCleared;
        try
        {
            NotificationCenter.ClearHistory(db);
        }
        finally
        {
            NotificationCenter.HistoryCleared -= OnCleared;
        }

        Assert.Empty(vm.Notifications);
        Assert.False(vm.HasUnread);
        Assert.Empty(db.LoadNotifications());
        // Réponse durable : jamais re-signalée après effacement.
        Assert.False(db.AddNotification("Titre", "Message", dedupeKey: "game-review:z"));

        var vm2 = new NotificationsViewModel(NewDatabase());
        vm2.LoadPersisted();
        Assert.Empty(vm2.Notifications);
    }

    [Fact]
    public void Notification_lue_par_une_ancienne_version_jamais_reaffichee()
    {
        var db = NewDatabase();
        db.AddNotification("Ancienne lue", "Carte restée affichée en v0.8.0");
        // État laissé par la v0.8.0 : is_read=1, ligne toujours présente.
        using (var connection = new SqliteConnection(
                   $"Data Source={db.DatabasePath}"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE notifications SET is_read=1;";
            cmd.ExecuteNonQuery();
        }

        var vm = new NotificationsViewModel(db);
        vm.LoadPersisted();
        Assert.Empty(vm.Notifications);
        Assert.False(vm.HasUnread);
    }

    [Fact]
    public void Publish_rend_l_id_exact_de_chaque_carte()
    {
        var db = NewDatabase();
        db.SetBoolSetting(LumizSettingKeys.AutostartEnabled, true); // pas de bienvenue
        var publiees = new List<LauncherNotification>();
        void OnPublished(LauncherNotification n)
        {
            if (n.Title.StartsWith("V081-", StringComparison.Ordinal))
                publiees.Add(n);
        }
        NotificationCenter.Published += OnPublished;
        try
        {
            // Sans clé anti-doublon : l'ancien chemin relisait le plus
            // grand id et pouvait donner le même aux deux cartes.
            Assert.True(NotificationCenter.Publish(db, "V081-A", "a"));
            Assert.True(NotificationCenter.Publish(db, "V081-B", "b"));
        }
        finally
        {
            NotificationCenter.Published -= OnPublished;
        }

        Assert.Equal(2, publiees.Count);
        Assert.NotEqual(publiees[0].Id, publiees[1].Id);
        var enBase = db.LoadNotifications().Select(n => n.Id).ToHashSet();
        Assert.All(publiees, n => Assert.Contains(n.Id, enBase));

        var vm = new NotificationsViewModel(db);
        vm.LoadPersisted();
        Assert.Equal(2, vm.Notifications.Count);
        vm.MarkRead(vm.Notifications.Single(n => n.Title == "V081-A"));
        Assert.Equal("V081-B", Assert.Single(vm.Notifications).Title);
        Assert.Equal("V081-B", Assert.Single(db.LoadNotifications()).Title);
    }

    [Fact]
    public void Ajout_lu_ou_doublon_anti_doublon_ignore()
    {
        var vm = new NotificationsViewModel();
        vm.Add(new LauncherNotification { Id = 1, Title = "Lue", IsRead = true });
        Assert.Empty(vm.Notifications);

        vm.Add(new LauncherNotification { Id = 2, Title = "Question", DedupeKey = "q" });
        vm.Add(new LauncherNotification { Id = 3, Title = "Question bis", DedupeKey = "q" });
        Assert.Single(vm.Notifications);

        // Même déjà marquée lue, une carte encore affichée disparaît.
        var carte = vm.Notifications[0];
        carte.IsRead = true;
        vm.MarkRead(carte);
        Assert.Empty(vm.Notifications);
    }

    [Fact]
    public void Cablage_interface_effacement_et_bienvenue()
    {
        string settings = ReadSource("UI", "Settings", "SettingsView.xaml.cs");
        Assert.Contains("NotificationCenter.ClearHistory(database)", settings);
        Assert.DoesNotContain("database.ClearNotifications()", settings);

        string mainView = ReadSource("UI", "Views", "MainView.xaml.cs");
        Assert.Contains("NotificationCenter.HistoryCleared +=", mainView);
        // Plus de bienvenue de session recréée quand la liste est vide.
        Assert.DoesNotContain("Le studio est opérationnel", mainView);

        string notifications = ReadSource("UI", "Views", "MainView.Notifications.cs");
        Assert.Contains("HandleNotificationHistoryCleared", notifications);
    }

    [Fact]
    public void Version_082_partout()
    {
        string csproj = File.ReadAllText(
            Path.Combine(SourceRoot(), "LumizLauncher.csproj"));
        Assert.Contains("<Version>10.0.0</Version>", csproj);
        Assert.Contains("<AssemblyVersion>10.0.0.0</AssemblyVersion>", csproj);
        Assert.Contains("<FileVersion>10.0.0.0</FileVersion>", csproj);

        string uninstallCsproj = File.ReadAllText(Path.Combine(
            Directory.GetParent(SourceRoot())!.FullName,
            "LumizLauncher.Uninstall", "LumizLauncher.Uninstall.csproj"));
        Assert.Contains("<Version>10.0.0</Version>", uninstallCsproj);
    }
}
