// HC77FrontRampSurfaceLogic: the walking surface on the deployed front-ramp sections 2-3 (lane runtime-A1, R3). Pure (System only).
// Source [V design.json dc-1.7 functional.doors.front_ramp.leaves]: deployed surface (s, z) points (6.9335, 3.6) section 1 ->
// (3.3717, 2.4267) -> (-0.19, 1.2533) -> (-3.7517, 0.08); section 1 has the native collider, sections 2-3 none (native_collider
// false) -> the runtime adds a kinematic body + 2 box colliders (config doors.front_ramp.leaves_surface_sz = the last three
// points, width_m 4.0) while parked with the leaves down, and removes them before the leaves fold. Section 3 trims up to
// leaf3_trim_max_deg (5.0) about its hinge so the toe rests on the ground (toe_rule).
// Frame: root-local Unity = (x, z - Z_FRL, S_AC - s) [V R3-rt-interfaces (c) dismount rule; nose_visor.frame hinge (4.9, 8.5) ->
// hinge_unity (0, 3.6, 28.1042) with S_AC 33.0042, Z_FRL 4.9].
using System;

namespace HC77Runtime.Logic
{
    /// <summary>One box in the aircraft root frame: centre (x, y, z), size (x lateral, y thickness, z along the leaf), rotation
    /// about the root X axis (deg; Unity Euler X: positive tilts +Z down).</summary>
    public struct HC77SurfaceBox
    {
        public float Cx, Cy, Cz, Sx, Sy, Sz, PitchDeg;
    }

    public sealed class HC77FrontSurfaceSettings
    {
        public float SAc = 33.0042f, ZFrl = 4.9f, Width = 4f, Leaf3TrimMax = 5f;
        /// <summary>Collider slab thickness (m), top face on the walking line [I].</summary>
        public float Thickness = 0.1f;
        public float[][] PointsSz =
        {
            new[] { 3.3717f, 2.4267f }, new[] { -0.19f, 1.2533f }, new[] { -3.7517f, 0.08f },
        };

        public static HC77FrontSurfaceSettings From(HC77RuntimeConfig config)
        {
            var s = new HC77FrontSurfaceSettings();
            var raw = config?.Raw;
            if (raw == null) return s;
            s.SAc = HC77Json.Float(raw, "frame.S_AC", s.SAc);
            s.ZFrl = HC77Json.Float(raw, "frame.Z_FRL", s.ZFrl);
            s.Width = HC77Json.Float(raw, "doors.front_ramp.width_m", s.Width);
            s.Leaf3TrimMax = HC77Json.Float(raw, "doors.front_ramp.leaf3_trim_max_deg", s.Leaf3TrimMax);
            if (HC77Json.At(raw, "doors.front_ramp.leaves_surface_sz") is System.Collections.Generic.List<object> l && l.Count == 3)
            {
                var pts = new float[3][];
                for (int k = 0; k < 3; k++)
                {
                    if (!(l[k] is System.Collections.Generic.List<object> p) || p.Count != 2 || !(p[0] is double a) || !(p[1] is double b)) return s;
                    pts[k] = new[] { (float)a, (float)b };
                }
                s.PointsSz = pts;
            }
            return s;
        }
    }

    public static class HC77FrontRampSurfaceLogic
    {
        const double Deg = 180.0 / Math.PI;

        /// <summary>The surface exists only parked (Aircraft.IsLanded) with the sequencer Open and both leaves fully down; any close
        /// request leaves Open first, so the surface goes before a leaf moves.</summary>
        public static bool Wanted(bool parked, HC77FrontState state, float leaf2, float leaf3) =>
            parked && state == HC77FrontState.Open && leaf2 >= 1f && leaf3 >= 1f;

        public static float ClampTrim(HC77FrontSurfaceSettings s, float trimDeg) => Math.Max(-s.Leaf3TrimMax, Math.Min(s.Leaf3TrimMax, trimDeg));

        /// <summary>Unity root-local (y, z) of a design (s, z) point.</summary>
        public static void ToUnity(HC77FrontSurfaceSettings s, float sStation, float zHeight, out float y, out float z)
        {
            y = zHeight - s.ZFrl;
            z = s.SAc - sStation;
        }

        /// <summary>The two boxes (section 2, section 3). trimDeg rotates section 3 about its hinge (positive = toe down).</summary>
        public static HC77SurfaceBox[] Boxes(HC77FrontSurfaceSettings s, float trimDeg)
        {
            var p = s.PointsSz;
            ToUnity(s, p[0][0], p[0][1], out float y0, out float z0);
            ToUnity(s, p[1][0], p[1][1], out float y1, out float z1);
            ToUnity(s, p[2][0], p[2][1], out float y2, out float z2);
            // section 3 trim: rotate (z2, y2) about (z1, y1) by -trim in the (z, y) plane (toe down = y decreases)
            double t = -ClampTrim(s, trimDeg) / Deg;
            double dz = z2 - z1, dy = y2 - y1;
            double rz = dz * Math.Cos(t) - dy * Math.Sin(t), ry = dz * Math.Sin(t) + dy * Math.Cos(t);
            z2 = (float)(z1 + rz); y2 = (float)(y1 + ry);
            return new[] { Box(s, y0, z0, y1, z1), Box(s, y1, z1, y2, z2) };
        }

        static HC77SurfaceBox Box(HC77FrontSurfaceSettings s, float ya, float za, float yb, float zb)
        {
            double dz = zb - za, dy = yb - ya, len = Math.Sqrt(dz * dz + dy * dy);
            double uz = dz / len, uy = dy / len;
            // upward normal of the walking line in the (z, y) plane
            double nz = -uy, ny = uz;
            if (ny < 0) { nz = -nz; ny = -ny; }
            double half = s.Thickness * 0.5;
            return new HC77SurfaceBox
            {
                Cx = 0f,
                Cy = (float)((ya + yb) * 0.5 - ny * half),
                Cz = (float)((za + zb) * 0.5 - nz * half),
                Sx = s.Width,
                Sy = s.Thickness,
                Sz = (float)len,
                PitchDeg = (float)(-Math.Atan2(dy, dz) * Deg),
            };
        }
    }
}
