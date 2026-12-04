using STS2SkinChanger.Core;

internal static class DiceBadgeGeometryTests
{
    private static readonly DiceBadgeGeometry.Point2 ScreenCenter = new(32f, 27.5f);
    private const float HalfHeight = 22.5f;

    internal static void Run()
    {
        VerifyVertexGroundedBodyDiagonal();
        VerifyFrontFaceCullingAndFullCoverage();
        VerifyAffineTransformExactness();
        VerifySpinStateMachine();
        VerifyTopRightStacking();
        VerifyDisplayVersionFormatting();
        Console.WriteLine("Dice badge geometry tests passed.");
    }

    private static void VerifyVertexGroundedBodyDiagonal()
    {
        var bottomVertex = new DiceBadgeGeometry.Vec3(-1f, -1f, -1f);
        var topVertex = new DiceBadgeGeometry.Vec3(1f, 1f, 1f);
        var sqrt3 = MathF.Sqrt(3f);

        // Basis must be right-handed orthonormal (det = +1).
        var ex = DiceBadgeGeometry.OrientVertexUp(new DiceBadgeGeometry.Vec3(1f, 0f, 0f));
        var ey = DiceBadgeGeometry.OrientVertexUp(new DiceBadgeGeometry.Vec3(0f, 1f, 0f));
        var ez = DiceBadgeGeometry.OrientVertexUp(new DiceBadgeGeometry.Vec3(0f, 0f, 1f));
        Require(Nearly(ex.Length, 1f) && Nearly(ey.Length, 1f) && Nearly(ez.Length, 1f),
            "立方体顶点立起旋转矩阵的基向量必须是单位长度。");
        Require(Nearly(DiceBadgeGeometry.Vec3.Dot(ex, ey), 0f) &&
                Nearly(DiceBadgeGeometry.Vec3.Dot(ey, ez), 0f) &&
                Nearly(DiceBadgeGeometry.Vec3.Dot(ez, ex), 0f),
            "旋转矩阵基向量必须两两正交。");
        var det = DiceBadgeGeometry.Vec3.Dot(DiceBadgeGeometry.Vec3.Cross(ex, ey), ez);
        Require(Nearly(det, 1f), $"旋转矩阵必须是右手正交矩阵（det=+1），实际={det:F4}。");

        // Across a full 360-degree spin, bottom and top vertices stay strictly pinned on the vertical axis.
        for (var step = 0; step < 72; step++)
        {
            var angle = step * (2f * MathF.PI / 72f);
            var bottom3D = DiceBadgeGeometry.TransformCubeVector(bottomVertex, angle);
            var top3D = DiceBadgeGeometry.TransformCubeVector(topVertex, angle);
            Require(Nearly(bottom3D.X, 0f) && Nearly(bottom3D.Z, 0f) && Nearly(bottom3D.Y, -sqrt3),
                $"底角必须在任意转角固定于竖直轴最下方（angle={angle:F2}）。");
            Require(Nearly(top3D.X, 0f) && Nearly(top3D.Z, 0f) && Nearly(top3D.Y, sqrt3),
                $"顶角必须在任意转角固定于竖直轴最上方（angle={angle:F2}）。");

            var bottom2D = DiceBadgeGeometry.ProjectPoint(bottomVertex, angle, HalfHeight, ScreenCenter);
            var top2D = DiceBadgeGeometry.ProjectPoint(topVertex, angle, HalfHeight, ScreenCenter);
            Require(Nearly(bottom2D.X, ScreenCenter.X) && Nearly(bottom2D.Y, ScreenCenter.Y + HalfHeight),
                $"底角投影必须稳稳落在河童碟子正上方（angle={angle:F2}）。");
            Require(Nearly(top2D.X, ScreenCenter.X) && Nearly(top2D.Y, ScreenCenter.Y - HalfHeight),
                $"顶角投影必须固定在竖直轴顶端（angle={angle:F2}）。");
        }
    }

    private static void VerifyFrontFaceCullingAndFullCoverage()
    {
        var maxNormalZ = new float[DiceBadgeGeometry.FaceCount];
        var visibleFrames = new int[DiceBadgeGeometry.FaceCount];
        Span<DiceBadgeGeometry.ProjectedFace> buffer = stackalloc DiceBadgeGeometry.ProjectedFace[DiceBadgeGeometry.FaceCount];

        const int samples = 360;
        for (var step = 0; step < samples; step++)
        {
            // Offset slightly off exact multiples of 60 deg to verify non-degenerate 3-face frames.
            var angle = (step + 0.37f) * (2f * MathF.PI / samples);
            var count = DiceBadgeGeometry.ProjectVisibleFaces(
                angle, HalfHeight, ScreenCenter, DiceBadgeGeometry.DefaultGlyphScale, buffer);
            Require(count is >= 2 and <= 3, $"正交立方体任意转角只应看到 2–3 个朝前面，实际={count}。");

            // Verify back-to-front ordering and no opposite faces simultaneously visible.
            for (var i = 1; i < count; i++)
            {
                Require(buffer[i - 1].NormalZ <= buffer[i].NormalZ + 1e-5f,
                    "可见面必须按 NormalZ 从后到前排序。");
            }

            for (var i = 0; i < DiceBadgeGeometry.FaceCount; i++)
            {
                var front = DiceBadgeGeometry.IsFaceFrontFacing(i, angle);
                var nz = DiceBadgeGeometry.TransformCubeVector(DiceBadgeGeometry.Faces[i].Normal, angle).Z;
                if (front)
                {
                    visibleFrames[i]++;
                    if (nz > maxNormalZ[i]) maxNormalZ[i] = nz;
                }
            }

            // Opposite face pairs (+Z/-Z = 0/1, -X/+X = 2/3, +Y/-Y = 4/5) can never both face front.
            Require(!(DiceBadgeGeometry.IsFaceFrontFacing(0, angle) && DiceBadgeGeometry.IsFaceFrontFacing(1, angle)),
                "相对面 (+Z/-Z) 不可能同时朝前。");
            Require(!(DiceBadgeGeometry.IsFaceFrontFacing(2, angle) && DiceBadgeGeometry.IsFaceFrontFacing(3, angle)),
                "相对面 (-X/+X) 不可能同时朝前。");
            Require(!(DiceBadgeGeometry.IsFaceFrontFacing(4, angle) && DiceBadgeGeometry.IsFaceFrontFacing(5, angle)),
                "相对面 (+Y/-Y) 不可能同时朝前。");
        }

        var expectedPeak = MathF.Sqrt(2f / 3f);
        for (var i = 0; i < DiceBadgeGeometry.FaceCount; i++)
        {
            Require(visibleFrames[i] >= 175 && visibleFrames[i] <= 185,
                $"六个面在整圈内应各朝前约半圈，面 {i} 仅朝前 {visibleFrames[i]}/{samples} 帧。");
            Require(Nearly(maxNormalZ[i], expectedPeak, 0.01f),
                $"六个面均应平等转到正前方（峰值 sqrt(2/3)≈0.8165），面 {i} 实际峰值={maxNormalZ[i]:F4}。");
        }
    }

    private static void VerifyAffineTransformExactness()
    {
        Span<DiceBadgeGeometry.ProjectedFace> buffer = stackalloc DiceBadgeGeometry.ProjectedFace[DiceBadgeGeometry.FaceCount];
        var testLocalPoints = new[]
        {
            new DiceBadgeGeometry.Point2(0f, 0f),
            new DiceBadgeGeometry.Point2(0.5f, -0.35f),
            new DiceBadgeGeometry.Point2(-0.42f, 0.48f),
            new DiceBadgeGeometry.Point2(0.6f, 0.2f)
        };

        for (var step = 0; step < 36; step++)
        {
            var angle = (step + 0.13f) * (2f * MathF.PI / 36f);
            var count = DiceBadgeGeometry.ProjectVisibleFaces(
                angle, HalfHeight, ScreenCenter, DiceBadgeGeometry.DefaultGlyphScale, buffer);

            for (var idx = 0; idx < count; idx++)
            {
                var pf = buffer[idx];
                var faceIndex = (int)pf.Face;
                var spec = DiceBadgeGeometry.Faces[faceIndex];
                var affine = DiceBadgeGeometry.ComputeFaceAffine(
                    faceIndex, angle, HalfHeight, ScreenCenter, DiceBadgeGeometry.DefaultGlyphScale);

                Require(affine.Determinant > 0f,
                    $"朝前面 {pf.Face} 的 2D 仿射矩阵行列式必须为正（无镜像翻转），实际={affine.Determinant:F4}。");
                Require(Nearly(affine.Ox, pf.Center.X) && Nearly(affine.Oy, pf.Center.Y),
                    "仿射矩阵原点必须等于该面的投影中心。");

                // Every local glyph point transformed by the 2D affine matrix must match direct 3D projection.
                foreach (var local in testLocalPoints)
                {
                    var fromAffine = affine.Transform(local);
                    var p3D = spec.Normal +
                              spec.GlyphRight * (local.X * DiceBadgeGeometry.DefaultGlyphScale) +
                              spec.GlyphDown * (local.Y * DiceBadgeGeometry.DefaultGlyphScale);
                    var from3D = DiceBadgeGeometry.ProjectPoint(p3D, angle, HalfHeight, ScreenCenter);
                    Require(Nearly(fromAffine.X, from3D.X, 1e-3f) && Nearly(fromAffine.Y, from3D.Y, 1e-3f),
                        $"面 {pf.Face} 的仿射映射必须与直接 3D 正交投影一致。");
                }

                // At peak front-facing, upright glyph +Y must point downward on screen (positive Yy).
                if (pf.NormalZ > 0.78f)
                {
                    Require(affine.Yy > 0f && affine.Xx > 0f,
                        $"面 {pf.Face} 转到正前方时图案必须正立且不倒置（Xx={affine.Xx:F2}, Yy={affine.Yy:F2}）。");
                }
            }
        }
    }

    private static void VerifySpinStateMachine()
    {
        var state = DiceBadgeGeometry.DiceSpinState.CreateDefault(0f);
        var period = DiceBadgeGeometry.SlowTurnPeriodSeconds;
        Require(period is >= 10f and <= 14f,
            "慢速自转周期应在 10–14 秒之间。");

        // Slow spin for 12 seconds covers 1 full turn.
        var turned = 0f;
        for (var i = 0; i < 360; i++)
        {
            turned += state.Step(1f / 30f);
        }
        Require(Nearly(turned, 2f * MathF.PI, 0.05f), $"12 秒慢转应接近一圈，实际={turned:F3} rad。");
        Require(!state.IsStopped, "未悬停时不应停止。");

        // Hover smoothly stops within ~0.5 seconds.
        state.SetHovered(true);
        for (var i = 0; i < 16; i++)
        {
            state.Step(1f / 30f);
        }
        Require(state.IsStopped, "悬停约 0.5 秒后骰子应平滑停下并进入休眠状态。");

        // Unhover resumes slow spin.
        state.SetHovered(false);
        for (var i = 0; i < 15; i++)
        {
            state.Step(1f / 30f);
        }
        Require(!state.IsStopped && Nearly(state.AngularVelocity, DiceBadgeGeometry.SlowAngularSpeed, 0.02f),
            "移开鼠标后应恢复慢速自转。");

        // Click fast-spins 1–2 turns (~1.5 turns) and settles back to slow spin.
        state.TriggerClickBurst();
        var burstTurned = 0f;
        var settled = false;
        for (var i = 0; i < 120; i++)
        {
            burstTurned += state.Step(1f / 30f);
            if (state.BurstRemainingRadians <= 0f)
            {
                settled = true;
                break;
            }
        }
        Require(settled, "点击快转应在有限时间内回到慢转。");
        var burstTurns = burstTurned / (2f * MathF.PI);
        Require(burstTurns is >= 1.0f and <= 2.0f, $"点击快转应在 1–2 圈之间，实际={burstTurns:F2} 圈。");
        Require(Nearly(state.AngularVelocity, DiceBadgeGeometry.SlowAngularSpeed, 0.02f),
            "快转结束后应平稳回到慢转速度。");
    }

    private static void VerifyTopRightStacking()
    {
        var patchNotes = new DiceBadgeGeometry.RectBox(1592f, 16f, 1656f, 80f);
        const float menuH = 1080f;

        // 0 other mods -> right below PatchNotesButton (80 + 8 = 88).
        var y0 = DiceBadgeGeometry.ComputeTopRightSlotTop(patchNotes, menuH, []);
        Require(Nearly(y0, 88f), $"无其它角标时应排在版本号按钮下方 8px（88），实际={y0}。");

        // RitsuLib only -> 152 + 8 = 160.
        var ritsu = new DiceBadgeGeometry.RectBox(1592f, 88f, 1656f, 152f);
        var y1 = DiceBadgeGeometry.ComputeTopRightSlotTop(patchNotes, menuH, [ritsu]);
        Require(Nearly(y1, 160f), $"存在 RitsuLib 时应排在其下方（160），实际={y1}。");

        // RitsuLib + figure_Saya portrait -> 219 + 8 = 227.
        var saya = new DiceBadgeGeometry.RectBox(1590f, 160f, 1658f, 219f);
        var y2 = DiceBadgeGeometry.ComputeTopRightSlotTop(patchNotes, menuH, [ritsu, saya]);
        Require(Nearly(y2, 227f), $"同时存在 RitsuLib 与 figure_Saya 时应排在最后一项下方（227），实际={y2}。");

        // Bottom-right ModdedWarning, RelicsNumbers, top-left ChangeProfileButton, and huge overlays must be ignored.
        var moddedWarning = new DiceBadgeGeometry.RectBox(1384f, 1047f, 1672f, 1070f);
        var relicsButton = new DiceBadgeGeometry.RectBox(1240f, 960f, 1480f, 1040f);
        var profileButton = new DiceBadgeGeometry.RectBox(18f, 16f, 190f, 80f);
        var fullScreenShell = new DiceBadgeGeometry.RectBox(0f, 0f, 1680f, 1080f);
        var yFiltered = DiceBadgeGeometry.ComputeTopRightSlotTop(
            patchNotes, menuH, [ritsu, moddedWarning, relicsButton, profileButton, fullScreenShell]);
        Require(Nearly(yFiltered, 160f),
            $"右下角提示、左上角按钮和全屏容器不得干扰右上角排队，预期=160，实际={yFiltered}。");
    }

    private static void VerifyDisplayVersionFormatting()
    {
        Require(DiceBadgeGeometry.FormatDisplayVersion("1.0.43.1") == "1.0.43.1", "内测号应保留四段显示。");
        Require(DiceBadgeGeometry.FormatDisplayVersion("1.0.43.0") == "1.0.43", "正式发布号（末段为 0）应精简为三段。");
        Require(DiceBadgeGeometry.FormatDisplayVersion("v1.0.43.1+abc123") == "1.0.43.1", "应去掉前导 v 和 +commit。");
    }

    private static bool Nearly(float a, float b, float eps = 1e-3f) => MathF.Abs(a - b) <= eps;

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
