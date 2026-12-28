using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;
using RavelCleanup.Coleta;
using RavelCleanup.Nucleo;
namespace RavelCleanup.Reparos;

/// <summary>Ações que só leem ou abrem algo para o técnico.</summary>
public static class Consultas
{
    static readonly Dictionary<uint, string> Codigos = new()
    {
        [0x0A] = "driver acessou memória proibida. Suspeitos: driver instalado há pouco ou memória", [0x19] = "memória do sistema corrompida. Suspeitos: driver ou módulo de memória", [0x1A] = "erro no gerenciamento de memória. Teste os módulos de memória",
        [0x1E] = "erro não tratado de um driver ou do Windows", [0x24] = "falha no sistema de arquivos NTFS. Verifique o disco", [0x3B] = "erro num serviço do sistema. Suspeitos: driver de vídeo ou arquivo do Windows",
        [0x50] = "endereço de memória inválido. Suspeitos: memória, driver ou antivírus", [0x7A] = "o Windows não conseguiu ler dados do disco. Confira o disco e o cabo", [0x7B] = "o Windows não achou o disco de inicialização. Confira disco, cabo e modo SATA na BIOS",
        [0x7E] = "erro num driver durante a inicialização", [0x7F] = "falha de processador, memória ou superaquecimento", [0x9F] = "driver travou ao dormir ou acordar. Suspeitos: rede, vídeo ou USB", [0xA0] = "falha de energia ao dormir ou acordar",
        [0xC2] = "driver usou a memória de forma errada", [0xC4] = "o verificador de drivers achou um driver com defeito", [0xC5] = "driver corrompeu a memória do sistema", [0xD1] = "driver acessou memória proibida. O mais comum é o de rede",
        [0xEF] = "um processo essencial do Windows caiu. Verifique o disco e repare o Windows", [0xF4] = "um processo essencial parou, muitas vezes porque o disco sumiu. Confira disco e cabo", [0xFC] = "driver tentou executar memória proibida",
        [0x101] = "um núcleo do processador parou de responder. Suspeitos: overclock, aquecimento ou processador", [0x109] = "o núcleo do Windows foi alterado. Suspeitos: driver ou memória", [0x113] = "falha no driver de vídeo", [0x116] = "a placa de vídeo parou de responder. Reinstale o driver e confira a temperatura",
        [0x119] = "falha no driver de vídeo", [0x124] = "erro de hardware informado pelo processador. Suspeitos: processador, memória, fonte ou aquecimento", [0x133] = "um driver demorou demais. Suspeitos: disco, SSD com firmware antigo ou rede", [0x139] = "o Windows achou uma estrutura corrompida. Suspeitos: driver ou memória",
        [0x13A] = "memória do sistema corrompida por um driver", [0x154] = "falha ao ler memória compactada. Confira o disco e a memória", [0x1000007E] = "erro num driver durante a inicialização", [0xC000021A] = "o Windows não conseguiu iniciar um processo essencial. Repare o Windows",
    };
    public static string Explicar(uint c) => Codigos.TryGetValue(c, out var t) ? t : "código menos comum. Veja se apareceu depois de instalar um programa, driver ou peça";
    public static Task<Saida> TelaAzul(Contexto c)
    {
        using var rd = new EventLogReader(new EventLogQuery("System", PathType.LogName, "*[System[Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] and EventID=1001]]") { ReverseDirection = true });
        var l = new List<(uint C, DateTime? Q)>();
        for (int n = 0; n < 20 && rd.ReadEvent(TimeSpan.FromSeconds(5)) is { } e; n++) using (e)
            if (Regex.Match(e.Properties.Count > 0 ? Convert.ToString(e.Properties[0].Value) ?? "" : "", "0x([0-9a-fA-F]+)") is { Success: true } m && uint.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, null, out var v)) l.Add((v, e.TimeCreated));
        if (l.Count == 0) return Task.FromResult(new Saida(true, "O Windows não guardou o código da tela azul.", Fez: false));
        var u = l[0]; int iguais = l.Count(x => x.C == u.C);
        return Task.FromResult(new Saida(true, $"Código 0x{u.C:X}, em {u.Q:dd/MM/yyyy HH:mm}: {Explicar(u.C)}." + (l.Count == 1 ? "" : iguais == l.Count ? $" As {l.Count} telas azuis registradas têm o mesmo código." : $" Há outros códigos nas {l.Count} registradas: códigos variados costumam indicar memória ou fonte."), Dados: l.Select(x => new { codigo = $"0x{x.C:X}", quando = x.Q, significado = Explicar(x.C) }).ToList()));
    }

    static string? AcharGrBkp()
    {
        var aqui = Path.GetPathRoot(Ambiente.Raiz);
        foreach (var r in DriveInfo.GetDrives().Where(d => { try { return d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable; } catch (IOException) { return false; } }).Select(d => d.Name).OrderByDescending(n => n == aqui))
            foreach (var p in new[] { @"a. GR-BKP\GRBKP.exe", @"GR-BKP\GRBKP.exe", @"GRBKP\GRBKP.exe" }) if (File.Exists(r + p)) return r + p;
        return null;
    }
    public static Task<Saida> GrBkp(Contexto c)
    {
        var e = AcharGrBkp(); if (e == null) return Task.FromResult(new Saida(false, "O GR BKP não está em nenhum disco conectado. Copie os arquivos importantes à mão antes de mexer no disco."));
        if (!c.Simular) Process.Start(new ProcessStartInfo(e) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(e) })?.Dispose();
        return Task.FromResult(new Saida(true, c.Simular ? "Simulação: abriria " + e : "GR BKP aberto. Faça o backup por ele."));
    }
    public static Task<Saida> Seguranca(Contexto c) { if (!c.Simular) Janela.AbrirComoUsuario("windowsdefender:"); return Task.FromResult(new Saida(true, c.Simular ? "Simulação: abriria a Segurança do Windows" : "Segurança do Windows aberta.")); }

    static readonly (string Nome, string Site)[] Sites =
    [
        ("dell", "https://www.dell.com/support/home"), ("hewlett", "https://support.hp.com/br-pt/drivers"), ("hp", "https://support.hp.com/br-pt/drivers"), ("lenovo", "https://support.lenovo.com/br/pt"), ("acer", "https://www.acer.com/br-pt/support"), ("asus", "https://www.asus.com/br/support"),
        ("gigabyte", "https://www.gigabyte.com/br/Support"), ("micro-star", "https://br.msi.com/support"), ("msi", "https://br.msi.com/support"), ("asrock", "https://www.asrock.com/support/index.br.asp"), ("samsung", "https://www.samsung.com/br/support"), ("positivo", "https://www.meupositivo.com.br"),
        ("nvidia", "https://www.nvidia.com/pt-br/drivers"), ("advanced micro", "https://www.amd.com/pt/support"), ("amd", "https://www.amd.com/pt/support"), ("intel", "https://www.intel.com.br/content/www/br/pt/download-center/home.html"),
        ("kingston", "https://www.kingston.com/br/support"), ("western digital", "https://support-br.wd.com"), ("wdc", "https://support-br.wd.com"), ("wd", "https://support-br.wd.com"), ("crucial", "https://www.crucial.com/support"), ("ct", "https://www.crucial.com/support"), ("seagate", "https://www.seagate.com/br/pt/support"),
    ];
    /// <summary>Página geral de suporte: o número de série não vai no endereço.</summary>
    public static Task<Saida> Fabricante(Contexto c)
    {
        var comp = c.Achado?.Componente; string? nome = null, chave = c.Achado?.Chave;
        if (comp == "video" || chave?.StartsWith("evt-driver-de-video") == true) nome = Wmi.Consultar("SELECT AdapterCompatibility,PNPDeviceID FROM Win32_VideoController").Select(x => x.Texto("PNPDeviceID") is { } i && i.Contains("VEN_10DE") ? "NVIDIA" : i2(x) ?? x.Texto("AdapterCompatibility")).FirstOrDefault(x => x != null);
        else if (chave?.StartsWith("evt-ssd-nvme") == true) nome = Wmi.Consultar("SELECT FriendlyName FROM MSFT_PhysicalDisk WHERE BusType=17", @"root\Microsoft\Windows\Storage").FirstOrDefault()?.Texto("FriendlyName");
        else if (chave?.StartsWith("evt-disco-parou-de-responder-intel") == true) nome = "Intel";
        static string? i2(LinhaWmi x) => x.Texto("PNPDeviceID") is not { } i ? null : i.Contains("VEN_1002") ? "AMD" : i.Contains("VEN_8086") ? "Intel" : null;
        // Computador de marca: o driver certo é o do fabricante do computador; montado, o da placa-mãe.
        nome ??= Wmi.Consultar("SELECT Manufacturer FROM Win32_ComputerSystem").FirstOrDefault()?.Texto("Manufacturer");
        var s = Sites.FirstOrDefault(x => nome?.StartsWith(x.Nome, StringComparison.OrdinalIgnoreCase) == true);
        if (s.Site == null) { nome = Wmi.Consultar("SELECT Manufacturer FROM Win32_BaseBoard").FirstOrDefault()?.Texto("Manufacturer"); s = Sites.FirstOrDefault(x => nome?.StartsWith(x.Nome, StringComparison.OrdinalIgnoreCase) == true); }
        if (s.Site == null) return Task.FromResult(new Saida(false, $"Não conheço o site de suporte de {nome ?? "um fabricante não informado"}. Procure pelo modelo do computador."));
        if (!c.Simular) Janela.AbrirComoUsuario(s.Site);
        return Task.FromResult(new Saida(true, (c.Simular ? "Simulação: abriria " : "Site aberto: ") + s.Site));
    }
}
