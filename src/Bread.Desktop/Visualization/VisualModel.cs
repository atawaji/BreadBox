namespace Bread.Desktop.Visualization;

using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Media3D;

/// <summary>
/// Visual states that can be applied to an interactive model part.
/// </summary>
public enum PartVisualState
{
    Normal,
    Hover,
    Mapped,
    Selected,
    Pressed,
}

/// <summary>
/// A single renderable mesh from a <see cref="VisualModel"/>, including its materials,
/// hierarchical transform and press/trigger animation hooks.
/// </summary>
public sealed class VisualModelPart
{
    private readonly Dictionary<PartVisualState, Material> _materials;
    private readonly TranslateTransform3D _travel = new();
    private readonly AxisAngleRotation3D _pressRotation = new(new Vector3D(1, 0, 0), 0);
    private bool _isVisible = true;

    internal VisualModelPart(ModelPartInfo info, ObjMesh mesh, Color baseColor, double specularStrength)
    {
        Info = info;
        IsLegend = false;
        VisualState = (PartVisualState)(-1);

        _materials = BuildMaterials(baseColor, specularStrength);

        var geometry = new MeshGeometry3D
        {
            Positions = new Point3DCollection(mesh.Positions),
            Normals = new Vector3DCollection(mesh.Normals),
            TriangleIndices = new Int32Collection(mesh.TriangleIndices),
        };
        geometry.Freeze();

        var initial = _materials[PartVisualState.Normal];
        Geometry = new GeometryModel3D(geometry, initial) { BackMaterial = initial };
        VisualState = PartVisualState.Normal;

        LocalStaticTransform = BuildLocalStaticTransform(info);
        DynamicTransform = new Transform3DGroup();
        DynamicTransform.Children.Add(_travel);
        if (info.TriggerMax > 0.0)
        {
            DynamicTransform.Children.Add(new RotateTransform3D(_pressRotation));
        }

        if (mesh.Bounds.IsEmpty)
        {
            MeshBounds = Rect3D.Empty;
        }
        else
        {
            MeshBounds = mesh.Bounds;
        }
    }

    /// <summary>Metadata from the model manifest.</summary>
    public ModelPartInfo Info { get; }

    /// <summary>The WPF model that is added to the scene.</summary>
    public GeometryModel3D Geometry { get; }

    /// <summary>Parent part, or <see langword="null"/> for top-level parts.</summary>
    public VisualModelPart? Parent { get; internal set; }

    /// <summary>Application-defined payload set by views (for example a control id or key).</summary>
    public object? Tag { get; set; }

    /// <summary>
    /// Legend geometry (such as keyboard glyph meshes) that follows its parent's motion and
    /// highlights but keeps its own neutral color so the legend stays legible.
    /// </summary>
    public bool IsLegend { get; internal set; }

    /// <summary>Current material state.</summary>
    public PartVisualState VisualState { get; private set; }

    /// <summary>
    /// Whether the part renders and can be picked. Hidden parts keep their state so they reappear
    /// correctly when the user unhides the control in the mouse layout correction UI.
    /// </summary>
    public bool IsVisible => _isVisible;

    internal List<VisualModelPart> Descendants { get; } = new();

    internal Transform3D LocalStaticTransform { get; }

    internal Transform3DGroup DynamicTransform { get; }

    internal Transform3DGroup? FullTransform { get; set; }

    internal Matrix3D WorldStaticMatrix { get; set; } = Matrix3D.Identity;

    internal Rect3D MeshBounds { get; }

    /// <summary>
    /// Climbs the parent chain until a part carrying a view-assigned <see cref="Tag"/> is
    /// found. This makes child meshes (legends, stick shafts, touch points) select the same
    /// control as their interactive ancestor.
    /// </summary>
    public VisualModelPart? ResolveTarget()
    {
        for (var part = this; part is not null; part = part.Parent)
        {
            if (part.Tag is not null)
            {
                return part;
            }
        }

        return null;
    }

    /// <summary>
    /// Applies a highlight state to this part and to untagged, non-legend descendants so that
    /// composite controls (stick ring plus shaft, touchpad plus touch points) highlight as one.
    /// </summary>
    public void SetState(PartVisualState state)
    {
        ApplyState(state);
        foreach (var descendant in Descendants)
        {
            if (descendant.Tag is null && !descendant.IsLegend)
            {
                descendant.ApplyState(state);
            }
        }
    }

    /// <summary>Applies a press amount in the range 0..1 (travel for buttons, rotation for triggers).</summary>
    public void SetPress(double amount)
    {
        amount = Math.Clamp(amount, 0.0, 1.0);
        _travel.OffsetX = Info.Travel.X * amount;
        _travel.OffsetY = Info.Travel.Y * amount;
        _travel.OffsetZ = Info.Travel.Z * amount;

        if (Info.TriggerMax > 0.0)
        {
            _pressRotation.Angle = -Info.TriggerMax * (180.0 / Math.PI) * amount;
        }
    }

    /// <summary>Shows or hides the part's geometry in the scene.</summary>
    public void SetVisible(bool visible)
    {
        if (_isVisible == visible)
        {
            return;
        }

        _isVisible = visible;
        ApplyMaterial();
    }

    private void ApplyState(PartVisualState state)
    {
        if (VisualState == state)
        {
            return;
        }

        VisualState = state;
        ApplyMaterial();
    }

    private void ApplyMaterial()
    {
        if (!_isVisible)
        {
            Geometry.Material = null;
            Geometry.BackMaterial = null;
            return;
        }

        var material = _materials[VisualState];
        Geometry.Material = material;
        Geometry.BackMaterial = material;
    }

    private static Transform3D BuildLocalStaticTransform(ModelPartInfo info)
    {
        var hasRotation = info.Rotation.X != 0.0 || info.Rotation.Y != 0.0 || info.Rotation.Z != 0.0;
        var hasPivot = info.PivotOffset.LengthSquared > 0.0;
        if (!hasRotation && !hasPivot)
        {
            var translation = new TranslateTransform3D(info.Position.X, info.Position.Y, info.Position.Z);
            translation.Freeze();
            return translation;
        }

        var group = new Transform3DGroup();
        if (hasPivot)
        {
            group.Children.Add(new TranslateTransform3D(-info.PivotOffset.X, -info.PivotOffset.Y, -info.PivotOffset.Z));
        }

        if (info.Rotation.X != 0.0)
        {
            group.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(1, 0, 0), info.Rotation.X)));
        }

        if (info.Rotation.Y != 0.0)
        {
            group.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), info.Rotation.Y)));
        }

        if (info.Rotation.Z != 0.0)
        {
            group.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), info.Rotation.Z)));
        }

        group.Children.Add(new TranslateTransform3D(
            info.PivotOffset.X + info.Position.X,
            info.PivotOffset.Y + info.Position.Y,
            info.PivotOffset.Z + info.Position.Z));
        group.Freeze();
        return group;
    }

    private static Dictionary<PartVisualState, Material> BuildMaterials(Color baseColor, double specularStrength)
    {
        var accent = Color.FromRgb(0x2E, 0x86, 0xFF);
        var press = Color.FromRgb(0xFF, 0x8A, 0x1F);
        var mapped = Color.FromRgb(0x2F, 0xC4, 0x86);
        var hover = Color.FromRgb(0xB8, 0xDC, 0xFF);

        return new Dictionary<PartVisualState, Material>
        {
            [PartVisualState.Normal] = CreateMaterial(baseColor, specularStrength),
            [PartVisualState.Hover] = CreateMaterial(Blend(baseColor, hover, 0.42), specularStrength),
            [PartVisualState.Mapped] = CreateMaterial(Blend(baseColor, mapped, 0.55), specularStrength),
            [PartVisualState.Selected] = CreateMaterial(Blend(accent, baseColor, 0.08), specularStrength),
            [PartVisualState.Pressed] = CreateMaterial(Blend(press, baseColor, 0.08), specularStrength),
        };
    }

    internal static Material CreateMaterial(Color color, double specularStrength)
    {
        var group = new MaterialGroup();
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        group.Children.Add(new DiffuseMaterial(brush));

        var specularByte = (byte)Math.Round(Math.Clamp(specularStrength, 0.0, 0.6) * 255.0);
        if (specularByte > 0)
        {
            var specularBrush = new SolidColorBrush(Color.FromRgb(specularByte, specularByte, specularByte));
            specularBrush.Freeze();
            group.Children.Add(new SpecularMaterial(specularBrush, 36.0));
        }

        group.Freeze();
        return group;
    }

    internal static Color Blend(Color from, Color to, double amount)
    {
        amount = Math.Clamp(amount, 0.0, 1.0);
        return Color.FromRgb(
            Lerp(from.R, to.R, amount),
            Lerp(from.G, to.G, amount),
            Lerp(from.B, to.B, amount));
    }

    internal static Color Scale(Color color, double factor)
    {
        factor = Math.Clamp(factor, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(color.R * factor),
            (byte)Math.Round(color.G * factor),
            (byte)Math.Round(color.B * factor));
    }

    private static byte Lerp(byte a, byte b, double t) =>
        (byte)Math.Round(a + ((b - a) * t));
}

/// <summary>
/// A complete 3D model built from a folder of OBJ meshes and its <c>info.json</c> manifest.
/// </summary>
public sealed class VisualModel
{
    private static readonly ConcurrentDictionary<string, Lazy<ModelAsset>> Cache = new(StringComparer.OrdinalIgnoreCase);

    private VisualModel(
        string directory,
        Model3DGroup root,
        IReadOnlyList<VisualModelPart> parts,
        Rect3D bounds)
    {
        DirectoryPath = directory;
        Root = root;
        Parts = parts;
        Bounds = bounds;

        if (bounds.IsEmpty)
        {
            Center = new Point3D(0, 0, 0);
            Radius = 1.0;
        }
        else
        {
            Center = new Point3D(
                bounds.X + (bounds.SizeX / 2.0),
                bounds.Y + (bounds.SizeY / 2.0),
                bounds.Z + (bounds.SizeZ / 2.0));
            Radius = Math.Max(0.25, new Vector3D(bounds.SizeX, bounds.SizeY, bounds.SizeZ).Length / 2.0);
        }
    }

    public string DirectoryPath { get; }

    public Model3DGroup Root { get; }

    public IReadOnlyList<VisualModelPart> Parts { get; }

    public Rect3D Bounds { get; }

    public Point3D Center { get; }

    public double Radius { get; }

    /// <summary>
    /// Loads (or returns the cached parsed asset for) the model in the given folder. The
    /// returned scene objects are fresh, so callers may freely assign tags and highlight states.
    /// </summary>
    public static VisualModel Load(string directory)
    {
        var fullPath = Path.GetFullPath(directory);
        var asset = Cache.GetOrAdd(fullPath, path => new Lazy<ModelAsset>(
            () => ModelAsset.Load(path),
            LazyThreadSafetyMode.ExecutionAndPublication)).Value;

        var parts = new List<VisualModelPart>();
        var partsByIndex = new Dictionary<int, VisualModelPart>();

        foreach (var partInfo in asset.Info.Parts)
        {
            if (!partInfo.Visible)
            {
                continue;
            }

            var mesh = partInfo.Index >= 0 && partInfo.Index < asset.Meshes.Length
                ? asset.Meshes[partInfo.Index]
                : null;
            if (mesh is null || mesh.TriangleCount == 0)
            {
                continue;
            }

            var baseColor = partInfo.Color;
            if (partInfo.FileName.Contains("base", StringComparison.OrdinalIgnoreCase) &&
                !partInfo.FileName.Contains("text", StringComparison.OrdinalIgnoreCase))
            {
                baseColor = VisualModelPart.Scale(baseColor, 0.58);
            }

            var specular = Math.Clamp(partInfo.Specular * 2.2, 0.08, 0.55);
            if (mesh.Positions.Length == 0)
            {
                continue;
            }

            var part = new VisualModelPart(partInfo, mesh, baseColor, partInfo.Specular > 0 ? specular : 0.08);
            parts.Add(part);
            partsByIndex[partInfo.Index] = part;
        }

        // Link parents (children can appear before their parent in the manifest).
        foreach (var part in parts)
        {
            if (part.Info.ParentIndex >= 0 && partsByIndex.TryGetValue(part.Info.ParentIndex, out var parent))
            {
                part.Parent = parent;
                if (parent.Info.InputBinding.StartsWith("keyboard:", StringComparison.OrdinalIgnoreCase) &&
                    part.Info.FileName.Contains("text", StringComparison.OrdinalIgnoreCase))
                {
                    part.IsLegend = true;
                }
            }
        }

        foreach (var part in parts)
        {
            var ancestor = part.Parent;
            var guard = 0;
            while (ancestor is not null && guard++ < 32)
            {
                ancestor.Descendants.Add(part);
                ancestor = ancestor.Parent;
            }
        }

        var root = new Model3DGroup();
        var visiting = new HashSet<VisualModelPart>();
        foreach (var part in parts)
        {
            root.Children.Add(part.Geometry);
            EnsureTransform(part, visiting);
        }

        var bounds = Rect3D.Empty;
        foreach (var part in parts)
        {
            if (part.MeshBounds.IsEmpty)
            {
                continue;
            }

            var transformed = TransformBounds(part.MeshBounds, part.WorldStaticMatrix);
            bounds = bounds.IsEmpty ? transformed : Rect3D.Union(bounds, transformed);
        }

        return new VisualModel(fullPath, root, parts, bounds);
    }

    private static Matrix3D EnsureTransform(VisualModelPart part, HashSet<VisualModelPart> visiting)
    {
        if (part.FullTransform is not null)
        {
            return part.WorldStaticMatrix;
        }

        if (!visiting.Add(part))
        {
            part.Parent = null;
            visiting.Remove(part);
        }

        var parentWorld = Matrix3D.Identity;
        if (part.Parent is not null)
        {
            parentWorld = EnsureTransform(part.Parent, visiting);
        }

        visiting.Remove(part);

        var full = new Transform3DGroup();
        if (part.Parent?.FullTransform is not null)
        {
            full.Children.Add(part.Parent.FullTransform);
        }

        full.Children.Add(part.LocalStaticTransform);
        full.Children.Add(part.DynamicTransform);
        part.FullTransform = full;
        part.Geometry.Transform = full;
        part.WorldStaticMatrix = Matrix3D.Multiply(parentWorld, part.LocalStaticTransform.Value);
        return part.WorldStaticMatrix;
    }

    private static Rect3D TransformBounds(Rect3D rect, Matrix3D matrix)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;

        var xs = new[] { rect.X, rect.X + rect.SizeX };
        var ys = new[] { rect.Y, rect.Y + rect.SizeY };
        var zs = new[] { rect.Z, rect.Z + rect.SizeZ };

        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                foreach (var z in zs)
                {
                    var transformed = matrix.Transform(new Point3D(x, y, z));
                    minX = Math.Min(minX, transformed.X);
                    minY = Math.Min(minY, transformed.Y);
                    minZ = Math.Min(minZ, transformed.Z);
                    maxX = Math.Max(maxX, transformed.X);
                    maxY = Math.Max(maxY, transformed.Y);
                    maxZ = Math.Max(maxZ, transformed.Z);
                }
            }
        }

        return new Rect3D(minX, minY, minZ, maxX - minX, maxY - minY, maxZ - minZ);
    }

    private sealed class ModelAsset
    {
        private ModelAsset(ModelInfo info, ObjMesh?[] meshes)
        {
            Info = info;
            Meshes = meshes;
        }

        public ModelInfo Info { get; }

        public ObjMesh?[] Meshes { get; }

        public static ModelAsset Load(string directory)
        {
            var info = ModelInfo.Load(Path.Combine(directory, "info.json"));
            var meshes = new ObjMesh?[info.Parts.Count];
            foreach (var part in info.Parts)
            {
                if (part.Index < 0 || part.Index >= meshes.Length || string.IsNullOrEmpty(part.FileName))
                {
                    continue;
                }

                var path = Path.Combine(directory, part.FileName);
                if (File.Exists(path))
                {
                    meshes[part.Index] = ObjLoader.Load(path);
                }
            }

            return new ModelAsset(info, meshes);
        }
    }
}
