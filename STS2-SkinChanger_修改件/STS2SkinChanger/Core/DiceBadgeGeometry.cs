namespace STS2SkinChanger.Core;

/// <summary>
/// Pure orthographic 3D projection, face-culling, 2D affine mapping, spin physics, and
/// top-right stacking math for the main-menu die badge. Engine-free so LogicTests can
/// verify every geometric and timing invariant offline.
/// </summary>
internal static class DiceBadgeGeometry
{
    internal enum DiceFaceId
    {
        Cloud = 0,            // 云 (+Z)
        Cat = 1,              // 白猫 (-Z)
        SixPetalKnot = 2,     // GPT (-X)
        Starburst = 3,        // Claude (+X)
        FourPointSparkle = 4, // Gemini (+Y)
        Whale = 5             // DeepSeek (-Y)
    }

    internal readonly record struct Vec3(float X, float Y, float Z)
    {
        public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static Vec3 Cross(Vec3 a, Vec3 b) => new(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        public float Length => MathF.Sqrt(X * X + Y * Y + Z * Z);

        public Vec3 Normalized()
        {
            var len = Length;
            return len > 1e-6f ? new Vec3(X / len, Y / len, Z / len) : default;
        }
    }

    internal readonly record struct Point2(float X, float Y);

    /// <summary>
    /// 2D affine matrix matching Godot's Transform2D(X, Y, Origin):
    /// Transform(p) = (Xx * p.X + Yx * p.Y + Ox, Xy * p.X + Yy * p.Y + Oy).
    /// </summary>
    internal readonly record struct Affine2D(
        float Xx, float Xy,
        float Yx, float Yy,
        float Ox, float Oy)
    {
        public Point2 Transform(Point2 p) => new(
            Xx * p.X + Yx * p.Y + Ox,
            Xy * p.X + Yy * p.Y + Oy);

        public float Determinant => Xx * Yy - Xy * Yx;
    }

    internal readonly record struct RectBox(float Left, float Top, float Right, float Bottom)
    {
        public float Width => Right - Left;
        public float Height => Bottom - Top;
    }

    internal struct ProjectedFace
    {
        public DiceFaceId Face;
        public Point2 Corner0;
        public Point2 Corner1;
        public Point2 Corner2;
        public Point2 Corner3;
        public Point2 Center;
        public Affine2D GlyphTransform;
        public float NormalZ;
        public float NormalY;
        public float GlyphOpacity;
    }

    internal readonly record struct FaceSpec(
        DiceFaceId Id,
        Vec3 Normal,
        Vec3 GlyphRight,
        Vec3 GlyphDown,
        Vec3 Corner0,
        Vec3 Corner1,
        Vec3 Corner2,
        Vec3 Corner3);

    internal const int FaceCount = 6;
    internal const float FrontFaceEpsilon = 1e-4f;
    internal const float DefaultGlyphScale = 0.88f;
    internal const float SlowTurnPeriodSeconds = 12f;
    internal const float SlowAngularSpeed = (2f * MathF.PI) / SlowTurnPeriodSeconds;
    internal const float HoverStopDurationSeconds = 0.5f;
    internal const float ResumeDurationSeconds = 0.35f;
    internal const float ClickBurstTurns = 1.5f;
    internal const float ClickBurstRadians = ClickBurstTurns * 2f * MathF.PI;
    internal const float ClickBurstPeakSpeed = 16.5f;

    private static readonly float InvSqrt2 = 1f / MathF.Sqrt(2f);
    private static readonly float InvSqrt3 = 1f / MathF.Sqrt(3f);
    private static readonly float InvSqrt6 = 1f / MathF.Sqrt(6f);

    // Right-handed orthonormal basis that stands the unit cube on vertex (-1,-1,-1)
    // with body diagonal (-1,-1,-1) -> (+1,+1,+1) aligned strictly to world +Y (up):
    //   X_right  = ( 1, -1,  0) / sqrt(2)
    //   Y_up     = ( 1,  1,  1) / sqrt(3)
    //   Z_viewer = (-1, -1,  2) / sqrt(6)
    // Check: X_right x Y_up = (-1, -1, 2) / sqrt(6) = Z_viewer (det = +1).
    private static readonly Vec3 BasisRight = new(InvSqrt2, -InvSqrt2, 0f);
    private static readonly Vec3 BasisUp = new(InvSqrt3, InvSqrt3, InvSqrt3);
    private static readonly Vec3 BasisViewer = new(-InvSqrt6, -InvSqrt6, 2f * InvSqrt6);

    internal static readonly FaceSpec[] Faces =
    [
        BuildFace(DiceFaceId.Cloud,            new Vec3( 0f,  0f,  1f)), // upper +Z
        BuildFace(DiceFaceId.Cat,              new Vec3( 0f,  0f, -1f)), // lower -Z
        BuildFace(DiceFaceId.SixPetalKnot,     new Vec3(-1f,  0f,  0f)), // lower -X
        BuildFace(DiceFaceId.Starburst,        new Vec3( 1f,  0f,  0f)), // upper +X
        BuildFace(DiceFaceId.FourPointSparkle, new Vec3( 0f,  1f,  0f)), // upper +Y
        BuildFace(DiceFaceId.Whale,            new Vec3( 0f, -1f,  0f)), // lower -Y
    ];

    private static FaceSpec BuildFace(DiceFaceId id, Vec3 normal)
    {
        // Project world up (1,1,1)/sqrt(3) onto the face plane so every glyph stands
        // upright when its face turns toward the viewer instead of tilting 45 degrees.
        var upOnPlane = (BasisUp - normal * Vec3.Dot(BasisUp, normal)).Normalized();
        var glyphDown = upOnPlane * -1f;
        var glyphRight = Vec3.Cross(upOnPlane, normal).Normalized();

        // Build the four cube-face vertices in counter-clockwise order when viewed from outside.
        Vec3 edgeA, edgeB;
        if (MathF.Abs(normal.X) > 0.5f)
        {
            edgeA = new Vec3(0f, 1f, 0f);
            edgeB = new Vec3(0f, 0f, normal.X > 0f ? 1f : -1f);
        }
        else if (MathF.Abs(normal.Y) > 0.5f)
        {
            edgeA = new Vec3(0f, 0f, 1f);
            edgeB = new Vec3(normal.Y > 0f ? 1f : -1f, 0f, 0f);
        }
        else
        {
            edgeA = new Vec3(1f, 0f, 0f);
            edgeB = new Vec3(0f, normal.Z > 0f ? 1f : -1f, 0f);
        }

        // Ensure (edgeA x edgeB) points along +normal.
        if (Vec3.Dot(Vec3.Cross(edgeA, edgeB), normal) < 0f)
        {
            (edgeA, edgeB) = (edgeB, edgeA);
        }

        return new FaceSpec(
            id,
            normal,
            glyphRight,
            glyphDown,
            normal - edgeA - edgeB,
            normal + edgeA - edgeB,
            normal + edgeA + edgeB,
            normal - edgeA + edgeB);
    }

    /// <summary>Transforms a cube-space point/vector into vertex-up camera space at angle 0.</summary>
    internal static Vec3 OrientVertexUp(Vec3 cube) => new(
        Vec3.Dot(cube, BasisRight),
        Vec3.Dot(cube, BasisUp),
        Vec3.Dot(cube, BasisViewer));

    /// <summary>Spins an oriented point/vector around the vertical +Y axis.</summary>
    internal static Vec3 RotateAroundVertical(Vec3 oriented, float angleRadians)
    {
        var cos = MathF.Cos(angleRadians);
        var sin = MathF.Sin(angleRadians);
        return new Vec3(
            oriented.X * cos + oriented.Z * sin,
            oriented.Y,
            -oriented.X * sin + oriented.Z * cos);
    }

    internal static Vec3 TransformCubeVector(Vec3 cube, float angleRadians) =>
        RotateAroundVertical(OrientVertexUp(cube), angleRadians);

    /// <summary>Orthographic projection to Godot 2D screen coordinates (+X right, +Y down).</summary>
    internal static Point2 ProjectPoint(
        Vec3 cubePoint,
        float angleRadians,
        float cubeHalfHeight,
        Point2 screenCenter)
    {
        var v = TransformCubeVector(cubePoint, angleRadians);
        var scale = cubeHalfHeight * InvSqrt3;
        return new Point2(
            screenCenter.X + v.X * scale,
            screenCenter.Y - v.Y * scale);
    }

    internal static Point2 ProjectVector(
        Vec3 cubeVector,
        float angleRadians,
        float cubeHalfHeight)
    {
        var v = TransformCubeVector(cubeVector, angleRadians);
        var scale = cubeHalfHeight * InvSqrt3;
        return new Point2(v.X * scale, -v.Y * scale);
    }

    internal static bool IsFaceFrontFacing(int faceIndex, float angleRadians) =>
        TransformCubeVector(Faces[faceIndex].Normal, angleRadians).Z > FrontFaceEpsilon;

    internal static Affine2D ComputeFaceAffine(
        int faceIndex,
        float angleRadians,
        float cubeHalfHeight,
        Point2 screenCenter,
        float glyphScale = DefaultGlyphScale)
    {
        var face = Faces[faceIndex];
        var origin = ProjectPoint(face.Normal, angleRadians, cubeHalfHeight, screenCenter);
        var axisX = ProjectVector(face.GlyphRight * glyphScale, angleRadians, cubeHalfHeight);
        var axisY = ProjectVector(face.GlyphDown * glyphScale, angleRadians, cubeHalfHeight);
        return new Affine2D(axisX.X, axisX.Y, axisY.X, axisY.Y, origin.X, origin.Y);
    }

    /// <summary>
    /// Projects all front-facing cube faces into <paramref name="destination"/> (length >= 6),
    /// sorted back-to-front by NormalZ. Zero heap allocations.
    /// </summary>
    internal static int ProjectVisibleFaces(
        float angleRadians,
        float cubeHalfHeight,
        Point2 screenCenter,
        float glyphScale,
        Span<ProjectedFace> destination)
    {
        var count = 0;
        var scale = cubeHalfHeight * InvSqrt3;
        var cos = MathF.Cos(angleRadians);
        var sin = MathF.Sin(angleRadians);

        for (var i = 0; i < Faces.Length; i++)
        {
            var face = Faces[i];
            var orientedNormal = OrientVertexUp(face.Normal);
            var nz = -orientedNormal.X * sin + orientedNormal.Z * cos;
            if (nz <= FrontFaceEpsilon)
            {
                continue;
            }

            var nx = orientedNormal.X * cos + orientedNormal.Z * sin;
            var ny = orientedNormal.Y;
            var center = new Point2(screenCenter.X + nx * scale, screenCenter.Y - ny * scale);

            var axisX = ProjectVectorWithTrig(face.GlyphRight * glyphScale, cos, sin, scale);
            var axisY = ProjectVectorWithTrig(face.GlyphDown * glyphScale, cos, sin, scale);

            destination[count++] = new ProjectedFace
            {
                Face = face.Id,
                Corner0 = ProjectPointWithTrig(face.Corner0, cos, sin, scale, screenCenter),
                Corner1 = ProjectPointWithTrig(face.Corner1, cos, sin, scale, screenCenter),
                Corner2 = ProjectPointWithTrig(face.Corner2, cos, sin, scale, screenCenter),
                Corner3 = ProjectPointWithTrig(face.Corner3, cos, sin, scale, screenCenter),
                Center = center,
                GlyphTransform = new Affine2D(axisX.X, axisX.Y, axisY.X, axisY.Y, center.X, center.Y),
                NormalZ = nz,
                NormalY = ny,
                GlyphOpacity = SmoothStep(0.08f, 0.34f, nz)
            };
        }

        // Insertion sort (at most 3 elements) back-to-front by NormalZ.
        for (var i = 1; i < count; i++)
        {
            var current = destination[i];
            var j = i - 1;
            while (j >= 0 && destination[j].NormalZ > current.NormalZ)
            {
                destination[j + 1] = destination[j];
                j--;
            }
            destination[j + 1] = current;
        }

        return count;
    }

    private static Point2 ProjectPointWithTrig(
        Vec3 cube, float cos, float sin, float scale, Point2 center)
    {
        var o = OrientVertexUp(cube);
        var x = o.X * cos + o.Z * sin;
        return new Point2(center.X + x * scale, center.Y - o.Y * scale);
    }

    private static Point2 ProjectVectorWithTrig(Vec3 cube, float cos, float sin, float scale)
    {
        var o = OrientVertexUp(cube);
        var x = o.X * cos + o.Z * sin;
        return new Point2(x * scale, -o.Y * scale);
    }

    internal static float SmoothStep(float edge0, float edge1, float value)
    {
        if (edge1 <= edge0) return value >= edge1 ? 1f : 0f;
        var t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Computes the vertical Y offset for our top-right badge below PatchNotesButton and all
    /// visible compact controls occupying the upper-right icon column (e.g. RitsuLib, figure_Saya,
    /// or any future corner badge mods). Ignores bottom-right labels and top-left buttons.
    /// </summary>
    internal static float ComputeTopRightSlotTop(
        RectBox patchNotesRect,
        float menuHeight,
        IReadOnlyList<RectBox> otherVisibleControls,
        float gap = 8f)
    {
        var bottom = patchNotesRect.Bottom;
        var columnLeft = patchNotesRect.Left - 16f;
        var columnRight = patchNotesRect.Right + 24f;
        var topRegionLimit = menuHeight > 0f ? menuHeight * 0.65f : float.PositiveInfinity;

        for (var i = 0; i < otherVisibleControls.Count; i++)
        {
            var box = otherVisibleControls[i];
            if (box.Width <= 4f || box.Height <= 4f || box.Width > 420f || box.Height > 220f)
            {
                continue;
            }

            if (box.Right <= columnLeft || box.Left >= columnRight)
            {
                continue;
            }

            if (box.Top < -8f || box.Bottom > topRegionLimit)
            {
                continue;
            }

            if (box.Bottom > bottom)
            {
                bottom = box.Bottom;
            }
        }

        return bottom + gap;
    }

    /// <summary>
    /// Formats Entry.InternalTestVersion for display on the main-menu corner badge:
    /// strips "+commit" metadata, and collapses a trailing ".0" fourth segment so public releases
    /// show "1.0.43" while internal test builds show "1.0.43.1".
    /// </summary>
    internal static string FormatDisplayVersion(string? rawVersion)
    {
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return "0.0.0";
        }

        var trimmed = rawVersion.Trim();
        var plus = trimmed.IndexOf('+');
        if (plus >= 0)
        {
            trimmed = trimmed[..plus];
        }

        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        var parts = trimmed.Split('.');
        if (parts.Length == 4 && parts[3] == "0")
        {
            return $"{parts[0]}.{parts[1]}.{parts[2]}";
        }

        return trimmed;
    }

    /// <summary>
    /// Zero-allocation value-type spin controller:
    /// - Idle: slow steady spin (~12 s/rev).
    /// - Hover: smoothly decelerates to 0 within ~0.5 s and reports IsStopped = true.
    /// - Unhover: smoothly accelerates back to slow spin.
    /// - Click: fast-spins ~1.5 turns then settles smoothly back to slow spin (or hover stop).
    /// </summary>
    internal struct DiceSpinState
    {
        public float Angle;
        public float AngularVelocity;
        public bool IsHovered;
        public float BurstRemainingRadians;

        public static DiceSpinState CreateDefault(float initialAngle = 0.25f) => new()
        {
            Angle = initialAngle,
            AngularVelocity = SlowAngularSpeed,
            IsHovered = false,
            BurstRemainingRadians = 0f
        };

        public readonly bool IsStopped =>
            IsHovered && BurstRemainingRadians <= 0f && AngularVelocity <= 1e-4f;

        public void SetHovered(bool hovered) => IsHovered = hovered;

        public void TriggerClickBurst()
        {
            BurstRemainingRadians = ClickBurstRadians;
            if (AngularVelocity < ClickBurstPeakSpeed)
            {
                AngularVelocity = ClickBurstPeakSpeed;
            }
        }

        public float Step(float dt)
        {
            if (dt <= 0f || !float.IsFinite(dt))
            {
                return 0f;
            }

            if (dt > 0.1f)
            {
                dt = 0.1f;
            }

            float deltaAngle;
            if (BurstRemainingRadians > 0f)
            {
                // Smooth proportional deceleration curve over the remaining burst angle:
                // stays energetic at the start and eases seamlessly into SlowAngularSpeed.
                var progress = Math.Clamp(BurstRemainingRadians / ClickBurstRadians, 0f, 1f);
                var targetBurstSpeed = SlowAngularSpeed +
                                       (ClickBurstPeakSpeed - SlowAngularSpeed) * MathF.Sqrt(progress);
                AngularVelocity = targetBurstSpeed;
                deltaAngle = AngularVelocity * dt;
                if (deltaAngle >= BurstRemainingRadians)
                {
                    deltaAngle = BurstRemainingRadians;
                    BurstRemainingRadians = 0f;
                    AngularVelocity = SlowAngularSpeed;
                }
                else
                {
                    BurstRemainingRadians -= deltaAngle;
                }
            }
            else if (IsHovered)
            {
                var decel = SlowAngularSpeed / HoverStopDurationSeconds;
                var prev = AngularVelocity;
                AngularVelocity = MathF.Max(0f, AngularVelocity - decel * dt);
                deltaAngle = 0.5f * (prev + AngularVelocity) * dt;
            }
            else
            {
                var accel = SlowAngularSpeed / ResumeDurationSeconds;
                var prev = AngularVelocity;
                AngularVelocity = AngularVelocity < SlowAngularSpeed
                    ? MathF.Min(SlowAngularSpeed, AngularVelocity + accel * dt)
                    : MathF.Max(SlowAngularSpeed, AngularVelocity - accel * dt);
                deltaAngle = 0.5f * (prev + AngularVelocity) * dt;
            }

            Angle += deltaAngle;
            if (Angle >= 2f * MathF.PI || Angle < 0f)
            {
                Angle %= 2f * MathF.PI;
                if (Angle < 0f) Angle += 2f * MathF.PI;
            }

            return deltaAngle;
        }
    }
}
