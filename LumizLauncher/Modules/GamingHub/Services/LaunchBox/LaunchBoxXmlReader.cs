
using System.Globalization;
using System.Xml;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services.LaunchBox;

public class LaunchBoxXmlReader
{
    public IEnumerable<GameEntry> ReadGames(
        string metadataPath,
        CancellationToken cancellationToken = default)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        using var reader = XmlReader.Create(metadataPath, settings);

        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.NodeType != XmlNodeType.Element ||
                reader.LocalName != "Game")
            {
                continue;
            }

            using var gameReader = reader.ReadSubtree();

            var game = ReadGame(gameReader);

            if (game is not null)
                yield return game;
        }
    }

    private static GameEntry? ReadGame(XmlReader reader)
    {
        string? name = null;
        string? databaseId = null;
        string? overview = null;
        string? developer = null;
        string? publisher = null;
        string? platform = null;
        string? releaseDate = null;
        string? releaseYear = null;
        string? communityRating = null;
        string? communityRatingCount = null;
        string? maxPlayers = null;
        string? releaseType = null;
        string? esrb = null;
        string? videoUrl = null;

        var genres = new List<string>();

        string? currentElement = null;

        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                currentElement = reader.LocalName;
            }
            else if (reader.NodeType == XmlNodeType.EndElement)
            {
                currentElement = null;
            }
            else if (reader.NodeType == XmlNodeType.Text ||
                     reader.NodeType == XmlNodeType.CDATA)
            {
                var value = reader.Value.Trim();

                if (string.IsNullOrEmpty(value))
                    continue;

                switch (currentElement)
                {
                    case "CommunityRating":
    communityRating = value;
    break;

case "CommunityRatingCount":
    communityRatingCount = value;
    break;

case "MaxPlayers":
    maxPlayers = value;
    break;

case "ReleaseType":
    releaseType = value;
    break;

case "ESRB":
    esrb = value;
    break;

case "VideoURL":
    videoUrl = value;
    break;
                    case "Name":
                        name = value;
                        break;

                    case "DatabaseID":
                        databaseId = value;
                        break;

                    case "Overview":
                        overview = value;
                        break;

                    case "Developer":
                        developer = value;
                        break;

                    case "Publisher":
                        publisher = value;
                        break;

                    case "Platform":
                        platform = value;
                        break;

                    case "ReleaseDate":
                        releaseDate = value;
                        break;

                    case "ReleaseYear":
                        releaseYear = value;
                        break;

                    case "Genre":
                    case "Genres":
                        genres.AddRange(
                            value.Split(
                                ',',
                                StringSplitOptions.RemoveEmptyEntries |
                                StringSplitOptions.TrimEntries));
                        break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(name))
            return null;

DateTime? parsedDate = null;
int? parsedYear = null;

if (DateTime.TryParse(
    releaseDate,
    CultureInfo.InvariantCulture,
    DateTimeStyles.None,
    out var date))
{
    parsedDate = date;
}

if (int.TryParse(releaseYear, out var parsedReleaseYear) &&
    parsedReleaseYear >= 1970 && parsedReleaseYear <= 2100)
{
    parsedYear = parsedReleaseYear;
}

else if (int.TryParse(releaseYear, out var year) &&
         year >= 1970 && year <= 2100)
{
    parsedDate = new DateTime(year, 1, 1);
}

        double? parsedCommunityRating = null;
int? parsedCommunityRatingCount = null;
int? parsedMaxPlayers = null;

if (double.TryParse(
    communityRating,
    NumberStyles.Float,
    CultureInfo.InvariantCulture,
    out var rating))
{
    parsedCommunityRating = rating;
}

if (int.TryParse(
    communityRatingCount,
    NumberStyles.Integer,
    CultureInfo.InvariantCulture,
    out var ratingCount))
{
    parsedCommunityRatingCount = ratingCount;
}

if (int.TryParse(
    maxPlayers,
    NumberStyles.Integer,
    CultureInfo.InvariantCulture,
    out var players))
{
    parsedMaxPlayers = players;
}

        return new GameEntry
        {
            Id = Guid.NewGuid().ToString(),
            Name = name,
            PlatformGameId = databaseId,
            Description = overview,
            Developer = developer,
            Publisher = publisher,
            Platform = platform,
            ReleaseDate = parsedDate,
            ReleaseYear = parsedYear,
            Genres = genres.Distinct(
                StringComparer.OrdinalIgnoreCase).ToList(),
            VerificationSource = "LaunchBox",
            MetadataLastUpdated = DateTime.Now,
            IsInstalled = false,
            CommunityRating = parsedCommunityRating,
CommunityRatingCount = parsedCommunityRatingCount,
MaxPlayers = parsedMaxPlayers,
ReleaseType = releaseType,
ESRB = esrb,
VideoUrl = videoUrl,
        };
    }
}
