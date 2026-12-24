using System.Management;
using System.Security.Principal;
using System.Text.RegularExpressions;
namespace RavelCleanup.Nucleo;

public static class Ambiente
{
    public static readonly bool Admin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    public static readonly string Maquina = Regex.Replace(Environment.MachineName, @"[^\w\-]", "_");
    /// <summary>Raiz portátil: a pasta que contém app\x64 e app\x86. Em desenvolvimento, a pasta do binário.</summary>
    public static readonly string Raiz = AcharRaiz();
    /// <summary>logs\NOME-DO-PC, ao lado do programa.</summary>
    public static readonly string PastaLogs = Directory.CreateDirectory(Path.Combine(Raiz, "logs", Maquina)).FullName;
    public static string Sistema32 => Environment.GetFolderPath(Environment.SpecialFolder.System);
    public static string PastaWindows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    public static string DiscoSistema => Path.GetPathRoot(PastaWindows)!;

    static string AcharRaiz()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd('\\'));
        return d.Parent is { Name: "app" } app && app.Parent != null ? app.Parent.FullName : d.FullName;
    }

    /// <summary>
    /// SID de quem está logado no Windows. Se o técnico elevar com outra conta, HKCU seria a conta do técnico.
    /// </summary>
    public static string? SidUsuarioLogado()
    {
        try
        {
            var nome = Wmi.Consultar("SELECT UserName FROM Win32_ComputerSystem").FirstOrDefault()?.Texto("UserName");
            return string.IsNullOrEmpty(nome) ? null : ((SecurityIdentifier)new NTAccount(nome).Translate(typeof(SecurityIdentifier))).Value;
        }
        catch { return null; }
    }
}

public sealed class LinhaWmi(Dictionary<string, object?> v)
{
    public object? this[string n] => v.GetValueOrDefault(n);
    public string? Texto(string n) => (v.GetValueOrDefault(n) is { } o ? Convert.ToString(o) : null)?.Trim() is { Length: > 0 } s ? s : null;
    public double? Num(string n) { try { return v.GetValueOrDefault(n) is { } o ? Convert.ToDouble(o) : null; } catch { return null; } }
    public DateTime? Data(string n) { try { return Texto(n) is { } s ? ManagementDateTimeConverter.ToDateTime(s) : null; } catch { return null; } }
}

public static class Wmi
{
    public static List<LinhaWmi> Consultar(string wql, string escopo = @"root\cimv2", int segundos = 20)
    {
        using var b = new ManagementObjectSearcher(new ManagementScope(escopo), new ObjectQuery(wql),
            new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(segundos), ReturnImmediately = true, Rewindable = false });
        var saida = new List<LinhaWmi>();
        using var col = b.Get();
        foreach (var o in col)
            using (o)
            {
                var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in o.Properties) d[p.Name] = p.Value;
                saida.Add(new(d));
            }
        return saida;
    }
    /// <summary>Consulta opcional: registra a falha como limitação em vez de derrubar o diagnóstico.</summary>
    public static List<LinhaWmi> Tentar(Resultado r, string oQue, string wql, string escopo = @"root\cimv2", int segundos = 20)
    {
        try { return Consultar(wql, escopo, segundos); }
        catch (Exception e) { r.Limitacoes.Add($"{oQue}: {e.Message.Trim()}"); return []; }
    }
}
