using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Xml;
using SprueGoblin.Core.Scanning;

namespace SprueGoblin.Meshes;

/// <summary>
/// 3MF: a ZIP with XML models. Only what the build lists is drawn, with its transforms. Objects are meshes or
/// lists of components; Bambu Studio puts the meshes into other model files of the package and refers to them
/// with the production extension's "path" attribute.
/// </summary>
internal static class ThreeMfReader
{
    private const string RootModelPath = "/3D/3dmodel.model";
    private const string ProductionNamespace = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";

    // Components may refer to each other; a broken file must not recurse forever.
    private const int MaximumComponentDepth = 16;

    private static readonly Dictionary<string, float> s_millimetresPerUnit = new(StringComparer.OrdinalIgnoreCase)
    {
        ["micron"] = 0.001f,
        ["millimeter"] = 1f,
        ["centimeter"] = 10f,
        ["inch"] = 25.4f,
        ["foot"] = 304.8f,
        ["meter"] = 1000f,
    };

    public static IEnumerable<Triangle> Read(string path)
    {
        using var archive = new ZipArchive(LibraryFiles.OpenRead(path), ZipArchiveMode.Read);
        var package = new Package(archive);
        Model root = package.Load(RootModelPath);
        var toMillimetres = Matrix4x4.CreateScale(root.MillimetresPerUnit);
        foreach (Reference item in root.Build)
        {
            foreach (Triangle triangle in package.Expand(root, item, toMillimetres, depth: 0))
            {
                yield return triangle;
            }
        }
    }

    private sealed record Reference(int ObjectId, string? Path, Matrix4x4 Transform);

    private sealed class ModelObject
    {
        public List<Vector3> Vertices { get; } = [];

        public List<int> Indices { get; } = [];

        public List<Reference> Components { get; } = [];
    }

    private sealed class Model
    {
        public float MillimetresPerUnit { get; set; } = 1f;

        public Dictionary<int, ModelObject> Objects { get; } = [];

        public List<Reference> Build { get; } = [];
    }

    private sealed class Package(ZipArchive archive)
    {
        private readonly Dictionary<string, Model> _models = new(StringComparer.OrdinalIgnoreCase);

        public Model Load(string modelPath)
        {
            if (_models.TryGetValue(modelPath, out Model? model))
            {
                return model;
            }

            ZipArchiveEntry? entry = archive.Entries.FirstOrDefault(candidate =>
                ("/" + candidate.FullName).Equals(modelPath, StringComparison.OrdinalIgnoreCase));
            model = entry is null ? new Model() : Parse(entry);
            _models[modelPath] = model;
            return model;
        }

        /// <summary>The triangles of the referenced object, its components resolved, moved by <paramref name="parent"/>.</summary>
        public IEnumerable<Triangle> Expand(Model model, Reference reference, Matrix4x4 parent, int depth)
        {
            Model owner = reference.Path is null ? model : Load(reference.Path);
            if (depth > MaximumComponentDepth || !owner.Objects.TryGetValue(reference.ObjectId, out ModelObject? modelObject))
            {
                yield break;
            }

            // Row vectors, as in 3MF: the object's own transform first, then its parent's.
            Matrix4x4 transform = reference.Transform * parent;
            List<Vector3> vertices = modelObject.Vertices;
            List<int> indices = modelObject.Indices;
            for (int index = 0; index + 2 < indices.Count; index += 3)
            {
                yield return new Triangle(
                    Vector3.Transform(vertices[indices[index]], transform),
                    Vector3.Transform(vertices[indices[index + 1]], transform),
                    Vector3.Transform(vertices[indices[index + 2]], transform));
            }

            foreach (Reference component in modelObject.Components)
            {
                foreach (Triangle triangle in Expand(owner, component, transform, depth + 1))
                {
                    yield return triangle;
                }
            }
        }

        private static Model Parse(ZipArchiveEntry entry)
        {
            var model = new Model();
            ModelObject? current = null;
            using Stream stream = entry.Open();
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Prohibit });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                switch (reader.LocalName)
                {
                    case "model":
                        model.MillimetresPerUnit = s_millimetresPerUnit.GetValueOrDefault(reader.GetAttribute("unit") ?? "millimeter", 1f);
                        break;
                    case "object":
                        current = new ModelObject();
                        model.Objects[ReadInt(reader, "id")] = current;
                        break;
                    case "vertex":
                        current?.Vertices.Add(new Vector3(ReadFloat(reader, "x"), ReadFloat(reader, "y"), ReadFloat(reader, "z")));
                        break;
                    case "triangle":
                        AddTriangle(reader, current);
                        break;
                    case "component":
                        current?.Components.Add(ReadReference(reader));
                        break;
                    case "item":
                        model.Build.Add(ReadReference(reader));
                        break;
                    default:
                        break;
                }
            }

            return model;
        }

        /// <summary>Adds a triangle whose corners exist; a broken index drops only that triangle.</summary>
        private static void AddTriangle(XmlReader reader, ModelObject? modelObject)
        {
            if (modelObject is null)
            {
                return;
            }

            int[] corners = [ReadInt(reader, "v1"), ReadInt(reader, "v2"), ReadInt(reader, "v3")];
            if (corners.All(corner => corner >= 0 && corner < modelObject.Vertices.Count))
            {
                modelObject.Indices.AddRange(corners);
            }
        }

        private static Reference ReadReference(XmlReader reader)
        {
            return new Reference(ReadInt(reader, "objectid"), reader.GetAttribute("path", ProductionNamespace), ReadTransform(reader.GetAttribute("transform")));
        }

        /// <summary>"m00 m01 m02 m10 m11 m12 m20 m21 m22 m30 m31 m32": a 3×3 matrix and a translation, row by row.</summary>
        private static Matrix4x4 ReadTransform(string? text)
        {
            if (text is null)
            {
                return Matrix4x4.Identity;
            }

            string[] parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            float[] values = new float[12];
            for (int index = 0; index < values.Length; index++)
            {
                bool isNumber = index < parts.Length && float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out values[index]);
                if (!isNumber)
                {
                    return Matrix4x4.Identity;
                }
            }

            return new Matrix4x4(
                values[0], values[1], values[2], 0,
                values[3], values[4], values[5], 0,
                values[6], values[7], values[8], 0,
                values[9], values[10], values[11], 1);
        }

        private static float ReadFloat(XmlReader reader, string name)
        {
            bool isNumber = float.TryParse(reader.GetAttribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float value);
            return isNumber ? value : 0f;
        }

        private static int ReadInt(XmlReader reader, string name)
        {
            bool isNumber = int.TryParse(reader.GetAttribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value);
            return isNumber ? value : -1;
        }
    }
}

/// <summary>The picture a slicer stored in a 3MF, if any: the 3MF thumbnail or Bambu Studio's plate picture.</summary>
public static class ThreeMfThumbnail
{
    private static readonly string[] s_candidates = ["Metadata/thumbnail.png", "Metadata/plate_1.png", "Thumbnails/thumbnail.png"];

    public static byte[]? Read(string path)
    {
        using var archive = new ZipArchive(LibraryFiles.OpenRead(path), ZipArchiveMode.Read);
        foreach (string candidate in s_candidates)
        {
            ZipArchiveEntry? entry = archive.Entries.FirstOrDefault(entry => entry.FullName.Equals(candidate, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                continue;
            }

            using Stream stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        return null;
    }
}
