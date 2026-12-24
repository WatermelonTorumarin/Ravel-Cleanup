using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using RavelCleanup.Nucleo;
using Microsoft.Win32;
namespace RavelCleanup.Coleta;

public static class Processador
{
    public static object? Cpuid()
    {
        if (!X86Base.IsSupported) return null;
        var (max, b, c, d) = X86Base.CpuId(0, 0);
        var fab = Ascii(b, d, c);
        var (a1, b1, c1, d1) = X86Base.CpuId(1, 0);
        int fb = (a1 >> 8) & 15, mb = (a1 >> 4) & 15, ef = (a1 >> 20) & 255, em = (a1 >> 16) & 15;
        int familia = fb == 15 ? fb + ef : fb, modelo = fb is 6 or 15 ? (em << 4) | mb : mb;
        var (_, b7, c7, d7) = max >= 7 ? X86Base.CpuId(7, 0) : default;
        var maxExt = (uint)X86Base.CpuId(unchecked((int)0x80000000), 0).Eax;
        var (_, _, ce, de) = maxExt >= 0x80000001 ? X86Base.CpuId(unchecked((int)0x80000001), 0) : default;
        var ins = new List<string>();
        void I(int reg, int bit, string n) { if ((reg >> bit & 1) != 0) ins.Add(n); }
        I(d1, 23, "MMX"); I(d1, 25, "SSE"); I(d1, 26, "SSE2"); I(c1, 0, "SSE3"); I(c1, 9, "SSSE3"); I(c1, 19, "SSE4.1"); I(c1, 20, "SSE4.2"); I(ce, 6, "SSE4A");
        I(de, 29, "x86-64"); I(c1, 5, "VT-x"); I(ce, 2, "AMD-V"); I(c1, 25, "AES"); I(c1, 28, "AVX"); I(b7, 5, "AVX2"); I(b7, 16, "AVX512F"); I(c1, 12, "FMA3"); I(b7, 29, "SHA");
        I(c1, 1, "PCLMULQDQ"); I(c1, 29, "F16C"); I(b7, 3, "BMI1"); I(b7, 8, "BMI2"); I(c1, 30, "RDRAND"); I(d7, 24, "AMX-TILE");
        var nome = new StringBuilder();
        if (maxExt >= 0x80000004) for (uint f = 0x80000002; f <= 0x80000004; f++) { var r = X86Base.CpuId((int)f, 0); nome.Append(Ascii(r.Eax, r.Ebx, r.Ecx, r.Edx)); }
        var caches = new List<object>();
        int folha = fab == "AuthenticAMD" ? unchecked((int)0x8000001D) : 4;
        if (folha == 4 ? max >= 4 : maxExt >= 0x8000001D)
            for (int i = 0; i < 8; i++)
            {
                var (ea, eb, ec, _) = X86Base.CpuId(folha, i); int tipo = ea & 31; if (tipo == 0) break;
                long vias = ((uint)eb >> 22) + 1, part = (eb >> 12 & 1023) + 1, linha = (eb & 4095) + 1, conj = (uint)ec + 1L;
                caches.Add(new { nivel = ea >> 5 & 7, tipo = tipo switch { 1 => "Dados", 2 => "Instruções", _ => "Unificado" }, tamanhoKB = vias * part * linha * conj / 1024, vias, linhaBytes = linha, threadsCompartilhando = (ea >> 14 & 4095) + 1 });
            }
        return new
        {
            fabricante = fab, especificacao = nome.ToString().Replace("\0", "").Trim(), familia = $"{familia:X}", modelo = $"{modelo:X}", stepping = $"{a1 & 15:X}",
            familiaBase = $"{fb:X}", familiaEstendida = $"{ef:X}", modeloEstendido = $"{em:X}", codinomeInferido = Codinome(fab, familia, modelo, a1 & 15),
            instrucoes = ins, cachesPorNucleo = caches, maquinaVirtualOuHypervisor = (c1 >> 31 & 1) != 0
        };
    }
    static string Ascii(params int[] r) => Encoding.ASCII.GetString(MemoryMarshal.AsBytes<int>(r));

    static string? Codinome(string fab, int f, int m, int st) => (fab, f) switch
    {
        ("GenuineIntel", 6) => m switch
        {
            0x2A => "Sandy Bridge", 0x3A => "Ivy Bridge", 0x3C or 0x45 or 0x46 => "Haswell", 0x3D or 0x47 => "Broadwell", 0x4E or 0x5E => "Skylake",
            0x55 => "Skylake-SP / Cascade Lake", 0x8E => st >= 10 ? "Kaby Lake R / Whiskey / Comet Lake-U" : "Kaby Lake-U", 0x9E => st >= 10 ? "Coffee Lake" : "Kaby Lake", 0xA5 => "Comet Lake", 0xA6 => "Comet Lake-U",
            0x7E => "Ice Lake", 0x8C or 0x8D => "Tiger Lake", 0xA7 => "Rocket Lake", 0x97 or 0x9A => "Alder Lake", 0xBE => "Alder Lake-N", 0xB7 or 0xBA or 0xBF => "Raptor Lake",
            0xAA or 0xAC => "Meteor Lake", 0xBD => "Lunar Lake", 0xC5 or 0xC6 => "Arrow Lake", 0x5C => "Apollo Lake", 0x7A => "Gemini Lake", 0x9C => "Jasper Lake", _ => null
        },
        ("AuthenticAMD", 0x17) => m switch { 0x01 => "Zen", 0x08 => "Zen+", 0x11 => "Raven Ridge", 0x18 => "Picasso", 0x20 => "Dali", 0x31 => "Zen 2 (Threadripper/EPYC)", 0x60 => "Renoir", 0x68 => "Lucienne", 0x71 => "Matisse", 0xA0 => "Mendocino", _ => "Zen/Zen 2" },
        ("AuthenticAMD", 0x19) => m switch { 0x21 => "Vermeer", 0x44 => "Rembrandt", 0x50 => "Cezanne", 0x61 => "Raphael", 0x74 or 0x75 or 0x78 => "Phoenix / Hawk Point", _ => "Zen 3/Zen 4" },
        ("AuthenticAMD", 0x1A) => "Zen 5", _ => null
    };

    [DllImport("kernel32", SetLastError = true)] static extern bool GetSystemTimes(out long ocioso, out long kernel, out long usuario);
    /// <summary>Uso total entre duas fotos; o tempo de kernel já inclui o ocioso.</summary>
    static Func<double> IniciarUso() { GetSystemTimes(out var o, out var k, out var u); return () => { GetSystemTimes(out var o2, out var k2, out var u2); double t = k2 - k + (u2 - u); return t <= 0 ? 0 : Math.Clamp(100 * (1 - (o2 - o) / t), 0, 100); }; }

    public record Desempenho(double Uso, double? PctDesempenho, double? Mhz, double? LimitePct, bool LimitadoAgora);
    /// <summary>Clock efetivo sem driver: clock base × % de desempenho do contador do Windows.</summary>
    public static Desempenho? MedirDesempenho()
    {
        var l = Wmi.Consultar("SELECT Name,PercentProcessorTime,PercentProcessorPerformance,ProcessorFrequency,PercentPerformanceLimit,PerformanceLimitFlags FROM Win32_PerfFormattedData_Counters_ProcessorInformation WHERE Name='_Total'", segundos: 8).FirstOrDefault();
        if (l == null) return null;
        double? perf = l.Num("PercentProcessorPerformance"), f = l.Num("ProcessorFrequency");
        return new(l.Num("PercentProcessorTime") ?? 0, perf, perf * f / 100, l.Num("PercentPerformanceLimit"), l.Num("PerformanceLimitFlags") > 0);
    }

    public static async Task<List<object>> TopProcessos(bool memoria, CancellationToken ct)
    {
        static Dictionary<int, (string N, double Cpu, long Mem)> Foto()
        {
            var d = new Dictionary<int, (string, double, long)>();
            foreach (var p in Process.GetProcesses()) using (p) { if (p.Id == 0) continue; double c = 0; try { c = p.TotalProcessorTime.TotalMilliseconds; } catch { } try { d[p.Id] = (p.ProcessName, c, p.WorkingSet64); } catch { } }
            return d;
        }
        var a = Foto(); var sw = Stopwatch.StartNew();
        if (!memoria) await Task.Delay(1500, ct);
        var b = memoria ? a : Foto(); var ms = Math.Max(1, sw.Elapsed.TotalMilliseconds) * Environment.ProcessorCount;
        return b.GroupBy(x => x.Value.N).Select(g => new
        {
            nome = g.Key, instancias = g.Count(), memoriaMB = g.Sum(x => x.Value.Mem) >> 20,
            cpuPct = memoria ? (double?)null : Math.Round(g.Sum(x => a.TryGetValue(x.Key, out var v) && v.N == x.Value.N ? x.Value.Cpu - v.Cpu : 0) / ms * 100, 1)
        }).OrderByDescending(x => memoria ? x.memoriaMB : x.cpuPct).Take(8).Cast<object>().ToList();
    }

    public static async Task<Resultado> Diagnosticar(Sensores sensores, DriverTemporario drv, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "processador" };
        p.Etapa("Identificando o processador", 5);
        r.Dados["cpuid"] = Cpuid();
        var w = Wmi.Tentar(r, "Dados do processador", "SELECT Name,Manufacturer,SocketDesignation,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed,ExtClock,VirtualizationFirmwareEnabled,Status FROM Win32_Processor");
        var c = w.FirstOrDefault();
        using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            r.Dados["microcodigo"] = k?.GetValue("Update Revision") is byte[] { Length: >= 4 } u ? $"0x{(u.Length >= 8 ? Math.Max(BitConverter.ToUInt32(u, 4), BitConverter.ToUInt32(u, 0)) : BitConverter.ToUInt32(u, 0)):X}" : null;
        r.Dados["windows"] = new { nome = c?.Texto("Name"), soquete = c?.Texto("SocketDesignation"), processadoresFisicos = w.Count, nucleos = w.Sum(x => x.Num("NumberOfCores") ?? 0), threads = w.Sum(x => x.Num("NumberOfLogicalProcessors") ?? 0), clockBaseMhz = c?.Num("MaxClockSpeed"), virtualizacaoNaBios = c?["VirtualizationFirmwareEnabled"] };
        p.Etapa("Medindo uso e clock", 25);
        var medir = IniciarUso(); var top = TopProcessos(false, ct); var desemp = new List<Desempenho>();
        for (int i = 0; i < 3; i++) { ct.ThrowIfCancellationRequested(); try { if (MedirDesempenho() is { } d) desemp.Add(d); } catch (Exception e) { r.Limitacoes.Add("Contadores de desempenho: " + e.Message.Trim()); break; } await Task.Delay(500, ct); }
        r.Dados["processosMaisPesados"] = await top; double? uso = Math.Round(medir(), 1);
        p.Etapa("Lendo temperaturas, tensão e consumo", 60);
        IReadOnlyList<Leitura> l = []; for (int i = 0; i < 3; i++) { l = sensores.Ler(); await Task.Delay(450, ct); }
        r.Dados["sensores"] = l.Where(s => s.TipoHardware == "Cpu").ToList();
        double? temp = Sensores.TempCpu(l), tj = Sensores.TjMax(l); double? mhz = desemp.LastOrDefault()?.Mhz;
        r.Destaques["nome"] = c?.Texto("Name"); r.Destaques["temperaturaC"] = temp; r.Destaques["temperaturaMaximaC"] = tj; r.Destaques["usoPct"] = uso; r.Destaques["clockMhz"] = mhz is { } m ? Math.Round(m) : null; r.Destaques["consumoW"] = l.FirstOrDefault(s => s is { TipoHardware: "Cpu", Tipo: "Power" } && s.Nome.Contains("Package"))?.Valor;
        p.Etapa("Avaliando", 90);
        if (temp is { } t)
        {
            var limite = tj ?? 95;
            if (t >= limite - 5) r.Achar("cpu-temp-critica", Estado.Critico, "Processador superaquecendo", $"{t:0} °C, com limite de {limite:0} °C.", "Desligar, limpar o cooler, trocar a pasta térmica e conferir se a ventoinha gira.");
            else if (t >= limite - 15) r.Achar("cpu-temp-alta", Estado.Atencao, "Temperatura do processador alta", $"{t:0} °C, com limite de {limite:0} °C.", "Limpar o cooler e as entradas de ar; rodar o teste de carga para confirmar.");
            else if (uso < 25 && t >= 70) r.Achar("cpu-quente-ocioso", Estado.Atencao, "Processador quente mesmo sem carga", $"{t:0} °C com {uso:0}% de uso.", "Provável problema de refrigeração: poeira, pasta térmica ou ventoinha.");
        }
        else r.Limitacoes.Add("Temperatura indisponível (driver: " + drv.Situacao + ").");
        if (uso >= 90) r.Achar("cpu-uso-alto", Estado.Atencao, "Processador no limite de uso", $"{uso:0}% de uso durante a medição.", "Ver os processos mais pesados na lista.");
        if (desemp.Count > 0 && desemp.All(x => x.LimitadoAgora && x.LimitePct < 90)) r.Achar("cpu-limitado", Estado.Atencao, "Processador com desempenho limitado", $"O Windows informa limite de {desemp.Average(x => x.LimitePct):0}% do desempenho.", "Conferir plano de energia, carregador (notebook) e temperatura.", "plano-energia-equilibrado");
        return r.Concluir(temp != null && uso != null, $"Funcionando normalmente: {temp:0} °C e {uso:0}% de uso.");
    }
}
