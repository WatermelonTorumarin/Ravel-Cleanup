using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using RavelCleanup.Nucleo;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
namespace RavelCleanup.Coleta;

public record Leitura(string Id, string Hardware, string TipoHardware, string Nome, string Tipo, string Unidade,
    double? Valor, double? Min, double? Max, double? Media);

/// <summary>Instala o PawnIO (driver assinado) só durante a sessão e o remove ao sair, se foi este programa que o instalou.</summary>
public sealed class DriverTemporario(ILogger<DriverTemporario> log)
{
    const string Sha256Esperado = "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032";
    static string Instalador => Path.Combine(AppContext.BaseDirectory, "drivers", "PawnIO_setup.exe");
    static string Marcador => Path.Combine(Ambiente.PastaLogs, "driver-temporario.marcador");
    public string Situacao { get; private set; } = "nao-iniciado";
    public bool Disponivel { get; private set; }

    static bool Instalado()
    {
        foreach (var v in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, v);
            using var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
            if (k != null) return true;
        }
        return false;
    }

    public void Preparar()
    {
        try
        {
            if (!Ambiente.Admin) { Situacao = "sem-administrador"; return; }
            if (!Environment.Is64BitOperatingSystem) { Situacao = "nao-suportado-em-32-bits"; return; }
            if (Instalado()) { Disponivel = true; if (File.Exists(Marcador)) { Situacao = "instalado-temporariamente"; IniciarVigia(); } else Situacao = "ja-existia-na-maquina"; return; }
            File.WriteAllText(Marcador, DateTimeOffset.Now.ToString("o"));
            var cod = Executar("-install");
            Disponivel = Instalado();
            if (Disponivel) IniciarVigia(); else File.Delete(Marcador);
            Situacao = Disponivel ? "instalado-temporariamente" : $"falha-ao-instalar (código {cod})";
        }
        catch (Exception e) { log.LogError(e, "Driver"); Situacao = "falha-ao-instalar: " + e.Message; }
    }

    /// <summary>
    /// O Windows veta a remoção enquanto este processo tiver o driver aberto (PNP_VetoOutstandingOpen).
    /// Por isso quem remove é um segundo processo, que espera este sair, mesmo que ele trave ou seja encerrado à força.
    /// </summary>
    static void IniciarVigia()
    {
        var exe = Environment.ProcessPath!; var a = new List<string>();
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) a.Add(Path.Combine(AppContext.BaseDirectory, "Ravel-Cleanup.dll"));
        a.Add("--vigia-driver"); a.Add(Environment.ProcessId.ToString());
        // UseShellExecute separa o vigia do console: fechar a janela não o derruba junto.
        using var p = Process.Start(new ProcessStartInfo(exe, a) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
    }
    public static int Vigiar(int pid, ILogger<DriverTemporario> log)
    {
        try { using var p = Process.GetProcessById(pid); p.WaitForExit(); } catch (ArgumentException) { }
        Thread.Sleep(500); new DriverTemporario(log).Remover(); return File.Exists(Marcador) ? 1 : 0;
    }

    void Remover()
    {
        if (!File.Exists(Marcador)) return;
        try
        {
            var cod = Instalado() ? Executar("-uninstall") : 0;
            if (Instalado()) { log.LogWarning("PawnIO não foi removido (código {C}); nova tentativa na próxima execução.", cod); return; }
            File.Delete(Marcador); log.LogInformation("Driver temporário removido.");
        }
        catch (Exception e) { log.LogError(e, "Remoção do driver"); }
    }

    static int Executar(string acao)
    {
        // Mantém o arquivo aberto (sem permitir escrita) entre a conferência do hash e a execução.
        using var f = new FileStream(Instalador, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (!Convert.ToHexStringLower(SHA256.HashData(f)).Equals(Sha256Esperado)) throw new InvalidOperationException("Instalador do driver não confere com o hash esperado; não foi executado.");
        using var p = Process.Start(new ProcessStartInfo(Instalador, [acao, "-silent"]) { UseShellExecute = false, CreateNoWindow = true })!;
        if (!p.WaitForExit(30_000)) { try { p.Kill(true); } catch { } throw new TimeoutException("O instalador do driver não terminou em 30 s."); }
        return p.ExitCode;
    }
}

public sealed class Sensores(DriverTemporario driver, ILogger<Sensores> log) : IDisposable
{
    readonly Lock _trava = new();
    readonly Dictionary<string, (double Soma, long N)> _media = new();
    Computer? _pc; IReadOnlyList<Leitura> _ultimas = []; long _tick; StreamWriter? _csv; Timer? _relogio; bool _fechado;
    public string? ArquivoGravacao { get; private set; }
    public string? Erro { get; private set; }

    /// <summary>Lê todos os sensores. Reaproveita leituras com menos de 400 ms.</summary>
    public IReadOnlyList<Leitura> Ler()
    {
        lock (_trava)
        {
            if (_fechado) return _ultimas;
            if (_pc == null)
            {
                driver.Preparar(); // precisa vir antes do primeiro uso da biblioteca
                try
                {
                    _pc = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true, IsMotherboardEnabled = true, IsBatteryEnabled = true, IsControllerEnabled = true };
                    _pc.Open();
                }
                catch (Exception e) { Erro = e.Message; log.LogError(e, "Abertura dos sensores"); }
            }
            if (Environment.TickCount64 - _tick < 400 && _ultimas.Count > 0) return _ultimas;
            var l = new List<Leitura>();
            foreach (var h in _pc?.Hardware ?? []) Visitar(h, l);
            _ultimas = l; _tick = Environment.TickCount64;
            Gravar(l);
            return l;
        }
    }

    void Visitar(IHardware h, List<Leitura> l)
    {
        try { h.Update(); } catch (Exception e) { log.LogDebug(e, "Sensor {H}", h.Name); }
        foreach (var s in h.Sensors)
        {
            var id = s.Identifier.ToString(); double? v = s.Value is { } f && float.IsFinite(f) ? Math.Round(f, 3) : null;
            // Zero em temperatura/tensão significa "não lido", não zero de verdade.
            if (v == 0 && s.SensorType is SensorType.Temperature or SensorType.Voltage && v == 0) v = null;
            if (v is { } x) { var a = _media.GetValueOrDefault(id); _media[id] = (a.Soma + x, a.N + 1); }
            var m = _media.GetValueOrDefault(id);
            l.Add(new(id, h.Name, h.HardwareType.ToString(), s.Name, s.SensorType.ToString(), Unidade(s.SensorType), v,
                v == null ? null : s.Min, v == null ? null : s.Max, m.N > 0 ? Math.Round(m.Soma / m.N, 2) : null));
        }
        foreach (var sub in h.SubHardware) Visitar(sub, l);
    }

    static string Unidade(SensorType t) => t switch
    {
        SensorType.Temperature => "°C", SensorType.Voltage => "V", SensorType.Clock => "MHz", SensorType.Load or SensorType.Control or SensorType.Level => "%",
        SensorType.Fan => "RPM", SensorType.Power => "W", SensorType.Data => "GB", SensorType.SmallData => "MB", SensorType.Throughput => "B/s",
        SensorType.Current => "A", SensorType.Energy => "mWh", SensorType.Timing => "ns", _ => ""
    };

    public string IniciarGravacao()
    {
        lock (_trava)
        {
            if (_csv != null) return ArquivoGravacao!;
            var nome = $"sensores-{DateTime.Now:yyyyMMdd-HHmmss}.csv";
            _csv = new StreamWriter(Path.Combine(Ambiente.PastaLogs, nome), false, new System.Text.UTF8Encoding(true)) { AutoFlush = true };
            _csv.WriteLine("dataHora;hardware;sensor;tipo;valor;unidade"); ArquivoGravacao = nome;
            // Grava sozinho: não depende de haver uma tela lendo os sensores.
            _relogio = new Timer(_ => { try { Ler(); } catch (Exception e) { log.LogError(e, "Gravação CSV"); } }, null, 0, 1000);
            return ArquivoGravacao;
        }
    }
    public string? PararGravacao() { lock (_trava) { _relogio?.Dispose(); _relogio = null; _csv?.Dispose(); _csv = null; var a = ArquivoGravacao; ArquivoGravacao = null; return a; } }
    void Gravar(List<Leitura> l)
    {
        if (_csv == null) return;
        try { foreach (var s in l) if (s.Valor is { } v) _csv.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff};{s.Hardware};{s.Nome};{s.Tipo};{v.ToString(CultureInfo.GetCultureInfo("pt-BR"))};{s.Unidade}"); }
        catch (IOException e) { log.LogError(e, "Gravação CSV"); _relogio?.Dispose(); _relogio = null; try { _csv.Dispose(); } catch (IOException) { } _csv = null; ArquivoGravacao = null; }
    }

    /// <summary>Temperatura do processador: pacote/Tctl quando existe; senão, o núcleo mais quente.</summary>
    public static double? TempCpu(IReadOnlyList<Leitura> l)
    {
        var t = l.Where(s => s is { TipoHardware: "Cpu", Tipo: "Temperature", Valor: not null } && !s.Nome.Contains("Distance")).ToList();
        return t.FirstOrDefault(s => s.Nome.Contains("Package") || s.Nome.Contains("Tctl") || s.Nome.Contains("Tdie"))?.Valor ?? (t.Count > 0 ? t.Max(s => s.Valor) : null);
    }
    /// <summary>TjMax = temperatura do núcleo + distância até TjMax (só Intel informa).</summary>
    public static double? TjMax(IReadOnlyList<Leitura> l)
    {
        foreach (var d in l.Where(s => s is { TipoHardware: "Cpu", Tipo: "Temperature", Valor: not null } && s.Nome.EndsWith("Distance to TjMax")))
            if (l.FirstOrDefault(s => s.Hardware == d.Hardware && s.Tipo == "Temperature" && s.Nome == d.Nome.Replace(" Distance to TjMax", ""))?.Valor is { } t) return Math.Round(t + d.Valor!.Value);
        return null;
    }

    public void Dispose()
    {
        lock (_trava) { if (_fechado) return; _fechado = true; _relogio?.Dispose(); _csv?.Dispose(); _csv = null; try { _pc?.Close(); } catch { } }
    }
}
