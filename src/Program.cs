using System;
using System.IO;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("0.16.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.16.0.0")]

namespace MahjongAssistant
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            WindowCapture.InitializeDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string root = AppDomain.CurrentDomain.BaseDirectory;
            using (var detector = new YoloRiverDetector(Path.Combine(root, "models", "blue-river", "blue-river.onnx")))
            using (var mortal = new MortalAdvisor(root))
            using (var form = new AssistantForm(null, detector, mortal))
                Application.Run(form);
        }
    }
}
