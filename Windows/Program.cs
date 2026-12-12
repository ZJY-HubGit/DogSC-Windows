using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("DogSC for Windows")]
[assembly: AssemblyDescription("基于 DogSC v0.2.1 的非官方 Windows 移植预览版")]
[assembly: AssemblyProduct("DogSC for Windows")]
[assembly: AssemblyVersion("0.2.1.0")]
[assembly: AssemblyFileVersion("0.2.1.0")]

namespace DogSC
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 4 && args[0] == "--capture-shell-restore") return CaptureShell.RestoreAfterExit(args);
            if (args.Length == 2 && args[0] == "--mcp") return ProjectMcp.Run(args[1]);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e) {
                MessageBox.Show(e.Exception.Message,"DogSC",MessageBoxButtons.OK,MessageBoxIcon.Error);
            };
            using (var app = new RecorderWorkspace()) app.Run(args.Length == 1 ? args[0] : null);
            return 0;
        }
    }

}
