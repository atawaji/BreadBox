namespace Bread.Desktop.Visualization;

using System.Globalization;
using System.IO;
using System.Windows.Media.Media3D;

/// <summary>
/// A triangulated, flat/shared-normal mesh parsed from a Wavefront OBJ file.
/// </summary>
public sealed class ObjMesh
{
    public ObjMesh(Point3D[] positions, Vector3D[] normals, int[] triangleIndices)
    {
        Positions = positions;
        Normals = normals;
        TriangleIndices = triangleIndices;

        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var position in positions)
        {
            minX = Math.Min(minX, position.X);
            minY = Math.Min(minY, position.Y);
            minZ = Math.Min(minZ, position.Z);
            maxX = Math.Max(maxX, position.X);
            maxY = Math.Max(maxY, position.Y);
            maxZ = Math.Max(maxZ, position.Z);
        }

        if (positions.Length == 0)
        {
            Bounds = Rect3D.Empty;
        }
        else
        {
            Bounds = new Rect3D(minX, minY, minZ, maxX - minX, maxY - minY, maxZ - minZ);
        }
    }

    public Point3D[] Positions { get; }

    public Vector3D[] Normals { get; }

    public int[] TriangleIndices { get; }

    public Rect3D Bounds { get; }

    public int TriangleCount => TriangleIndices.Length / 3;
}

/// <summary>
/// Minimal Wavefront OBJ reader tailored to the reference controller/keyboard models:
/// vertices and faces (quads are triangulated), with smooth vertex normals derived from the
/// face winding and outward orientation corrected via signed volume.
/// </summary>
public static class ObjLoader
{
    public static ObjMesh Load(string path)
    {
        using var reader = new StreamReader(path);
        return Parse(reader);
    }

    public static ObjMesh Parse(TextReader reader)
    {
        var positions = new List<Point3D>();
        var rawTriangles = new List<(int A, int B, int C)>();

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var span = line.AsSpan().Trim();
            if (span.Length < 2)
            {
                continue;
            }

            if (span[0] == 'v' && (span.Length == 1 || char.IsWhiteSpace(span[1])))
            {
                if (TryParseVertex(span[1..], out var vertex))
                {
                    positions.Add(vertex);
                }
            }
            else if (span[0] == 'f' && (span.Length == 1 || char.IsWhiteSpace(span[1])))
            {
                ParseFace(span[1..], positions.Count, rawTriangles);
            }
        }

        if (positions.Count == 0 || rawTriangles.Count == 0)
        {
            return new ObjMesh(Array.Empty<Point3D>(), Array.Empty<Vector3D>(), Array.Empty<int>());
        }

        // Accumulate face normals onto shared vertices, dropping degenerate triangles.
        var normals = new Vector3D[positions.Count];
        var triangles = new List<(int A, int B, int C)>(rawTriangles.Count);
        double signedVolume6 = 0.0;

        foreach (var (a, b, c) in rawTriangles)
        {
            if (a == b || b == c || a == c)
            {
                continue;
            }

            var p0 = positions[a];
            var p1 = positions[b];
            var p2 = positions[c];
            var normal = Vector3D.CrossProduct(p1 - p0, p2 - p0);
            if (normal.LengthSquared < 1e-20)
            {
                continue;
            }

            normals[a] += normal;
            normals[b] += normal;
            normals[c] += normal;
            signedVolume6 += Vector3D.DotProduct((Vector3D)p0, Vector3D.CrossProduct((Vector3D)p1, (Vector3D)p2));
            triangles.Add((a, b, c));
        }

        if (triangles.Count == 0)
        {
            return new ObjMesh(Array.Empty<Point3D>(), Array.Empty<Vector3D>(), Array.Empty<int>());
        }

        var flip = signedVolume6 < 0.0;
        var indices = new int[triangles.Count * 3];
        for (var i = 0; i < triangles.Count; i++)
        {
            var (a, b, c) = triangles[i];
            indices[i * 3] = a;
            indices[i * 3 + 1] = flip ? c : b;
            indices[i * 3 + 2] = flip ? b : c;
        }

        for (var i = 0; i < normals.Length; i++)
        {
            var normal = normals[i];
            if (normal.LengthSquared < 1e-20)
            {
                normals[i] = new Vector3D(0, 1, 0);
            }
            else
            {
                normal.Normalize();
                normals[i] = flip ? -normal : normal;
            }
        }

        return new ObjMesh(positions.ToArray(), normals, indices);
    }

    private static bool TryParseVertex(ReadOnlySpan<char> text, out Point3D vertex)
    {
        vertex = default;
        double x = 0, y = 0, z = 0;
        var ordinal = 0;
        foreach (var (start, length) in SplitWhitespace(text))
        {
            if (ordinal >= 3)
            {
                break;
            }

            if (!double.TryParse(text.Slice(start, length), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            switch (ordinal)
            {
                case 0: x = value; break;
                case 1: y = value; break;
                default: z = value; break;
            }

            ordinal++;
        }

        if (ordinal < 3)
        {
            return false;
        }

        vertex = new Point3D(x, y, z);
        return true;
    }

    private static void ParseFace(ReadOnlySpan<char> text, int vertexCount, List<(int A, int B, int C)> triangles)
    {
        Span<int> faceIndices = stackalloc int[8];
        var count = 0;
        foreach (var (start, length) in SplitWhitespace(text))
        {
            if (count >= faceIndices.Length)
            {
                break;
            }

            var token = text.Slice(start, length);
            var slash = token.IndexOf('/');
            if (slash >= 0)
            {
                token = token[..slash];
            }

            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawIndex) || rawIndex == 0)
            {
                return;
            }

            var index = rawIndex > 0 ? rawIndex - 1 : vertexCount + rawIndex;
            if (index < 0 || index >= vertexCount)
            {
                return;
            }

            faceIndices[count++] = index;
        }

        if (count < 3)
        {
            return;
        }

        // Fan triangulation handles triangles and convex quads/polygons used by the models.
        for (var i = 1; i < count - 1; i++)
        {
            triangles.Add((faceIndices[0], faceIndices[i], faceIndices[i + 1]));
        }
    }

    private static List<(int Start, int Length)> SplitWhitespace(ReadOnlySpan<char> text)
    {
        var ranges = new List<(int, int)>();
        var index = 0;
        while (index < text.Length)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            var start = index;
            while (index < text.Length && !char.IsWhiteSpace(text[index]))
            {
                index++;
            }

            if (index > start)
            {
                ranges.Add((start, index - start));
            }
        }

        return ranges;
    }
}
