using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using ETABSv1;

namespace EzFlowEtabs
{
    /// <summary>End offset and K values of one column as they are in ETABS (K null = program determined).</summary>
    internal class ColumnState
    {
        public string Name;
        public bool Auto;
        public double OffI, OffJ, Rz;
        public double?[] Ow = new double?[4];   // overwrite items 3..6: ratio major, ratio minor, K major, K minor
    }

    internal class ApplyReport
    {
        public int Done;
        public List<string> Failed = new List<string>();
        public string BackupFile;
    }

    /// <summary>All ETABS API calls. Present units are switched to kN-mm for each job and put back after it.</summary>
    internal class EtabsModel
    {
        private const int RatioMajor = 3, KMajorItem = 5, KMinorItem = 6;
        private readonly cSapModel _m;

        public List<ColumnGeo> Columns = new List<ColumnGeo>();
        public Dictionary<string, ColumnState> States = new Dictionary<string, ColumnState>();
        public List<BeamGeo> Beams = new List<BeamGeo>();
        public List<SlabGeo> Slabs = new List<SlabGeo>();
        public List<string> Stories = new List<string>();
        public HashSet<string> Selected = new HashSet<string>();
        public int SkippedColumns;
        public string Code = "";

        public EtabsModel(cSapModel m) { _m = m; }

        public string ModelPath => _m.GetModelFilename(true) ?? "";
        public string ModelTitle => string.IsNullOrEmpty(ModelPath) ? "(unsaved model)" : Path.GetFileNameWithoutExtension(ModelPath);
        public bool IsLocked => _m.GetModelIsLocked();
        public bool CodeSupported => Code.StartsWith("ACI 318-08") || Code.StartsWith("ACI 318-14") || Code.StartsWith("ACI 318-19");

        private void InMm(Action job)
        {
            eForce f = 0; eLength l = 0; eTemperature t = 0;
            Must(_m.GetPresentUnits_2(ref f, ref l, ref t), "read the present units");
            Must(_m.SetPresentUnits(eUnits.kN_mm_C), "set the units");
            try { job(); } finally { _m.SetPresentUnits_2(f, l, t); }
        }

        private static void Must(int ret, string what) { if (ret != 0) throw new InvalidOperationException("ETABS could not " + what + "."); }

        // ---------- read ----------

        public void Read() => InMm(() =>
        {
            Columns.Clear(); States.Clear(); Beams.Clear(); Slabs.Clear(); Selected.Clear(); SkippedColumns = 0;
            string code = ""; _m.DesignConcrete.GetCode(ref code); Code = code ?? "";
            ReadSelection();
            ReadStories();
            ReadFrames();
            ReadSlabs();
        });

        private void ReadSelection()
        {
            int n = 0; int[] types = null; string[] names = null;
            if (_m.SelectObj.GetSelected(ref n, ref types, ref names) != 0) return;
            for (int i = 0; i < n; i++) if (types[i] == 2) Selected.Add(names[i]);
        }

        private void ReadStories()
        {
            int n = 0; string[] names = null, sim = null; double[] el = null, h = null, sh = null; bool[] ms = null, sp = null;
            if (_m.Story.GetStories(ref n, ref names, ref el, ref h, ref ms, ref sim, ref sp, ref sh) != 0) return;
            Stories = names.Zip(el, (s, e) => new { s, e }).OrderByDescending(x => x.e).Select(x => x.s).ToList();
        }

        private void ReadFrames()
        {
            int np = 0; string[] pn = null; eFramePropType[] pt = null; double[] t3 = null, t2 = null, tf = null, tw = null, t2b = null, tfb = null;
            var depth = new Dictionary<string, double>();
            if (_m.PropFrame.GetAllFrameProperties(ref np, ref pn, ref pt, ref t3, ref t2, ref tf, ref tw, ref t2b, ref tfb) == 0)
                for (int i = 0; i < np; i++) depth[pn[i]] = t3[i];

            int n = 0; string[] name = null, prop = null, story = null, p1 = null, p2 = null;
            double[] x1 = null, y1 = null, z1 = null, x2 = null, y2 = null, z2 = null, ang = null;
            double[] o1x = null, o2x = null, o1y = null, o2y = null, o1z = null, o2z = null; int[] card = null;
            if (_m.FrameObj.GetAllFrames(ref n, ref name, ref prop, ref story, ref p1, ref p2, ref x1, ref y1, ref z1, ref x2, ref y2, ref z2,
                    ref ang, ref o1x, ref o2x, ref o1y, ref o2y, ref o1z, ref o2z, ref card) != 0 || n == 0)
                throw new InvalidOperationException("No frame objects in this model. Open the model in ETABS first.");

            for (int i = 0; i < n; i++)
            {
                var a = new P3(x1[i], y1[i], z1[i]); var b = new P3(x2[i], y2[i], z2[i]);
                double plan = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)), dz = Math.Abs(a.Z - b.Z);
                if (string.IsNullOrEmpty(prop[i]) || prop[i] == "None") continue;

                if (plan < 0.1 * dz)                    // column
                {
                    int proc = 0; _m.FrameObj.GetDesignProcedure(name[i], ref proc);
                    if (proc != 2) { SkippedColumns++; continue; }          // concrete frame design only
                    bool topJ = b.Z > a.Z;
                    var c = new ColumnGeo { Name = name[i], Section = prop[i], Story = story[i], Label = name[i], Bottom = topJ ? a : b, Top = topJ ? b : a, TopIsJ = topJ };
                    string lab = "", st = "";
                    if (_m.FrameObj.GetLabelFromName(name[i], ref lab, ref st) == 0 && !string.IsNullOrEmpty(lab)) { c.Label = lab; c.Story = st; }
                    double[] m = null;
                    Must(_m.FrameObj.GetTransformationMatrix(name[i], ref m), "read the local axes of column " + c.Label);
                    double l = Math.Sqrt(m[1] * m[1] + m[4] * m[4]);        // second matrix column = local axis 2 in global
                    if (l > 1e-6) { c.Axis2X = m[1] / l; c.Axis2Y = m[4] / l; }
                    Columns.Add(c);
                    States[c.Name] = ReadState(c.Name);
                }
                else if (dz < 0.5 * plan)               // beam (sloped beams included)
                {
                    depth.TryGetValue(prop[i], out double d);
                    bool raised = (card[i] >= 1 && card[i] <= 3) || Math.Abs(o1z[i]) >= 1 || Math.Abs(o2z[i]) >= 1;   // bottom insertion point or vertical offset
                    Beams.Add(new BeamGeo { Name = name[i], Section = prop[i], A = a, B = b, Depth = d, Raised = raised });
                }
            }
        }

        private void ReadSlabs()
        {
            int n = 0, nb = 0; string[] name = null, pn = null; eAreaDesignOrientation[] or = null; int[] delim = null; double[] x = null, y = null, z = null;
            if (_m.AreaObj.GetAllAreas(ref n, ref name, ref or, ref nb, ref delim, ref pn, ref x, ref y, ref z) != 0) return;
            var thick = new Dictionary<string, double>();
            int start = 0;
            for (int i = 0; i < n; i++)
            {
                int end = delim[i];
                int from = start; start = end + 1;
                if (or[i] == eAreaDesignOrientation.Wall) continue;
                bool open = false; _m.AreaObj.GetOpening(name[i], ref open);
                string prop = ""; _m.AreaObj.GetProperty(name[i], ref prop);
                if (!open && (string.IsNullOrEmpty(prop) || prop == "None")) continue;
                var s = new SlabGeo { Name = name[i], Property = prop, Opening = open, Pts = Enumerable.Range(from, end - from + 1).Select(k => new P3(x[k], y[k], z[k])).ToArray() };
                if (!open)
                {
                    if (!thick.TryGetValue(prop, out double t)) thick[prop] = t = SlabDepth(prop);
                    s.Thickness = t;
                }
                Slabs.Add(s);
            }
        }

        private double SlabDepth(string p)
        {
            eSlabType st = 0; eShellType sh = 0; string mat = "", notes = "", guid = ""; double t = 0; int col = 0;
            if (_m.PropArea.GetSlab(p, ref st, ref sh, ref mat, ref t, ref col, ref notes, ref guid) == 0)
            {
                double d = 0, ts = 0, b1 = 0, b2 = 0, s1 = 0, s2 = 0; int dir = 0;
                if (st == eSlabType.Ribbed && _m.PropArea.GetSlabRibbed(p, ref d, ref ts, ref b1, ref b2, ref s1, ref dir) == 0) return d;
                if (st == eSlabType.Waffle && _m.PropArea.GetSlabWaffle(p, ref d, ref ts, ref b1, ref b2, ref s1, ref s2) == 0) return d;
                return t;
            }
            double sd = 0, rd = 0, w1 = 0, w2 = 0, sp = 0, shr = 0, uw = 0, dia = 0, hs = 0, fu = 0;
            if (_m.PropArea.GetDeckFilled(p, ref sd, ref rd, ref w1, ref w2, ref sp, ref shr, ref uw, ref dia, ref hs, ref fu) == 0) return sd + rd;
            if (_m.PropArea.GetDeckSolidSlab(p, ref sd, ref dia, ref hs, ref fu) == 0) return sd;
            return 0;
        }

        private ColumnState ReadState(string name)
        {
            var s = new ColumnState { Name = name };
            Must(_m.FrameObj.GetEndLengthOffset(name, ref s.Auto, ref s.OffI, ref s.OffJ, ref s.Rz), "read the end offset of " + name);
            for (int i = 0; i < 4; i++)
            {
                double v = 0; bool prog = true;
                if (CodeSupported && GetOw(name, RatioMajor + i, ref v, ref prog) == 0 && !prog) s.Ow[i] = v;
            }
            return s;
        }

        private int GetOw(string n, int item, ref double v, ref bool prog)
        {
            var d = _m.DesignConcrete;
            if (Code.StartsWith("ACI 318-19")) return d.ACI318_19.GetOverwrite(n, item, ref v, ref prog);
            if (Code.StartsWith("ACI 318-14")) return d.ACI318_14.GetOverwrite(n, item, ref v, ref prog);
            return d.ACI318_08_IBC2009.GetOverwrite(n, item, ref v, ref prog);
        }

        private int SetOw(string n, int item, double v)
        {
            var d = _m.DesignConcrete;
            if (Code.StartsWith("ACI 318-19")) return d.ACI318_19.SetOverwrite(n, item, v);
            if (Code.StartsWith("ACI 318-14")) return d.ACI318_14.SetOverwrite(n, item, v);
            return d.ACI318_08_IBC2009.SetOverwrite(n, item, v);
        }

        // ---------- write ----------

        public ApplyReport Apply(IList<ColumnResult> rows)
        {
            var targets = rows.Select(r => new ColumnState
            {
                Name = r.Column.Name,
                Auto = r.Auto,
                OffI = r.Column.TopIsJ ? 0 : r.TopOffset,
                OffJ = r.Column.TopIsJ ? r.TopOffset : 0,
                Rz = r.RigidZone,
                Ow = new[] { null, null, r.KMajor, r.KMinor }
            }).ToList();
            var rep = new ApplyReport();
            InMm(() =>
            {
                // Fresh values, so the backup is right even if the model changed since it was read.
                var before = targets.Select(t => ReadState(t.Name)).ToList();
                rep.BackupFile = Backup.Save(ModelPath, before);
                Write(targets, before, rep);
            });
            return rep;
        }

        public ApplyReport Restore(string file)
        {
            var old = Backup.Load(file);
            var rep = new ApplyReport { BackupFile = file };
            InMm(() =>
            {
                var now = new List<ColumnState>(); var want = new List<ColumnState>();
                foreach (var s in old)
                {
                    try { now.Add(ReadState(s.Name)); want.Add(s); }
                    catch (InvalidOperationException) { rep.Failed.Add(s.Name); }   // column deleted since
                }
                Write(want, now, rep);
            });
            return rep;
        }

        private void Write(List<ColumnState> want, List<ColumnState> now, ApplyReport rep)
        {
            if (IsLocked) Must(_m.SetModelIsLocked(false), "unlock the model");
            for (int k = 0; k < want.Count; k++)
            {
                var w = want[k];
                bool ok = _m.FrameObj.SetEndLengthOffset(w.Name, w.Auto, w.Auto ? 0 : w.OffI, w.Auto ? 0 : w.OffJ, w.Auto ? 0 : w.Rz) == 0;
                for (int i = 0; i < 4 && ok; i++)
                {
                    if (w.Ow[i] == now[k].Ow[i]) continue;                      // nothing to change
                    ok = SetOw(w.Name, RatioMajor + i, w.Ow[i] ?? 0) == 0;      // 0 = program determined
                }
                if (ok) rep.Done++; else rep.Failed.Add(w.Name);
            }
            foreach (var w in want) if (States.ContainsKey(w.Name)) States[w.Name] = ReadState(w.Name);
        }
    }

    /// <summary>Previous values of the columns a run changed, so it can be undone.</summary>
    internal static class Backup
    {
        internal static string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EzFlow", "EtabsEndOffset");
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Save(string model, List<ColumnState> states)
        {
            Directory.CreateDirectory(Folder);
            var file = Path.Combine(Folder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", Inv) + ".txt");
            var lines = new List<string> { model };
            lines.AddRange(states.Select(s => string.Join("\t", new[] { s.Name, s.Auto ? "1" : "0", N(s.OffI), N(s.OffJ), N(s.Rz) }.Concat(s.Ow.Select(v => v.HasValue ? N(v.Value) : "-")))));
            File.WriteAllLines(file, lines);
            return file;
        }

        public static List<ColumnState> Load(string file) => File.ReadAllLines(file).Skip(1).Where(l => l.Length > 0).Select(l =>
        {
            var p = l.Split('\t');
            return new ColumnState
            {
                Name = p[0], Auto = p[1] == "1", OffI = D(p[2]), OffJ = D(p[3]), Rz = D(p[4]),
                Ow = p.Skip(5).Take(4).Select(v => v == "-" ? (double?)null : D(v)).ToArray()
            };
        }).ToList();

        /// <summary>Newest backup of this model that was not restored yet.</summary>
        public static string Latest(string model)
        {
            if (string.IsNullOrEmpty(model) || !Directory.Exists(Folder)) return null;
            return Directory.GetFiles(Folder, "*.txt").Where(f => f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => f)
                .FirstOrDefault(f => string.Equals(File.ReadLines(f).FirstOrDefault(), model, StringComparison.OrdinalIgnoreCase));
        }

        public static void MarkRestored(string file) => File.Move(file, file + ".restored");

        private static string N(double v) => v.ToString("R", Inv);
        private static double D(string s) => double.Parse(s, Inv);
    }
}
