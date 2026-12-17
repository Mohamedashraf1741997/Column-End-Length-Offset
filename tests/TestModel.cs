using System;
using System.IO;
using ETABSv1;

namespace EzFlowEtabs.Tests
{
    /// <summary>Builds a small model that holds every connection case at known columns.</summary>
    internal static class TestModel
    {
        public const double H = 4100;

        public static cOAPI Start()
        {
            cHelper helper = new Helper();
            var etabs = helper.CreateObject(@"C:\Program Files\Computers and Structures\ETABS 21\ETABS.exe");
            Check(etabs.ApplicationStart(), "start");
            return etabs;
        }

        public static void Check(int ret, string what) { if (ret != 0) throw new Exception(what + " failed, code " + ret); }

        public static string Column(cSapModel m, double x, double y, double ang = 0, bool reversed = false, double h = H)
        {
            string n = "";
            Check(reversed ? m.FrameObj.AddByCoord(x, y, h, x, y, 0, ref n, "C350X900") : m.FrameObj.AddByCoord(x, y, 0, x, y, h, ref n, "C350X900"), "column");
            if (ang != 0) Check(m.FrameObj.SetLocalAxes(n, ang), "axes");
            return n;
        }

        public static string Beam(cSapModel m, double x1, double y1, double x2, double y2, string sec, double z = H)
        {
            string n = "";
            Check(m.FrameObj.AddByCoord(x1, y1, z, x2, y2, z, ref n, sec), "beam");
            return n;
        }

        public static string Slab(cSapModel m, double x1, double y1, double x2, double y2, string prop, double z = H)
        {
            var x = new[] { x1, x2, x2, x1 }; var y = new[] { y1, y1, y2, y2 }; var zz = new[] { z, z, z, z };
            string n = "";
            Check(m.AreaObj.AddByCoord(4, ref x, ref y, ref zz, ref n, prop), "slab");
            return n;
        }

        public static void Init(cSapModel m)
        {
            Check(m.InitializeNewModel(eUnits.kN_mm_C), "init");
            Check(m.File.NewGridOnly(2, H, H, 4, 4, 8000, 8000), "grid");
            Check(m.SetPresentUnits(eUnits.kN_mm_C), "units");
            string c = "C40T";
            Check(m.PropMaterial.SetMaterial(c, eMatType.Concrete), "mat");
            Check(m.PropMaterial.SetMPIsotropic(c, 29.7, 0.2, 1e-5), "matiso");
            Check(m.PropMaterial.SetOConcrete_1(c, 0.04, false, 1, 2, 4, 0.002, 0.005, -0.1), "matconc");
            Check(m.PropFrame.SetRectangle("C350X900", c, 900, 350), "sec");
            Check(m.PropFrame.SetRectangle("B300X750", c, 750, 300), "sec");
            Check(m.PropFrame.SetRectangle("B300X600", c, 600, 300), "sec");
            Check(m.PropArea.SetSlab("S250", eSlabType.Slab, eShellType.ShellThin, c, 250), "slabprop");
            Check(m.DesignConcrete.SetCode("ACI 318-19"), "code");
        }
    }
}
