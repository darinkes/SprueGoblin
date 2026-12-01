using System.Numerics;

namespace SprueGoblin.Core.Catalog;

/// <summary>What a mesh is like, in millimetres. Measured by the preview renderer, stored by fingerprint.</summary>
/// <param name="Volume">In cubic millimetres; only meaningful for a closed mesh.</param>
public sealed record MeshFacts(long TriangleCount, Vector3 Minimum, Vector3 Maximum, double Volume)
{
    public Vector3 Size => Maximum - Minimum;
}

/// <summary>A distinct mesh content that may need a preview, with one file that has it.</summary>
/// <param name="RendererVersion">The renderer version of the stored preview or error; null if there is none.</param>
/// <param name="HasFailed">True when that renderer version could not read the mesh.</param>
/// <param name="Size">The file's size in bytes; the biggest are rendered first.</param>
/// <param name="QuarterTurns">How often the user turned the mesh a quarter about its X axis; see CatalogDatabase.SetMeshTurns.</param>
public sealed record PreviewCandidate(string Fingerprint, string Path, Scanning.FileKind Kind, int? RendererVersion, bool HasFailed, long Size, int QuarterTurns = 0);
