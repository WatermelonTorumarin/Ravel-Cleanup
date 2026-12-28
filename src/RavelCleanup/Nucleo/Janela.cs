using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
namespace RavelCleanup.Nucleo;

/// <summary>Abre a interface em janela própria do Edge, sem abas, como usuário comum (o backend é administrador, o navegador não deve ser).</summary>
public static class Janela
{
    public static void Abrir(string link, ILogger log)
    {
        var edge = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe", "", null) as string;
        if (edge != null && File.Exists(edge))
        {
            Exception? erro = null;
            var t = new Thread(() => { try { PeloExplorer(edge, $"--app=\"{link}\" --no-first-run --window-size=1180,860"); } catch (Exception e) { erro = e; } });
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(TimeSpan.FromSeconds(10));
            if (erro == null) return;
            log.LogWarning(erro, "Janela própria indisponível; abrindo no navegador padrão.");
        }
        using var p = Process.Start(new ProcessStartInfo(Path.Combine(Ambiente.PastaWindows, "explorer.exe"), $"\"{link}\"") { UseShellExecute = false });
    }
    /// <summary>Abre um endereço (https:, windowsdefender:) no programa padrão de quem está logado, sem elevação.</summary>
    public static void AbrirComoUsuario(string endereco)
    {
        Exception? erro = null; var t = new Thread(() => { try { PeloExplorer(endereco, ""); } catch (Exception e) { erro = e; } }); t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join(TimeSpan.FromSeconds(10));
        if (erro != null) throw new InvalidOperationException("O Windows não abriu " + endereco + ": " + erro.Message.Trim());
    }
    // Pede ao Explorer da área de trabalho que inicie o programa: ele roda sem elevação, então o filho também.
    static void PeloExplorer(string exe, string args)
    {
        var janelas = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true)!)!;
        object loc = 0, raiz = Type.Missing;
        dynamic mesa = janelas.FindWindowSW(ref loc, ref raiz, 8, out _, 1) ?? throw new InvalidOperationException("Área de trabalho do Explorer não encontrada.");
        mesa.Document.Application.ShellExecute(exe, args, "", "open", 1);
    }
    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IShellWindows
    {
        int Count { get; }
        [return: MarshalAs(UnmanagedType.IDispatch)] object Item(object i);
        [return: MarshalAs(UnmanagedType.IUnknown)] object _NewEnum();
        void Register([MarshalAs(UnmanagedType.IDispatch)] object d, int h, int c, out int k);
        void RegisterPending(int t, ref object l, ref object r, int c, out int k);
        void Revoke(int k);
        void OnNavigate(int k, ref object l);
        void OnActivated(int k, bool a);
        [return: MarshalAs(UnmanagedType.IDispatch)] object? FindWindowSW(ref object loc, ref object raiz, int classe, out int hwnd, int opcoes);
    }
}
