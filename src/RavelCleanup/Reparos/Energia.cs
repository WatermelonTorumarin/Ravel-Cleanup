using System.Runtime.InteropServices;
using System.Text.Json;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Reparos;

/// <summary>Muda ajustes do plano de energia ativo e guarda o valor anterior em logs\NOME-DO-PC, para poder desfazer.</summary>
public static class Energia
{
    public record Ajuste(string Nome, Guid Grupo, Guid Item);
    public record Antes(Guid Plano, Guid Grupo, Guid Item, uint Tomada, uint Bateria);
    static readonly Guid Cpu = new("54533251-82be-4824-96c1-47b60b740d00");
    // Processadores híbridos têm um limite por classe de núcleo.
    public static readonly Ajuste[] LimiteCpu = [new("Estado máximo do processador", Cpu, new("bc5038f7-23e0-4960-96da-33abaf5935ec")), new("classe 1", Cpu, new("bc5038f7-23e0-4960-96da-33abaf5935ed")), new("classe 2", Cpu, new("bc5038f7-23e0-4960-96da-33abaf5935ee"))];
    public static readonly Ajuste[] Disco = [new("PCI Express", new("501a4d13-42af-4429-9fd1-a8218c268e20"), new("ee12f906-d277-404b-b6da-e5fa1a576df5")), new("SATA", new("0012ee47-9041-4b5d-9b77-535fba8b1442"), new("0b2d69d7-a2a1-449c-9680-f91c70521c60"))];

    [DllImport("powrprof")] static extern uint PowerGetActiveScheme(IntPtr raiz, out IntPtr plano);
    [DllImport("powrprof")] static extern uint PowerSetActiveScheme(IntPtr raiz, in Guid plano);
    [DllImport("powrprof")] static extern uint PowerReadACValueIndex(IntPtr raiz, in Guid plano, in Guid grupo, in Guid item, out uint v);
    [DllImport("powrprof")] static extern uint PowerReadDCValueIndex(IntPtr raiz, in Guid plano, in Guid grupo, in Guid item, out uint v);
    [DllImport("powrprof")] static extern uint PowerWriteACValueIndex(IntPtr raiz, in Guid plano, in Guid grupo, in Guid item, uint v);
    [DllImport("powrprof")] static extern uint PowerWriteDCValueIndex(IntPtr raiz, in Guid plano, in Guid grupo, in Guid item, uint v);
    [DllImport("powrprof")] static extern uint PowerEnumerate(IntPtr raiz, IntPtr plano, IntPtr grupo, uint oQue, uint i, out Guid v, ref uint tam);
    [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr p);

    static string Arquivo => Path.Combine(Ambiente.PastaLogs, "energia-antes.json");
    public static List<Antes> Guardados() { try { return File.Exists(Arquivo) ? JsonSerializer.Deserialize<List<Antes>>(File.ReadAllText(Arquivo)) ?? [] : []; } catch (JsonException) { return []; } }
    static Guid Ativo() { if (PowerGetActiveScheme(IntPtr.Zero, out var p) != 0) throw new InvalidOperationException("Plano de energia ativo não encontrado."); try { return Marshal.PtrToStructure<Guid>(p); } finally { LocalFree(p); } }

    /// <summary>Limita sem nunca subir: o ajuste pode já estar mais baixo.</summary>
    internal static uint Menor(uint atual, uint valor) => Math.Min(atual, valor);
    /// <summary>Grava o valor nos ajustes que existem nesta máquina. Devolve quantos mudaram e quantos existem.</summary>
    public static (int Mudou, int Existem) Definir(Ajuste[] ajustes, uint valor, bool simular)
    {
        var plano = Ativo(); var antes = Guardados(); int mudou = 0, existem = 0;
        foreach (var a in ajustes)
        {
            if (PowerReadACValueIndex(IntPtr.Zero, plano, a.Grupo, a.Item, out var ac) != 0 || PowerReadDCValueIndex(IntPtr.Zero, plano, a.Grupo, a.Item, out var dc) != 0) continue;
            existem++; uint nac = Menor(ac, valor), ndc = Menor(dc, valor); if (ac == nac && dc == ndc) continue; mudou++; if (simular) continue;
            if (!antes.Any(x => x.Plano == plano && x.Item == a.Item)) { antes.Add(new(plano, a.Grupo, a.Item, ac, dc)); File.WriteAllText(Arquivo, JsonSerializer.Serialize(antes)); }
            Gravar(plano, a.Grupo, a.Item, nac, ndc);
        }
        if (mudou > 0 && !simular) PowerSetActiveScheme(IntPtr.Zero, plano);
        return (mudou, existem);
    }
    static void Gravar(Guid plano, Guid grupo, Guid item, uint ac, uint dc)
    {
        uint a = PowerWriteACValueIndex(IntPtr.Zero, plano, grupo, item, ac), b = PowerWriteDCValueIndex(IntPtr.Zero, plano, grupo, item, dc);
        if (a != 0 || b != 0) throw new System.ComponentModel.Win32Exception((int)(a != 0 ? a : b));
    }
    internal static (int Feitos, List<Antes> Faltam) Devolver(List<Antes> l, Func<Guid, bool> existe, Action<Antes> gravar) 
    {
        int feitos = 0; var faltam = new List<Antes>();
        // Plano apagado depois do ajuste não tem o que devolver, e uma falha não pode segurar os outros.
        foreach (var x in l.Where(x => existe(x.Plano))) try { gravar(x); feitos++; } catch (System.ComponentModel.Win32Exception) { faltam.Add(x); }
        return (feitos, faltam);
    }
    static HashSet<Guid> Planos() { var l = new HashSet<Guid>(); for (uint i = 0, t = 16; PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, out var g, ref t) == 0; i++, t = 16) l.Add(g); return l; }
    public static (int Feitos, int Faltam) Desfazer(bool simular)
    {
        var l = Guardados(); var planos = Planos(); bool Existe(Guid g) => planos.Count == 0 || planos.Contains(g); if (simular) return (l.Count(x => Existe(x.Plano)), 0);
        var (n, faltam) = Devolver(l, Existe, x => Gravar(x.Plano, x.Grupo, x.Item, x.Tomada, x.Bateria)); PowerSetActiveScheme(IntPtr.Zero, Ativo());
        if (faltam.Count > 0) File.WriteAllText(Arquivo, JsonSerializer.Serialize(faltam)); else File.Delete(Arquivo); return (n, faltam.Count);
    }
}
