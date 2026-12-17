using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ETABSv1;
using static EzFlowEtabs.Tests.TestModel;

namespace EzFlowEtabs.Tests
{
    /// <summary>
    /// EzFlowEtabsTests.exe                 builds a model with every case in its own ETABS and checks the results
    /// EzFlowEtabsTests.exe model.edb [png] opens a COPY of a model, prints what the tool would do and saves a window picture
    /// </summary>
    internal static class Program
    {
        private static int _bad;

        [STAThread]
        private static int Main(string[] a)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            var dir = Path.Combine(Path.GetTempPath(), "EzFlowEtabsTest"); Directory.CreateDirectory(dir);
            Backup.Folder = Path.Combine(dir, "backup");        // never mix with the user's real backups
            if (Directory.Exists(Backup.Folder)) Directory.Delete(Backup.Folder, true);
            var etabs = Start();
            try
            {
                if (a.Length > 0) Inspect(etabs.SapModel, a[0], a.Length > 1 ? a[1] : null, dir);
                else Cases(etabs.SapModel, dir);
            }
            catch (Exception e) { Console.WriteLine(e); _bad++; }
            finally { etabs.ApplicationExit(false); }
            Console.WriteLine(_bad == 0 ? "ALL OK" : _bad + " FAILED");
            return _bad == 0 ? 0 : 1;
        }

        private static void Is(string what, bool ok, string got = "") { if (!ok) _bad++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what} {got}"); }
        private static bool Near(double? a, double b) => a.HasValue && Math.Abs(a.Value - b) < 1e-4;

        private static void Cases(cSapModel m, string dir)
        {
            Init(m);
            const double L = 8000;
            var exp = new List<(string name, string what, ConnectionCase c, bool review, double? kM, double? km, double off, bool auto)>();
            double X(int i) => i * 20000.0;

            var c = Column(m, X(0), 0); Slab(m, X(0) - L, -L, X(0) + L / 2, L, "S250");
            exp.Add((c, "1 slab inside", ConnectionCase.SlabBoth, false, null, null, 250, false));
            c = Column(m, X(1), 0); Slab(m, X(1), 0, X(1) + L, L, "S250");
            exp.Add((c, "1 slab corner", ConnectionCase.SlabBoth, false, null, null, 250, false));
            c = Column(m, X(2), 0); Slab(m, X(2), 0, X(2) + L, L, "S250"); Beam(m, X(2), 0, X(2) + L, 0, "B300X750");
            exp.Add((c, "2 beam major + slab", ConnectionCase.BeamAndSlab, false, 3350 / H, 3850 / H, 0, false));
            c = Column(m, X(3), 0, 90); Slab(m, X(3), 0, X(3) + L, L, "S250"); Beam(m, X(3), 0, X(3) + L, 0, "B300X750");
            exp.Add((c, "2 rotated 90, beam minor", ConnectionCase.BeamAndSlab, false, 3850 / H, 3350 / H, 0, false));
            c = Column(m, X(4), 0); Beam(m, X(4), 0, X(4) + L, 0, "B300X750"); Beam(m, X(4), 0, X(4), L, "B300X600");
            exp.Add((c, "3 beams differ", ConnectionCase.DifferentBeams, false, 3350 / H, 3500 / H, 0, false));
            c = Column(m, X(5), 0, 0, true); Beam(m, X(5), 0, X(5) + L, 0, "B300X600"); Beam(m, X(5), 0, X(5), L, "B300X750");
            exp.Add((c, "3 column drawn downwards", ConnectionCase.DifferentBeams, false, 3500 / H, 3350 / H, 0, false));
            c = Column(m, X(6), 0); Beam(m, X(6), 0, X(6) + L, 0, "B300X750"); Beam(m, X(6), 0, X(6), L, "B300X750");
            exp.Add((c, "4 beams equal", ConnectionCase.EqualBeams, false, null, null, 0, true));
            c = Column(m, X(7), 0); Beam(m, X(7), 0, X(7) + L, 0, "B300X600"); Beam(m, X(7), 0, X(7) - L, 0, "B300X750"); Beam(m, X(7), 0, X(7), L, "B300X600");
            exp.Add((c, "3 two depths in one direction", ConnectionCase.DifferentBeams, false, 3350 / H, 3500 / H, 0, false));
            c = Column(m, X(8), 0); Beam(m, X(8) - L, 0, X(8) + L, 0, "B300X750"); Slab(m, X(8) - L, 0, X(8) + L, L, "S250");
            exp.Add((c, "2 beam passing over", ConnectionCase.BeamAndSlab, false, 3350 / H, 3850 / H, 0, false));
            c = Column(m, X(9), 0);
            exp.Add((c, "review: nothing at top", ConnectionCase.Review, true, null, null, 0, false));
            c = Column(m, X(10), 0); Beam(m, X(10), 0, X(10) + L, 0, "B300X750");
            exp.Add((c, "review: beam only", ConnectionCase.Review, true, 3350 / H, 1, 0, false));
            c = Column(m, X(11), 0, 40); Beam(m, X(11), 0, X(11) + L, 0, "B300X750"); Slab(m, X(11), 0, X(11) + L, L, "S250");
            exp.Add((c, "review: skewed 40", ConnectionCase.BeamAndSlab, true, 3350 / H, 3850 / H, 0, false));

            Check(m.PropFrame.SetRectangle("DUMMY", "C40T", 10, 10), "dummy"); Check(m.PropFrame.SetRectangle("HIDDEN", "C40T", 250, 800), "hidden");
            c = Column(m, X(12), 0); Beam(m, X(12), 0, X(12) + L, 0, "DUMMY"); Beam(m, X(12), 0, X(12), L, "HIDDEN"); Slab(m, X(12), 0, X(12) + L, L, "S250");
            exp.Add((c, "1 slab with dummy and hidden beams", ConnectionCase.SlabBoth, false, null, null, 250, false));
            foreach (var e in exp) Fix(m, e.name);
            // Support the far ends so the model is stable.
            int np = 0; string[] pn = null; double[] px = null, py = null, pz = null;
            m.PointObj.GetAllPoints(ref np, ref pn, ref px, ref py, ref pz);
            var tops = new HashSet<string>(exp.Select(e => TopPoint(m, e.name)));
            for (int i = 0; i < np; i++) if (pz[i] > 1 && !tops.Contains(pn[i])) { var rs = new[] { true, true, true, true, true, true }; m.PointObj.SetRestraint(pn[i], ref rs); }
            Check(m.File.Save(Path.Combine(dir, "cases.edb")), "save");
            m.SetPresentUnits(eUnits.Ton_m_C);      // the tool must work in any present units

            var em = new EtabsModel(m); em.Read();
            Is("units put back after reading", m.GetPresentUnits() == eUnits.Ton_m_C);
            var res = em.Columns.ToDictionary(k => k.Name, k => Engine.Solve(k, em.Beams, em.Slabs, 0));
            foreach (var e in exp)
            {
                var r = res[e.name];
                bool ok = r.Case == e.c && r.NeedsReview == e.review && r.Auto == e.auto && Math.Abs(r.TopOffset - e.off) < 0.01
                    && (e.kM.HasValue ? Near(r.KMajor, e.kM.Value) : r.KMajor == null) && (e.km.HasValue ? Near(r.KMinor, e.km.Value) : r.KMinor == null);
                Is(e.what, ok, $"case={r.Case} K={r.KMajor:0.0000}/{r.KMinor:0.0000} off={r.TopOffset} auto={r.Auto} [{string.Join("; ", r.Notes)}]");
            }

            // Old values on two columns: one must be overwritten, one must be cleared, and Undo must bring both back.
            string slabCol = exp[0].name, beamCol = exp[4].name;
            m.DesignConcrete.ACI318_19.SetOverwrite(slabCol, 5, 0.77);
            m.FrameObj.SetEndLengthOffset(beamCol, false, 0.1, 0.2, 0.5);      // metres
            Console.WriteLine("run " + m.Analyze.RunAnalysis() + ", locked " + m.GetModelIsLocked());

            var rows = exp.Where(e => !e.review).Select(e => res[e.name]).ToList();
            var rep = em.Apply(rows);
            Is("applied to all", rep.Done == rows.Count && rep.Failed.Count == 0, $"{rep.Done} done, {rep.Failed.Count} failed");
            Is("units put back after applying", m.GetPresentUnits() == eUnits.Ton_m_C);
            m.SetPresentUnits(eUnits.kN_mm_C);
            Check(m.File.Save(Path.Combine(dir, "cases.edb")), "save");
            Console.WriteLine("run " + m.Analyze.RunAnalysis() + ", design " + m.DesignConcrete.StartDesign());
            foreach (var e in exp.Where(x => !x.review))
            {
                bool au = false; double i1 = 0, j1 = 0, rz = 0; m.FrameObj.GetEndLengthOffset(e.name, ref au, ref i1, ref j1, ref rz);
                double[] v = new double[4]; bool[] p = new bool[4];
                for (int i = 0; i < 4; i++) m.DesignConcrete.ACI318_19.GetOverwrite(e.name, 3 + i, ref v[i], ref p[i]);
                double ratio = (H - (e.auto ? 750 : e.off)) / H;
                bool ok = au == e.auto && Near(v[0], ratio) && Near(v[1], ratio) && p[0] && p[1]
                    && (e.kM.HasValue ? Near(v[2], e.kM.Value) && Near(v[3], e.km.Value) && !p[2] && !p[3] : p[2] && p[3] && Near(v[2], 1) && Near(v[3], 1));
                Is("ETABS after design: " + e.what, ok, $"auto={au} J={j1:0} ratio={v[0]:0.0000}/{v[1]:0.0000} K={v[2]:0.0000}/{v[3]:0.0000}");
            }

            var file = Backup.Latest(em.ModelPath);
            Is("backup found", file != null);
            var back = em.Restore(file); Backup.MarkRestored(file);
            Is("undo", back.Done == rows.Count && Near(em.States[slabCol].Ow[2], 0.77) && em.States[slabCol].Auto
                && !em.States[beamCol].Auto && Near(em.States[beamCol].OffI, 100) && Near(em.States[beamCol].OffJ, 200) && Near(em.States[beamCol].Rz, 0.5)
                && em.States[beamCol].Ow[2] == null, $"K={em.States[slabCol].Ow[2]} off={em.States[beamCol].OffI}/{em.States[beamCol].OffJ}");
            Is("no backup left", Backup.Latest(em.ModelPath) == null);
        }

        /// <summary>Everything that touches the top of one column, for checking a result by hand.</summary>
        private static void Dump(EtabsModel m, Row x)
        {
            var c = x.R.Column; Console.WriteLine($"  -- {c.Story} {c.Label} top=({c.Top.X:0},{c.Top.Y:0},{c.Top.Z:0}) axis2=({c.Axis2X:0.00},{c.Axis2Y:0.00})");
            foreach (var b in m.Beams.Where(b => new[] { b.A, b.B }.Any(p => Math.Abs(p.X - c.Top.X) < 10 && Math.Abs(p.Y - c.Top.Y) < 10 && Math.Abs(p.Z - c.Top.Z) < 10)))
                Console.WriteLine($"     beam {b.Section} d={b.Depth:0} ({b.A.X:0},{b.A.Y:0})-({b.B.X:0},{b.B.Y:0})");
            foreach (var s in m.Slabs.Where(s => Engine.Covers(s, c.Top, out double z) && Math.Abs(z - c.Top.Z) < 10)) Console.WriteLine($"     slab {s.Property} t={s.Thickness:0} opening={s.Opening}");
        }

        private static string TopPoint(cSapModel m, string col) { string a = "", b = ""; m.FrameObj.GetPoints(col, ref a, ref b); return Z(m, a) > Z(m, b) ? a : b; }
        private static double Z(cSapModel m, string p) { double x = 0, y = 0, z = 0; m.PointObj.GetCoordCartesian(p, ref x, ref y, ref z); return z; }
        private static void Fix(cSapModel m, string col)
        {
            string a = "", b = ""; m.FrameObj.GetPoints(col, ref a, ref b);
            var rs = new[] { true, true, true, true, true, true }; m.PointObj.SetRestraint(Z(m, a) < Z(m, b) ? a : b, ref rs);
        }

        private static void Inspect(cSapModel m, string model, string png, string dir)
        {
            var copy = Path.Combine(dir, "copy.edb"); File.Copy(model, copy, true);
            Check(m.File.OpenFile(copy), "open");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var w = new MainWindow(new EtabsModel(m));
            var vm = (MainViewModel)w.DataContext;
            Console.WriteLine($"{vm.Model.Columns.Count} columns, {vm.Model.Beams.Count} beams, {vm.Model.Slabs.Count} slabs, skipped {vm.Model.SkippedColumns}, code {vm.Model.Code}, read in {sw.Elapsed.TotalSeconds:0.0}s");
            foreach (var f in vm.Cases) Console.WriteLine($"  {f.Title}: {f.CountText.Trim()}");
            foreach (var g in vm.RowsView.Cast<Row>().SelectMany(r => r.R.Notes).GroupBy(n => n).OrderByDescending(g => g.Count()).Take(15)) Console.WriteLine($"  note x{g.Count()}: {g.Key}");
            foreach (var r in vm.RowsView.Cast<Row>().GroupBy(r => r.CaseNumber).SelectMany(g => g.Take(4)))
                Console.WriteLine($"  {r.Story} {r.Label} {r.Section} H={r.Height:0} {r.CaseText} | {r.MajorText} | {r.MinorText} | J={r.OffsetText} K={r.KMajorText}/{r.KMinorText} | now {r.CurrentText} | {r.Note}");
            var man = vm.RowsView.Cast<Row>().Where(x => x.R.KMajor.HasValue && vm.Model.States[x.R.Column.Name].Ow[2].HasValue && vm.Model.States[x.R.Column.Name].Ow[3].HasValue).ToList();
            bool Same(Row x) { var o = vm.Model.States[x.R.Column.Name].Ow; return Math.Abs(o[2].Value - x.R.KMajor.Value) < 0.002 && Math.Abs(o[3].Value - x.R.KMinor.Value) < 0.002; }
            Console.WriteLine($"  hand-entered K pairs: {man.Count}, same as the tool: {man.Count(Same)}");
            foreach (var g in man.Where(x => !Same(x)).GroupBy(x => $"{x.MajorText} / {x.MinorText} slab {x.R.Slab:0} H={x.Height:0} tool {x.KMajorText}/{x.KMinorText} now {x.CurrentText}").OrderByDescending(g => g.Count())) Console.WriteLine($"   x{g.Count()} {g.Key}  e.g. {g.First().Story} {g.First().Label}");
            foreach (var x in man.Where(x => !Same(x)).GroupBy(x => x.MajorText + x.MinorText + x.CurrentText).Select(g => g.First())) Dump(vm.Model, x);
            if (png == null) return;
            w.WindowStartupLocation = WindowStartupLocation.CenterScreen; w.ShowActivated = false; w.Show();
            if (Environment.GetEnvironmentVariable("EZ_FILTER") is string fl) vm.Cases.First(q => q.Number == int.Parse(fl)).IsChecked = true;
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var root = (FrameworkElement)w.Content;
            var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var bg = new DrawingVisual(); using (var dc = bg.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            bmp.Render(bg); bmp.Render(root);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); using (var s = File.Create(png)) enc.Save(s);
            w.Close();
        }
    }
}
