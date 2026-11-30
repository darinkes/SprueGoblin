using System.Text.RegularExpressions;

namespace SprueGoblin.Core.Scanning;

/// <param name="Key">The same for every size of one picture, so a kit lists each picture once, in its best size.</param>
/// <param name="PartName">The file name (without extension) of the part this is a picture of; null for the kit.</param>
/// <param name="Rank">Higher is larger; 0 for pictures without a size in their name.</param>
public sealed record PreviewName(string Key, string? PartName, int Rank);

/// <summary>
/// Reads the names Thingiverse gives its pictures. "images/large_preview_body.stl" is a picture of the part
/// "files/body.stl"; "images/&lt;hash&gt;_preview_featured.jpg" one of the whole kit. Other pictures may still be
/// named like a part ("Body.png" next to "Body.stl").
/// </summary>
public static partial class PreviewNames
{
    private static readonly string[] s_sizes = ["tiny", "tinycard", "small", "card", "medium", "large", "featured"];
    private static readonly string[] s_kinds = ["thumb", "display", "preview"];

    public static PreviewName Parse(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName);

        Match sized = SizedPartPicture().Match(name);
        if (sized.Success)
        {
            string partName = sized.Groups["name"].Value;
            return new PreviewName(KeyOf(partName), partName, Rank(sized.Groups["size"].Value, sized.Groups["kind"].Value));
        }

        Match hashed = HashedKitPicture().Match(name);
        if (hashed.Success)
        {
            return new PreviewName(hashed.Groups["hash"].Value, null, Rank(hashed.Groups["size"].Value, hashed.Groups["kind"].Value));
        }

        return new PreviewName(KeyOf(name), name, 0);
    }

    private static string KeyOf(string name)
    {
        return name.ToLowerInvariant();
    }

    /// <summary>The size counts most; of two pictures in the same size a preview beats a thumbnail.</summary>
    private static int Rank(string size, string kind)
    {
        int sizeRank = Array.IndexOf(s_sizes, size.ToLowerInvariant()) + 1;
        int kindRank = Array.IndexOf(s_kinds, kind.ToLowerInvariant()) + 1;
        return (sizeRank * 10) + kindRank;
    }

    [GeneratedRegex(@"^(?<size>tiny|tinycard|small|card|medium|large)_(?<kind>preview|thumb|display)_(?<name>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SizedPartPicture();

    [GeneratedRegex(@"^(?<hash>[0-9a-f]{32})_(?<kind>preview|thumb|display)_(?<size>tiny|tinycard|small|card|medium|large|featured)$", RegexOptions.IgnoreCase)]
    private static partial Regex HashedKitPicture();
}
