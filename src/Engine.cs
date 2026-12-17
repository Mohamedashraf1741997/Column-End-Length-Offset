using System;
using System.Collections.Generic;
using System.Linq;

namespace EzFlowEtabs
{
    // Pure geometry and rules: no ETABS calls here. All lengths in mm.

    internal struct P3
    {
        public double X, Y, Z;
        public P3(double x, double y, double z) { X = x; Y = y; Z = z; }
    }

    internal class BeamGeo
    {
        public string Name, Section;
        public P3 A, B;
        public double Depth;        // 0 = unknown (e.g. non-prismatic)
        public bool Raised;         // upstand or vertically offset: the depth below the joint is not the full depth
    }

    internal class SlabGeo
    {
        public string Name, Property;
        public P3[] Pts;
        public double Thickness;    // 0 = unknown
        public bool Opening;
    }

    internal class ColumnGeo
    {
        public string Name, Label, Story, Section;
        public P3 Bottom, Top;
        public bool TopIsJ = true;
        public double Axis2X = 1, Axis2Y;   // plan direction of local axis 2: a beam along it bends the column about its major axis
        public double Height => Math.Abs(Top.Z - Bottom.Z);
    }

    internal enum ConnectionCase { Review = 0, SlabBoth = 1, BeamAndSlab = 2, DifferentBeams = 3, EqualBeams = 4 }

    internal class ColumnResult
    {
        public ColumnGeo Column;
        public ConnectionCase Case;
        public double MajorBeam, MinorBeam, Slab;
        public bool Auto;                   // Automatic from Connectivity
        public double TopOffset, RigidZone;
        public double? KMajor, KMinor;      // null = program determined
        public bool NeedsReview;
        public bool CanApply = true;
        public List<string> Notes = new List<string>();
    }

    internal static class Engine
    {
        public const double Tol = 10;           // mm: joint matching
        public const double EqualDepthTol = 1;  // mm
        public const double DummyDepth = 100;   // mm: thinner beams only carry line loads (dummy sections)
        public const double SkewLimit = 30;     // degrees from the nearest column axis

        public static ColumnResult Solve(ColumnGeo c, IEnumerable<BeamGeo> beams, IEnumerable<SlabGeo> slabs, double slabRigidZone)
        {
            var r = new ColumnResult { Column = c };
            double h = c.Height;
            var major = new List<double>(); var minor = new List<double>(); var slabDepths = new List<double>();
            bool unknown = false, between = false;

            foreach (var b in beams)
            {
                double dx = b.B.X - b.A.X, dy = b.B.Y - b.A.Y, len2 = dx * dx + dy * dy;
                if (len2 < 1) continue;
                double t = ((c.Top.X - b.A.X) * dx + (c.Top.Y - b.A.Y) * dy) / len2;
                t = Math.Max(0, Math.Min(1, t));
                if (Dist(b.A.X + t * dx, b.A.Y + t * dy, c.Top.X, c.Top.Y) > Tol) continue;
                double z = b.A.Z + t * (b.B.Z - b.A.Z);
                if (Math.Abs(z - c.Top.Z) > Tol)
                {
                    if (z > c.Bottom.Z + Tol && z < c.Top.Z - Tol) between = true;
                    continue;
                }
                if (b.Depth <= 0) { unknown = true; r.Notes.Add("Beam " + b.Section + ": depth unknown"); continue; }

                if (b.Depth < DummyDepth) continue;

                double cos = Math.Abs(dx * c.Axis2X + dy * c.Axis2Y) / Math.Sqrt(len2);
                double angle = Math.Acos(Math.Min(1, cos)) * 180 / Math.PI;     // 0 = along axis 2, 90 = along axis 3
                (angle <= 45 ? major : minor).Add(b.Depth);
                double skew = Math.Min(angle, 90 - angle);
                if (skew > SkewLimit) { r.NeedsReview = true; r.Notes.Add($"Beam {b.Section} is skewed {skew:0}°"); }
                if (b.Raised) { r.NeedsReview = true; r.Notes.Add($"Beam {b.Section} is upstand or offset vertically"); }
            }

            foreach (var s in slabs)
            {
                if (s.Opening || !Covers(s, c.Top, out double z)) continue;
                if (Math.Abs(z - c.Top.Z) > Tol)
                {
                    if (z > c.Bottom.Z + Tol && z < c.Top.Z - Tol) between = true;
                    continue;
                }
                if (s.Thickness <= 0) { unknown = true; r.Notes.Add("Slab " + s.Property + ": thickness unknown"); continue; }
                slabDepths.Add(s.Thickness);
            }

            r.Slab = slabDepths.Count > 0 ? slabDepths.Max() : 0;
            // Several beams in one direction: the deepest one is used.
            r.MajorBeam = major.Count > 0 ? major.Max() : 0;
            r.MinorBeam = minor.Count > 0 ? minor.Max() : 0;
            // A beam inside the slab depth (hidden beam) restrains the column no deeper than the slab does.
            if (r.MajorBeam <= r.Slab) r.MajorBeam = 0;
            if (r.MinorBeam <= r.Slab) r.MinorBeam = 0;
            NoteMixed(r, "Major: beams", major.Where(d => d > r.Slab)); NoteMixed(r, "Minor: beams", minor.Where(d => d > r.Slab));
            if (r.MajorBeam <= 0 || r.MinorBeam <= 0) NoteMixed(r, "Slabs", slabDepths);
            if (between) { r.NeedsReview = true; r.Notes.Add("A beam or slab also meets the column between its ends"); }
            if (unknown) r.NeedsReview = true;

            bool hasMajor = r.MajorBeam > 0, hasMinor = r.MinorBeam > 0;
            if (hasMajor && hasMinor)
            {
                if (Math.Abs(r.MajorBeam - r.MinorBeam) <= EqualDepthTol) { r.Case = ConnectionCase.EqualBeams; r.Auto = true; }
                else { r.Case = ConnectionCase.DifferentBeams; SetK(r, h, r.MajorBeam, r.MinorBeam); }
            }
            else if (hasMajor || hasMinor)
            {
                r.Case = ConnectionCase.BeamAndSlab;
                SetK(r, h, hasMajor ? r.MajorBeam : r.Slab, hasMinor ? r.MinorBeam : r.Slab);
                if (r.Slab <= 0)
                {
                    r.Case = ConnectionCase.Review; r.NeedsReview = true;
                    r.Notes.Add($"Beam in one direction only, no slab at the joint: K {(hasMajor ? "minor" : "major")} = 1");
                }
            }
            else if (r.Slab > 0) { r.Case = ConnectionCase.SlabBoth; r.TopOffset = r.Slab; r.RigidZone = slabRigidZone; }
            else { r.Case = ConnectionCase.Review; r.NeedsReview = true; r.CanApply = false; r.Notes.Add("No beam or slab at the top joint"); }

            if (r.CanApply && Math.Max(r.TopOffset, Math.Max(r.MajorBeam, r.MinorBeam)) >= h)
            { r.NeedsReview = true; r.CanApply = false; r.Notes.Add("Beam or slab is deeper than the column height"); }
            return r;
        }

        private static void SetK(ColumnResult r, double h, double dMajor, double dMinor)
        {
            r.KMajor = (h - dMajor) / h;
            r.KMinor = (h - dMinor) / h;
        }

        private static void NoteMixed(ColumnResult r, string what, IEnumerable<double> d)
        {
            var distinct = d.Distinct().OrderBy(x => x).ToList();
            if (distinct.Count > 1) r.Notes.Add($"{what} {string.Join(" / ", distinct.Select(x => x.ToString("0")))}, deepest used");
        }

        private static double Dist(double x1, double y1, double x2, double y2) => Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));

        /// <summary>True when the slab outline contains the point in plan (edges included); z = slab level there.</summary>
        internal static bool Covers(SlabGeo s, P3 p, out double z)
        {
            z = 0;
            var q = s.Pts; int n = q.Length;
            if (n < 3) return false;
            bool inside = false, edge = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                double dx = q[i].X - q[j].X, dy = q[i].Y - q[j].Y, l2 = dx * dx + dy * dy;
                double t = l2 < 1e-9 ? 0 : Math.Max(0, Math.Min(1, ((p.X - q[j].X) * dx + (p.Y - q[j].Y) * dy) / l2));
                if (Dist(q[j].X + t * dx, q[j].Y + t * dy, p.X, p.Y) <= Tol) edge = true;
                if ((q[i].Y > p.Y) != (q[j].Y > p.Y) && p.X < (q[j].X - q[i].X) * (p.Y - q[i].Y) / (q[j].Y - q[i].Y) + q[i].X) inside = !inside;
            }
            if (!inside && !edge) return false;

            // Plane through the outline (Newell normal), so sloped slabs are handled too.
            double nx = 0, ny = 0, nz = 0, cx = 0, cy = 0, cz = 0;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                nx += (q[j].Y - q[i].Y) * (q[j].Z + q[i].Z);
                ny += (q[j].Z - q[i].Z) * (q[j].X + q[i].X);
                nz += (q[j].X - q[i].X) * (q[j].Y + q[i].Y);
                cx += q[i].X / n; cy += q[i].Y / n; cz += q[i].Z / n;
            }
            if (Math.Abs(nz) < 1e-6) return false;      // vertical area
            z = cz - (nx * (p.X - cx) + ny * (p.Y - cy)) / nz;
            return true;
        }
    }
}
