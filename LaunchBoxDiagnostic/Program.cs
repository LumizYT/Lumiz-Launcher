
using LumizLauncher.Modules.GamingHub.Services.LaunchBox;

var path = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "Laboratoire Lumiz",
    "Lumiz Launcher",
    "LaunchBox",
    "Current",
    "Metadata.xml");

var reader = new LaunchBoxXmlReader();

Console.WriteLine("=== DIAGNOSTIC LAUNCHBOX ===");
Console.WriteLine();

var searchNames = new[]
{
    "Genshin Impact",
    "Stumble Guys",
    "Meccha Chameleon",
    "What The Golf?"
};

foreach (var searchName in searchNames)
{
    Console.WriteLine($"JEU : {searchName}");
    Console.WriteLine("--------------------------------");

    var found = reader.ReadGames(path)
        .Where(game => string.Equals(
            game.Name,
            searchName,
            StringComparison.OrdinalIgnoreCase))
        .ToList();

    foreach (var game in found)
    {
        Console.WriteLine($"Nom         : {game.Name}");
        Console.WriteLine($"ID          : {game.PlatformGameId}");
        Console.WriteLine($"Plateforme  : {game.Platform}");
        Console.WriteLine($"Développeur : {game.Developer}");
        Console.WriteLine($"Éditeur     : {game.Publisher}");
        Console.WriteLine($"Année       : {game.ReleaseYear}");
        Console.WriteLine();
    }

    Console.WriteLine($"Nombre de fiches : {found.Count}");
    Console.WriteLine();
}
