using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SprueGoblin.App.Resources;
using SprueGoblin.Core.Catalog;
using SprueGoblin.Core.Enrichment;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.App.ViewModels;

/// <summary>One part of a kit on the kit page, selectable for the slicer.</summary>
public sealed partial class PartViewModel(CatalogFile file, string fullPath, string pathInKit, MeshFacts? facts, Action selectionChanged)
    : ObservableObject
{
    public CatalogFile File { get; } = file;

    public string FullPath { get; } = fullPath;

    public string Name => File.Name;

    /// <summary>Where the part lies inside the kit, e.g. "Unsupported/BB1_Body.stl".</summary>
    public string PathInKit { get; } = pathInKit;

    /// <summary>The path inside the kit and, once described, what the AI saw in the part.</summary>
    public string ToolTipText => Ai is { Description.Length: > 0 } ai ? $"{PathInKit}\n{ai.Description}" : PathInKit;

    public bool IsSupported => File.Support is SupportStatus.Supported or SupportStatus.Presupported;

    /// <summary>What the AI said about the part; null until a kit has been described.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Labels), nameof(ToolTipText))]
    public partial PartEnrichment? Ai { get; set; }

    /// <summary>
    /// The role and the support status, e.g. "Arm · Unsupported"; empty when neither is known. The role comes from
    /// the file name, or from the AI when the name says nothing.
    /// </summary>
    public string Labels
    {
        get
        {
            PartRole role = File.Role != PartRole.Unknown ? File.Role : Ai?.Role ?? PartRole.Unknown;
            string?[] labels = [RoleText(role), SupportText(File.Support)];
            return string.Join(" · ", labels.OfType<string>());
        }
    }

    /// <summary>"32 × 28 × 49 mm", once the part has been measured.</summary>
    public string? SizeText => facts is null
        ? null
        : Texts.Format(KitStrings.PartSize, facts.Size.X, facts.Size.Y, facts.Size.Z);

    /// <summary>"931,574 triangles", once the part has been measured.</summary>
    public string? TrianglesText => facts is null
        ? null
        : Texts.ForCountOf(facts.TriangleCount, KitStrings.PartTriangle, KitStrings.PartTriangles, facts.TriangleCount);

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial Bitmap? Preview { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        selectionChanged();
    }

    /// <summary>The role in the user's language; null for <see cref="PartRole.Unknown"/>.</summary>
    public static string? RoleText(PartRole role)
    {
        return role switch
        {
            PartRole.Head => KitStrings.RoleHead,
            PartRole.Torso => KitStrings.RoleTorso,
            PartRole.Arm => KitStrings.RoleArm,
            PartRole.Leg => KitStrings.RoleLeg,
            PartRole.Backpack => KitStrings.RoleBackpack,
            PartRole.Shoulder => KitStrings.RoleShoulder,
            PartRole.Wing => KitStrings.RoleWing,
            PartRole.Shield => KitStrings.RoleShield,
            PartRole.Weapon => KitStrings.RoleWeapon,
            PartRole.Base => KitStrings.RoleBase,
            PartRole.Model => KitStrings.RoleModel,
            _ => null,
        };
    }

    private static string? SupportText(SupportStatus support)
    {
        return support switch
        {
            SupportStatus.Supported => KitStrings.Supported,
            SupportStatus.Presupported => KitStrings.Presupported,
            SupportStatus.Unsupported => KitStrings.Unsupported,
            _ => null,
        };
    }
}

/// <summary>A picture that came with the kit.</summary>
public sealed partial class PictureViewModel(string fullPath) : ObservableObject
{
    public string FullPath { get; } = fullPath;

    [ObservableProperty]
    public partial Bitmap? Image { get; set; }
}
