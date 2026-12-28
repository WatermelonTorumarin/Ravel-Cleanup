using System.Text.Json;
using RavelCleanup.Nucleo;
using DiskInfoToolkit;
using DiskInfoToolkit.Devices;
using DiskInfoToolkit.Smart;
namespace RavelCleanup.Coleta;

public record PontoHistorico(DateTimeOffset Quando, string Serie, string? Modelo, double? VidaPct, double? TempC, double? Horas, double? GravadoGB, double? Realocados, double? Pendentes, double? Incorrigiveis, double? ErrosMidia, double? ErrosCrc = null);

/// <summary>S.M.A.R.T. via DiskInfoToolkit (port do CrystalDiskInfo) com alternativa pela API de armazenamento do Windows.</summary>
public static class Armazenamento
{
    static readonly Lock Trava = new();
    static string ArqHist => Path.Combine(Ambiente.PastaLogs, "historico-discos.jsonl");
    public static List<PontoHistorico> Historico()
    {
        if (!File.Exists(ArqHist)) return [];
        var l = new List<PontoHistorico>();
        foreach (var s in File.ReadLines(ArqHist)) try { if (JsonSerializer.Deserialize<PontoHistorico>(s) is { } p) l.Add(p); } catch (JsonException) { }
        return l;
    }

    /// <summary>Letras das partições de um disco físico, como "C: D:".</summary>
    public static string Letras(string disco)
    {
        try { return string.Join(" ", Wmi.Consultar($"SELECT DriveLetter FROM MSFT_Partition WHERE DiskNumber={int.Parse(disco)}", @"root\Microsoft\Windows\Storage").Select(x => x["DriveLetter"] switch { char c => c, { } o => (char)Convert.ToUInt16(o), _ => '\0' }).Where(char.IsAsciiLetter).Distinct().Select(c => c + ":")); }
        catch (Exception e) when (e is System.Management.ManagementException or FormatException) { return ""; }
    }
    /// <summary>Letras do disco que tinha este número naquele momento. Vazio se não der para confirmar que ainda é o mesmo.</summary>
    public static string LetrasEm(string disco, DateTime? quando)
    {
        try
        {
            var d = Wmi.Consultar($"SELECT BusType FROM MSFT_Disk WHERE Number={int.Parse(disco)}", @"root\Microsoft\Windows\Storage").FirstOrDefault(); if (d == null) return "";
            bool externo = d.Num("BusType") is 4 or 7 or 12 or 13; DateTime? data = null;
            try
            {
                if (Wmi.Consultar($"SELECT PNPDeviceID FROM Win32_DiskDrive WHERE Index={int.Parse(disco)}").FirstOrDefault()?.Texto("PNPDeviceID") is { } id)
                {
                    using var o = new System.Management.ManagementObject($"Win32_PnPEntity.DeviceID='{id.Replace(@"\", @"\\").Replace("'", @"\'")}'"); using var q = o.GetMethodParameters("GetDeviceProperties"); q["devicePropertyKeys"] = new[] { externo ? "DEVPKEY_Device_LastArrivalDate" : "DEVPKEY_Device_FirstInstallDate" };
                    using var s = o.InvokeMethod("GetDeviceProperties", q, null); if ((s["deviceProperties"] as System.Management.ManagementBaseObject[])?.FirstOrDefault()?["Data"] is string t) data = System.Management.ManagementDateTimeConverter.ToDateTime(t);
                }
            }
            catch (Exception e) when (e is System.Management.ManagementException or System.Runtime.InteropServices.COMException or ArgumentException) { }
            return MesmoDisco(externo, data, quando) ? Letras(disco) : "";
        }
        catch (Exception e) when (e is System.Management.ManagementException or FormatException) { return ""; }
    }
    /// <summary>Disco externo muda de número a cada conexão: só vale se já estava ligado no evento. O interno vale, a não ser que tenha sido instalado depois.</summary>
    internal static bool MesmoDisco(bool externo, DateTime? desde, DateTime? evento) => externo ? desde <= evento : !(desde > evento);

    public static Resultado Diagnosticar(IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "armazenamento" };
        p.Etapa("Procurando discos", 5);
        var fisicos = Wmi.Tentar(r, "Discos (Windows)", "SELECT * FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage");
        var contad = Ambiente.Admin ? Wmi.Tentar(r, "Contadores de confiabilidade", "SELECT * FROM MSFT_StorageReliabilityCounter", @"root\Microsoft\Windows\Storage") : [];
        // Associação letra→disco do próprio Windows: unidades virtuais (Google Drive) enganam a leitura por volume.
        var partes = Wmi.Tentar(r, "Partições", "SELECT DiskNumber,DriveLetter FROM MSFT_Partition", @"root\Microsoft\Windows\Storage");
        static char Letra(LinhaWmi x) => x["DriveLetter"] switch { char c => c, { } o => (char)Convert.ToUInt16(o), _ => '\0' };
        var letraApp = Path.GetPathRoot(Ambiente.Raiz)?[0];
        var discos = new List<object>(); var pontos = new List<PontoHistorico>(); var antigo = Historico(); int lidos = 0; bool faltou = false; double? tempMax = null, vidaMin = null;
        List<StorageDevice> lista = [];
        lock (Trava) { try { lista = Storage.GetDisks().Where(d => !d.IsFiltered).ToList(); } catch (Exception e) { r.Limitacoes.Add("Leitura S.M.A.R.T.: " + e.Message); } }
        int i = 0;
        foreach (var s in lista.OrderBy(x => x.StorageDeviceNumber ?? 999))
        {
            ct.ThrowIfCancellationRequested();
            var num = s.StorageDeviceNumber?.ToString() ?? "?"; var modelo = s.ProductName is { Length: > 0 } pn ? pn.Trim() : s.DisplayName.Trim();
            p.Etapa("Lendo " + modelo, 15 + 60.0 * i++ / lista.Count);
            var atr = s.SmartAttributes; bool nvme = s.SmartAttributeProfile == SmartAttributeProfile.NVMe, temSmart = atr.Count > 0;
            double? Bruto(byte id) => atr.FirstOrDefault(a => a.ID == id) is { } a ? a.RawValue : null;
            // Fabricantes empacotam outros contadores nos bytes altos; o CrystalDiskInfo também usa só os 16 bits baixos aqui.
            double? Baixo16(byte id) => atr.FirstOrDefault(a => a.ID == id) is { } a && (uint)(a.RawValue & 0xFFFFFFFF) != 0xFFFFFFFF ? a.RawValue & 0xFFFF : null;
            var fis = fisicos.FirstOrDefault(f => f.Texto("DeviceId") == num);
            var cont = contad.FirstOrDefault(f => f.Texto("DeviceId") == num);
            bool ssd = nvme || fis?.Num("MediaType") == 4, usb = s.IsUsbConnected;
            double? temp = s.Temperature is > 0 and < 120 and var t0 ? (double)t0 : cont?.Num("Temperature") is > 0 and < 120 and var t1 ? t1 : null;
            double? vida = ssd && s.Health is >= 0 and <= 100 and var v0 ? (double)v0 : null;
            double? horas = s.PowerOnHours is { } h0 ? h0 : cont?.Num("PowerOnHours");
            double? real = nvme ? null : Baixo16(0x05), pend = nvme ? null : Baixo16(0xC5), inc = nvme ? null : Baixo16(0xC6), crc = nvme ? null : Baixo16(0xC7), midia = nvme ? Bruto(0xED) : null, inseguros = nvme ? Bruto(0xEC) : null;
            static double? Gb(ulong? b) => b is { } x ? Math.Round(x / 1e9, 1) : null; double? grav = Gb(s.HostWrites);
            var letras = partes.Where(x => x.Texto("DiskNumber") == num && char.IsAsciiLetter(Letra(x))).Select(x => $"{Letra(x)}:").Distinct().ToList();
            bool doApp = letraApp != null && letras.Contains($"{letraApp}:");
            var saude = temSmart ? s.HealthStatus : fis?.Num("HealthStatus") switch { 1 => StorageHealthStatus.Caution, 2 => StorageHealthStatus.Bad, _ => null };
            if (temSmart && saude != null) lidos++;
            else { faltou |= !doApp && !usb && !s.IsRemovable; r.Limitacoes.Add($"{modelo}: S.M.A.R.T. não lido" + (Ambiente.Admin ? " (ponte USB ou controladora sem suporte)." : " (exige administrador).")); }
            discos.Add(new
            {
                numero = s.StorageDeviceNumber, modelo, serie = usb && !temSmart ? null : s.SerialNumber?.Trim(), firmware = s.ProductRevision?.Trim(), controladora = s.Controller?.Name, barramento = s.BusType.ToString(), nvme, ssd, usb,
                tamanhoGB = Gb(s.DiskSizeBytes), letras, removivel = s.IsRemovable, discoDoApp = doApp, velocidadeLink = s.Csmi?.NegotiatedLinkRateName is { Length: > 0 } lk ? lk : null, rotacaoRpm = fis?.Num("SpindleSpeed") is > 0 and < 100000 and var rp ? rp : (double?)null,
                saude = saude switch { StorageHealthStatus.Good => "Saudável", StorageHealthStatus.Caution or StorageHealthStatus.Warning => "Alerta", StorageHealthStatus.Bad => "Ruim", _ => "Desconhecida" }, motivoSaude = s.HealthStatusReason, vidaRestantePct = vida, temperaturaC = temp, temperaturaAvisoC = s.TemperatureWarning, temperaturaCriticaC = s.TemperatureCritical, horasLigado = horas, vezesLigado = s.PowerOnCount, lidoGB = Gb(s.HostReads), gravadoGB = grav, gravadoNandGB = Gb(s.NandWrites),
                setoresRealocados = real, setoresPendentes = pend, setoresIncorrigiveis = inc, errosDeMidia = midia, desligamentosInseguros = inseguros, errosCrcCabo = crc,
                atributos = atr.Select(a => new { id = nvme ? $"{a.ID - 0xDF:X2}" : $"{a.ID:X2}", nome = a.Name, atual = nvme ? (byte?)null : a.CurrentValue, pior = nvme ? (byte?)null : a.WorstValue, limite = nvme ? (byte?)null : a.ThresholdValue, bruto = a.RawValue, brutoHex = $"{a.RawValue:X12}" }).ToList()
            });
            r.Discos.Add(new(num, modelo, nvme, ssd, usb, s.DiskSizeBytes ?? fis?.Num("Size") ?? 0, letras.ToArray(), vida, saude switch { StorageHealthStatus.Good => "Saudável", StorageHealthStatus.Caution or StorageHealthStatus.Warning => "Alerta", StorageHealthStatus.Bad => "Ruim", _ => "Não informada" }, !ssd && (fis?.Num("MediaType") == 3 || fis?.Num("SpindleSpeed") is > 0 and < 100000)));
            if (temp > (tempMax ?? 0)) tempMax = temp; if (vida is { } vv && vv < (vidaMin ?? 101)) vidaMin = vv;
            var unidades = string.Join(" ", letras); var alvo = $"{modelo} ({unidades})"; var pre = $"disco{num}-";
            if (saude == StorageHealthStatus.Bad) r.Achar(pre + "ruim", Estado.Critico, "Disco com falha", $"{alvo}: o S.M.A.R.T. indica falha.", "Fazer backup agora e trocar o disco. Não rode CHKDSK antes do backup.", alvo: unidades);
            else if (saude is StorageHealthStatus.Caution or StorageHealthStatus.Warning) r.Achar(pre + "alerta", Estado.Atencao, "Disco em alerta", $"{alvo}: desgaste ou setores com problema.", "Conferir o backup e planejar a troca.", alvo: unidades);
            if (saude != StorageHealthStatus.Bad && ((pend ?? 0) > 0 || (inc ?? 0) > 0)) r.Achar(pre + "setores", Estado.Critico, "Setores ilegíveis no disco", $"{alvo}: {pend ?? 0} pendentes, {inc ?? 0} incorrigíveis.", "Fazer backup e trocar o disco: é causa comum de travamentos.", alvo: unidades);
            if (midia > 0) r.Achar(pre + "midia", Estado.Atencao, "Erros de mídia no SSD", $"{alvo}: {midia} erros registrados desde a fabricação.", "Fazer backup e acompanhar: se aumentar, trocar.", alvo: unidades);
            if (vida <= 10 && saude == StorageHealthStatus.Good) r.Achar(pre + "vida", Estado.Atencao, "SSD no fim da vida útil", $"{alvo}: {vida:0}% restante.", "Planejar a troca.", alvo: unidades);
            double lim = s.TemperatureWarning is > 40 and var tw ? (double)tw : nvme ? 75 : ssd ? 65 : 55;
            if (temp >= lim) r.Achar(pre + "quente", Estado.Atencao, "Disco quente", $"{alvo}: {temp:0} °C (aviso em {lim:0} °C).", "Melhorar a ventilação.", alvo: unidades);
            if (!string.IsNullOrWhiteSpace(s.SerialNumber) && temSmart)
            {
                var novo = new PontoHistorico(DateTimeOffset.Now, s.SerialNumber!.Trim(), modelo, vida, temp, horas, grav, real, pend, inc, midia, crc);
                if (antigo.LastOrDefault(a => a.Serie == novo.Serie) is { } ant)
                {
                    void Subiu(string n, double? a, double? b) { if (b > a) r.Achar(pre + "piora", Estado.Critico, "Disco piorou desde o último diagnóstico", $"{alvo}: {n} foi de {a} para {b} desde {ant.Quando:dd/MM/yyyy}.", "Fazer backup e trocar o disco.", alvo: unidades); }
                    Subiu("setores realocados", ant.Realocados, real); Subiu("setores pendentes", ant.Pendentes, pend); Subiu("erros de mídia", ant.ErrosMidia, midia);
                    if (crc > ant.ErrosCrc) r.Achar(pre + "cabo", Estado.Atencao, "Erros de cabo SATA aumentando", $"{alvo}: de {ant.ErrosCrc} para {crc} desde {ant.Quando:dd/MM/yyyy}.", "Trocar ou reencaixar o cabo SATA; costuma causar travadas.", alvo: unidades);
                }
                pontos.Add(novo);
            }
        }
        foreach (var f in fisicos.Where(f => lista.All(s => s.StorageDeviceNumber?.ToString() != f.Texto("DeviceId"))))
        {
            faltou |= f.Num("BusType") != 7;
            r.Limitacoes.Add($"{f.Texto("FriendlyName")}: detectado só pelo Windows, sem S.M.A.R.T.");
            var ruim = f.Num("HealthStatus"); var nd = f.Texto("DeviceId") ?? "?";
            r.Discos.Add(new(nd, f.Texto("FriendlyName") ?? "Disco", f.Num("BusType") == 17, f.Num("BusType") == 17 || f.Num("MediaType") == 4, f.Num("BusType") == 7, f.Num("Size") ?? 0, partes.Where(x => x.Texto("DiskNumber") == nd && char.IsAsciiLetter(Letra(x))).Select(x => $"{Letra(x)}:").Distinct().ToArray(), null, ruim switch { 0 => "Saudável", 1 => "Alerta", 2 => "Ruim", _ => "Não informada" }));
            discos.Add(new { numero = f.Num("DeviceId"), modelo = f.Texto("FriendlyName"), serie = f.Texto("SerialNumber"), tamanhoGB = Math.Round((f.Num("Size") ?? 0) / 1e9, 1), saude = ruim switch { 1 => "Alerta", 2 => "Ruim", _ => "Desconhecida" } });
            if (ruim is 1 or 2) r.Achar($"disco{f.Texto("DeviceId")}-windows", ruim == 2 ? Estado.Critico : Estado.Atencao, "Windows acusa problema no disco", $"{f.Texto("FriendlyName")}.", "Fazer backup e trocar o disco.", alvo: Letras(f.Texto("DeviceId") ?? "?"));
        }
        p.Etapa("Conferindo espaço livre", 85);
        var vols = Wmi.Tentar(r, "Volumes", "SELECT DeviceID,VolumeName,FileSystem,Size,FreeSpace,VolumeDirty FROM Win32_LogicalDisk WHERE DriveType=3").Where(v => v.Num("Size") > 0).ToList();
        r.Dados["volumes"] = vols.Select(v => new { letra = v.Texto("DeviceID"), nome = v.Texto("VolumeName"), sistema = v.Texto("FileSystem"), tamanhoGB = Math.Round(v.Num("Size")!.Value / 1e9, 1), livreGB = Math.Round((v.Num("FreeSpace") ?? 0) / 1e9, 1), livrePct = Math.Round(100 * (v.Num("FreeSpace") ?? 0) / v.Num("Size")!.Value, 1), sujo = v["VolumeDirty"] }).ToList();
        foreach (var v in vols)
        {
            var letra = v.Texto("DeviceID")!; double livre = v.Num("FreeSpace") ?? 0, pct = 100 * livre / v.Num("Size")!.Value; bool so = Ambiente.DiscoSistema.StartsWith(letra, StringComparison.OrdinalIgnoreCase);
            if (so && (livre < 5e9 || pct < 5)) r.Achar("espaco-critico", Estado.Critico, $"Disco {letra} quase cheio", $"Restam {livre / 1e9:0.#} GB ({pct:0}%).", "Limpar temporários; isso causa lentidão e falhas de atualização.", "limpar-temporarios", letra);
            else if (so && pct < 12) r.Achar("espaco-baixo", Estado.Atencao, $"Pouco espaço no disco {letra}", $"Restam {livre / 1e9:0.#} GB ({pct:0}%).", "Limpar temporários e componentes antigos.", "limpar-temporarios", letra);
            if (v["VolumeDirty"] is true) r.Achar("volume-sujo-" + letra[0], Estado.Atencao, $"Volume {letra} marcado com erros", "O Windows pediu verificação do sistema de arquivos.", so ? "Agendar o reparo do disco." : "Verificar o disco e reparar se houver erros.", so ? "chkdsk-agendar" : null, letra);
        }
        r.Dados["discos"] = discos; r.Destaques["discos"] = discos.Count; r.Destaques["temperaturaMaisAltaC"] = tempMax; r.Destaques["menorVidaRestantePct"] = vidaMin;
        if (pontos.Count > 0) try { File.AppendAllLines(ArqHist, pontos.Select(x => JsonSerializer.Serialize(x))); } catch (IOException e) { r.Limitacoes.Add("Histórico não gravado: " + e.Message); }
        return r.Concluir(lidos > 0 && !faltou, lidos == discos.Count ? (lidos == 1 ? "Disco saudável no S.M.A.R.T." : $"Os {lidos} discos estão saudáveis no S.M.A.R.T.") : $"{lidos} de {discos.Count} discos lidos e saudáveis no S.M.A.R.T.");
    }
}
