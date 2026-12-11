
using System.Globalization;
using System.Xml;
using LumizLauncher.Modules.GamingHub.Models;

namespace LumizLauncher.Modules.GamingHub.Services.LaunchBox;

public class LaunchBoxPlatformReader
{
    public IEnumerable<PlatformEntry> ReadPlatforms(
        string platformsPath,
        CancellationToken cancellationToken = default)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        using var reader = XmlReader.Create(platformsPath, settings);

        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.NodeType != XmlNodeType.Element ||
                reader.LocalName != "Platform")
            {
                continue;
            }

            using var platformReader = reader.ReadSubtree();

            var platform = ReadPlatform(platformReader);

            if (platform is not null)
                yield return platform;
        }
    }

    private static PlatformEntry? ReadPlatform(XmlReader reader)
    {
        string? name = null;
        string? emulated = null;
        string? releaseDate = null;
        string? developer = null;
        string? manufacturer = null;
        string? cpu = null;
        string? memory = null;
        string? graphics = null;
        string? sound = null;
        string? display = null;
        string? media = null;
        string? maxControllers = null;
        string? category = null;
        string? notes = null;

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
                    case "Name":
                        name = value;
                        break;

                    case "Emulated":
                        emulated = value;
                        break;

                    case "ReleaseDate":
                        releaseDate = value;
                        break;

                    case "Developer":
                        developer = value;
                        break;

                    case "Manufacturer":
                        manufacturer = value;
                        break;

                    case "Cpu":
                        cpu = value;
                        break;

                    case "Memory":
                        memory = value;
                        break;

                    case "Graphics":
                        graphics = value;
                        break;

                    case "Sound":
                        sound = value;
                        break;

                    case "Display":
                        display = value;
                        break;

                    case "Media":
                        media = value;
                        break;

                    case "MaxControllers":
                        maxControllers = value;
                        break;

                    case "Category":
                        category = value;
                        break;

                    case "Notes":
                        notes = value;
                        break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(name))
            return null;

        bool? parsedEmulated = null;

        if (bool.TryParse(emulated, out var parsedBoolean))
            parsedEmulated = parsedBoolean;

        DateTime? parsedReleaseDate = null;

        if (DateTime.TryParse(
            releaseDate,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsedDate))
        {
            parsedReleaseDate = parsedDate;
        }

        return new PlatformEntry
        {
            Name = name,
            Emulated = parsedEmulated,
            ReleaseDate = parsedReleaseDate,
            Developer = developer,
            Manufacturer = manufacturer,
            Cpu = cpu,
            Memory = memory,
            Graphics = graphics,
            Sound = sound,
            Display = display,
            Media = media,
            MaxControllers = maxControllers,
            Category = category,
            Notes = notes
        };
    }
}
