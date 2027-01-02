namespace Bread.Desktop.Visualization;

/// <summary>Lightweight 3D vector used by the software model renderer.</summary>
public struct Vector3D
{
    public double X;
    public double Y;
    public double Z;

    public Vector3D(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public double LengthSquared => (X * X) + (Y * Y) + (Z * Z);

    public double Length => Math.Sqrt(LengthSquared);

    public void Normalize()
    {
        var length = Length;
        if (length <= 1e-12)
        {
            return;
        }

        X /= length;
        Y /= length;
        Z /= length;
    }

    public static Vector3D CrossProduct(Vector3D a, Vector3D b) =>
        new(
            (a.Y * b.Z) - (a.Z * b.Y),
            (a.Z * b.X) - (a.X * b.Z),
            (a.X * b.Y) - (a.Y * b.X));

    public static double DotProduct(Vector3D a, Vector3D b) =>
        (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static Vector3D operator -(Vector3D value) => new(-value.X, -value.Y, -value.Z);

    public static Vector3D operator *(Vector3D value, double scale) => new(value.X * scale, value.Y * scale, value.Z * scale);

    public static Vector3D operator *(double scale, Vector3D value) => value * scale;

    public static Vector3D operator /(Vector3D value, double scale) => new(value.X / scale, value.Y / scale, value.Z / scale);

    public static implicit operator Vector3D(Point3D point) => new(point.X, point.Y, point.Z);

    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}

/// <summary>Lightweight 3D point used by the software model renderer.</summary>
public struct Point3D
{
    public double X;
    public double Y;
    public double Z;

    public Point3D(double x, double y, double z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Point3D operator +(Point3D point, Vector3D offset) =>
        new(point.X + offset.X, point.Y + offset.Y, point.Z + offset.Z);

    public static Point3D operator -(Point3D point, Vector3D offset) =>
        new(point.X - offset.X, point.Y - offset.Y, point.Z - offset.Z);

    public static Vector3D operator -(Point3D left, Point3D right) =>
        new(left.X - right.X, left.Y - right.Y, left.Z - right.Z);

    public static implicit operator Point3D(Vector3D vector) => new(vector.X, vector.Y, vector.Z);

    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}

/// <summary>Axis-aligned 3D bounds.</summary>
public struct Rect3D
{
    public double X;
    public double Y;
    public double Z;
    public double SizeX;
    public double SizeY;
    public double SizeZ;
    private bool _empty;

    public Rect3D(double x, double y, double z, double sizeX, double sizeY, double sizeZ)
    {
        X = x;
        Y = y;
        Z = z;
        SizeX = sizeX;
        SizeY = sizeY;
        SizeZ = sizeZ;
        _empty = false;
    }

    public static Rect3D Empty => new() { _empty = true };

    public bool IsEmpty => _empty;

    public static Rect3D Union(Rect3D first, Rect3D second)
    {
        if (first.IsEmpty)
        {
            return second;
        }

        if (second.IsEmpty)
        {
            return first;
        }

        var minX = Math.Min(first.X, second.X);
        var minY = Math.Min(first.Y, second.Y);
        var minZ = Math.Min(first.Z, second.Z);
        var maxX = Math.Max(first.X + first.SizeX, second.X + second.SizeX);
        var maxY = Math.Max(first.Y + first.SizeY, second.Y + second.SizeY);
        var maxZ = Math.Max(first.Z + first.SizeZ, second.Z + second.SizeZ);
        return new Rect3D(minX, minY, minZ, maxX - minX, maxY - minY, maxZ - minZ);
    }
}

/// <summary>Affine 3x4 matrix using row-vector transform convention.</summary>
public readonly record struct Matrix3D(
    double M11, double M12, double M13,
    double M21, double M22, double M23,
    double M31, double M32, double M33,
    double OffsetX, double OffsetY, double OffsetZ)
{
    public static Matrix3D Identity => new(
        1, 0, 0,
        0, 1, 0,
        0, 0, 1,
        0, 0, 0);

    public Point3D Transform(Point3D point) => new(
        (point.X * M11) + (point.Y * M21) + (point.Z * M31) + OffsetX,
        (point.X * M12) + (point.Y * M22) + (point.Z * M32) + OffsetY,
        (point.X * M13) + (point.Y * M23) + (point.Z * M33) + OffsetZ);

    public Vector3D TransformNormal(Vector3D vector) => new(
        (vector.X * M11) + (vector.Y * M21) + (vector.Z * M31),
        (vector.X * M12) + (vector.Y * M22) + (vector.Z * M32),
        (vector.X * M13) + (vector.Y * M23) + (vector.Z * M33));

    public static Matrix3D Translation(double x, double y, double z) => new(
        1, 0, 0,
        0, 1, 0,
        0, 0, 1,
        x, y, z);

    public static Matrix3D RotationX(double degrees)
    {
        var radians = degrees * Math.PI / 180.0;
        var c = Math.Cos(radians);
        var s = Math.Sin(radians);
        return new Matrix3D(
            1, 0, 0,
            0, c, s,
            0, -s, c,
            0, 0, 0);
    }

    public static Matrix3D RotationY(double degrees)
    {
        var radians = degrees * Math.PI / 180.0;
        var c = Math.Cos(radians);
        var s = Math.Sin(radians);
        return new Matrix3D(
            c, 0, -s,
            0, 1, 0,
            s, 0, c,
            0, 0, 0);
    }

    public static Matrix3D RotationZ(double degrees)
    {
        var radians = degrees * Math.PI / 180.0;
        var c = Math.Cos(radians);
        var s = Math.Sin(radians);
        return new Matrix3D(
            c, s, 0,
            -s, c, 0,
            0, 0, 1,
            0, 0, 0);
    }

    /// <summary>Attempts to invert this affine transform.</summary>
    public bool TryInvert(out Matrix3D inverse)
    {
        var a = M11;
        var b = M12;
        var c = M13;
        var d = M21;
        var e = M22;
        var f = M23;
        var g = M31;
        var h = M32;
        var i = M33;

        var determinant =
            (a * ((e * i) - (f * h)))
            - (b * ((d * i) - (f * g)))
            + (c * ((d * h) - (e * g)));

        if (Math.Abs(determinant) < 1e-12)
        {
            inverse = Identity;
            return false;
        }

        var invDet = 1.0 / determinant;
        var i11 = ((e * i) - (f * h)) * invDet;
        var i12 = ((c * h) - (b * i)) * invDet;
        var i13 = ((b * f) - (c * e)) * invDet;
        var i21 = ((f * g) - (d * i)) * invDet;
        var i22 = ((a * i) - (c * g)) * invDet;
        var i23 = ((c * d) - (a * f)) * invDet;
        var i31 = ((d * h) - (e * g)) * invDet;
        var i32 = ((b * g) - (a * h)) * invDet;
        var i33 = ((a * e) - (b * d)) * invDet;

        var offsetX = -((OffsetX * i11) + (OffsetY * i21) + (OffsetZ * i31));
        var offsetY = -((OffsetX * i12) + (OffsetY * i22) + (OffsetZ * i32));
        var offsetZ = -((OffsetX * i13) + (OffsetY * i23) + (OffsetZ * i33));
        inverse = new Matrix3D(
            i11, i12, i13,
            i21, i22, i23,
            i31, i32, i33,
            offsetX, offsetY, offsetZ);
        return true;
    }

    /// <summary>Composes two matrices so a point is transformed by <paramref name="first"/> then <paramref name="second"/>.</summary>
    public static Matrix3D Multiply(Matrix3D first, Matrix3D second) => new(
        (first.M11 * second.M11) + (first.M12 * second.M21) + (first.M13 * second.M31),
        (first.M11 * second.M12) + (first.M12 * second.M22) + (first.M13 * second.M32),
        (first.M11 * second.M13) + (first.M12 * second.M23) + (first.M13 * second.M33),
        (first.M21 * second.M11) + (first.M22 * second.M21) + (first.M23 * second.M31),
        (first.M21 * second.M12) + (first.M22 * second.M22) + (first.M23 * second.M32),
        (first.M21 * second.M13) + (first.M22 * second.M23) + (first.M23 * second.M33),
        (first.M31 * second.M11) + (first.M32 * second.M21) + (first.M33 * second.M31),
        (first.M31 * second.M12) + (first.M32 * second.M22) + (first.M33 * second.M32),
        (first.M31 * second.M13) + (first.M32 * second.M23) + (first.M33 * second.M33),
        (first.OffsetX * second.M11) + (first.OffsetY * second.M21) + (first.OffsetZ * second.M31) + second.OffsetX,
        (first.OffsetX * second.M12) + (first.OffsetY * second.M22) + (first.OffsetZ * second.M32) + second.OffsetY,
        (first.OffsetX * second.M13) + (first.OffsetY * second.M23) + (first.OffsetZ * second.M33) + second.OffsetZ);
}

/// <summary>Transform wrapper exposed through <see cref="VisualModelPart.Geometry"/>.</summary>
public readonly record struct Transform3D(Matrix3D Value);
