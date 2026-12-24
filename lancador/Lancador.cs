// Executável da raiz do SSD: escolhe a versão de 32 ou 64 bits. Compilado para o .NET Framework 4, que já vem no Windows 10 e 11.
using System; using System.Diagnostics; using System.IO; using System.Reflection; using System.Windows.Forms;
[assembly: AssemblyTitle("Ravel-Cleanup")] [assembly: AssemblyProduct("Ravel-Cleanup")] [assembly: AssemblyCompany("Grupo Ravel - TI")] [assembly: AssemblyVersion("0.3.0.0")]
static class Lancador
{
    [STAThread] static int Main()
    {
        var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app", Environment.Is64BitOperatingSystem ? "x64" : "x86", "Ravel-Cleanup.exe");
        try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true }); return 0; }
        catch (System.ComponentModel.Win32Exception e)
        {
            if (e.NativeErrorCode == 1223) return 1; // o técnico recusou o pedido de administrador
            MessageBox.Show("Não foi possível abrir:\n" + exe + "\n\n" + e.Message, "Ravel-Cleanup", MessageBoxButtons.OK, MessageBoxIcon.Error); return 2;
        }
    }
}
