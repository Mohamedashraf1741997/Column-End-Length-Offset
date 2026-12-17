using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using ETABSv1;

namespace EzFlowEtabs
{
    /// <summary>Entry point ETABS calls from Tools > EzFlow Column End Offset.</summary>
    public class cPlugin : cPluginContract
    {
        public int Info(ref string Text)
        {
            Text = "EzFlow - Column End Offset\r\n\r\nFinds the beams and slabs at the top of every concrete column and sets the "
                 + "End Length Offset and the Effective Length Factors (K Major / K Minor) for the whole project.";
            return 0;
        }

        public void Main(ref cSapModel SapModel, ref cPluginCallback ISapPlugin)
        {
            int error = 0;
            try
            {
                var window = new MainWindow(new EtabsModel(SapModel));
                var owner = Process.GetCurrentProcess().MainWindowHandle;
                if (owner != IntPtr.Zero) new WindowInteropHelper(window).Owner = owner;
                window.ShowDialog();
            }
            catch (Exception ex)
            {
                error = 1;
                MessageBox.Show(ex.Message, "EzFlow", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                ISapPlugin.Finish(error);   // ETABS waits for this call for ever
            }
        }
    }
}
