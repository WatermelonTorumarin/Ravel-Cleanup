using System.Runtime.InteropServices;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

public static class Memoria
{
    [StructLayout(LayoutKind.Sequential)] struct MSX { public uint Tam, Carga; public ulong TotalFis, LivreFis, TotalPag, LivrePag, TotalVirt, LivreVirt, Ext; }
    [DllImport("kernel32", SetLastError = true)] static extern bool GlobalMemoryStatusEx(ref MSX m);
    public static (uint Carga, ulong Total, ulong Livre, ulong TotalCommit, ulong LivreCommit) Uso()
    { var m = new MSX { Tam = (uint)Marshal.SizeOf<MSX>() }; if (!GlobalMemoryStatusEx(ref m)) throw new System.ComponentModel.Win32Exception(); return (m.Carga, m.TotalFis, m.LivreFis, m.TotalPag, m.LivrePag); }

    static string Tipo(double? t) => t switch { 20 => "DDR", 21 => "DDR2", 24 => "DDR3", 26 => "DDR4", 27 => "LPDDR", 28 => "LPDDR2", 29 => "LPDDR3", 30 => "LPDDR4", 34 => "DDR5", 35 => "LPDDR5", _ => $"Código {t}" };
    static double Gb(double b) => Math.Round(b / (1L << 30), 1);

    public static async Task<Resultado> Diagnosticar(Sensores sensores, DriverTemporario drv, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "memoria" };
        p.Etapa("Lendo os módulos instalados", 10);
        var mods = Wmi.Tentar(r, "Módulos", "SELECT * FROM Win32_PhysicalMemory");
        var arr = Wmi.Tentar(r, "Slots", "SELECT MemoryDevices,MaxCapacity,MaxCapacityEx FROM Win32_PhysicalMemoryArray WHERE Use=3");
        r.Dados["modulos"] = mods.Select(m => new
        {
            slot = m.Texto("DeviceLocator"), banco = m.Texto("BankLabel"), capacidadeGB = Gb(m.Num("Capacity") ?? 0), tipo = Tipo(m.Num("SMBIOSMemoryType")), fabricante = m.Texto("Manufacturer"), modelo = m.Texto("PartNumber"), serie = m.Texto("SerialNumber"),
            velocidadeNominalMTs = m.Num("Speed"), velocidadeConfiguradaMTs = m.Num("ConfiguredClockSpeed"), tensaoV = m.Num("ConfiguredVoltage") / 1000, ranks = m.Num("Attributes"), ecc = m.Num("TotalWidth") > m.Num("DataWidth")
        }).ToList();
        var slots = arr.Sum(a => a.Num("MemoryDevices") ?? 0);
        r.Dados["slots"] = new { total = slots, ocupados = mods.Count, capacidadeMaximaGB = arr.Sum(a => (a.Num("MaxCapacityEx") ?? a.Num("MaxCapacity") ?? 0) / (1 << 20)) };
        p.Etapa("Medindo o uso", 40);
        var u = Uso(); double total = Gb(u.Total), commit = Math.Round(100.0 * (u.TotalCommit - u.LivreCommit) / u.TotalCommit, 1);
        r.Dados["uso"] = new { usoPct = u.Carga, totalGB = total, livreGB = Gb(u.Livre), commitPct = commit, commitLimiteGB = Gb(u.TotalCommit) };
        r.Dados["arquivoDePaginacao"] = Wmi.Tentar(r, "Paginação", "SELECT Name,AllocatedBaseSize,CurrentUsage,PeakUsage FROM Win32_PageFileUsage").Select(x => new { arquivo = x.Texto("Name"), tamanhoMB = x.Num("AllocatedBaseSize"), usoMB = x.Num("CurrentUsage"), picoMB = x.Num("PeakUsage") }).ToList();
        r.Dados["processosMaisPesados"] = await Processador.TopProcessos(true, ct);
        p.Etapa("Lendo SPD e temporizações", 65);
        List<Leitura> LerSpd() => sensores.Ler().Where(s => s.TipoHardware == "Memory").ToList();
        // A biblioteca detecta o SPD em segundo plano; pode levar alguns segundos após abrir.
        var spd = LerSpd(); for (int i = 0; i < 12 && drv.Disponivel && !spd.Any(s => s.Tipo == "Timing"); i++) { p.Etapa("Lendo SPD e temporizações", 65 + i * 2); await Task.Delay(1000, ct); spd = LerSpd(); } r.Dados["sensores"] = spd;
        if (!spd.Any(s => s.Tipo == "Timing")) r.Limitacoes.Add("Temporizações (CL, tRCD, tRP, tRAS) não lidas do SPD. Driver: " + drv.Situacao + ".");
        r.Destaques["totalGB"] = total; r.Destaques["usoPct"] = u.Carga; r.Destaques["livreGB"] = Gb(u.Livre); r.Destaques["modulos"] = mods.Count; r.Destaques["tipo"] = mods.Count > 0 ? Tipo(mods[0].Num("SMBIOSMemoryType")) : null; r.Destaques["velocidadeMTs"] = mods.FirstOrDefault()?.Num("ConfiguredClockSpeed");
        p.Etapa("Avaliando", 90);
        if (u.Carga >= 95 || commit >= 95) r.Achar("mem-esgotada", Estado.Critico, "Memória praticamente esgotada", $"{u.Carga}% da RAM e {commit:0}% do limite de memória em uso.", "Fechar os programas mais pesados da lista; avaliar mais memória.");
        else if (u.Carga >= 85) r.Achar("mem-alta", Estado.Atencao, "Uso de memória alto", $"{u.Carga}% em uso.", "Ver os programas mais pesados; avaliar mais memória.");
        if (total < 7) r.Achar("mem-pouca", Estado.Atencao, "Pouca memória instalada", $"{total:0.#} GB disponíveis para o Windows.", "8 GB é o mínimo prático para Windows 10/11 em escritório.");
        foreach (var s in spd.Where(s => s is { Tipo: "Temperature", Valor: >= 85 } && !s.Nome.Contains("Limit", StringComparison.OrdinalIgnoreCase))) r.Achar("mem-quente", Estado.Atencao, "Módulo de memória quente", $"{s.Hardware}: {s.Valor:0} °C.", "Conferir a ventilação do gabinete.");
        if (mods.Any(m => m.Num("ConfiguredClockSpeed") is > 0 and var c && m.Num("Speed") is { } n && c < n * 0.95)) r.Achar("mem-abaixo-nominal", Estado.Ok, "Memória abaixo da velocidade nominal", "Os módulos suportam velocidade maior que a configurada; pode ser limite do processador ou da placa.");
        if (mods.Count == 1 && slots >= 2) r.Achar("mem-um-modulo", Estado.Ok, "Apenas um módulo de memória", "Dois módulos iguais permitiriam canal duplo.");
        r.Limitacoes.Add("A leitura não testa defeitos físicos; use o teste de memória.");
        return r.Concluir(true, $"Uso normal: {u.Carga}% de {total:0.#} GB.");
    }
}
