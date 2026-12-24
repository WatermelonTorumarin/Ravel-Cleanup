using RavelCleanup.Nucleo;
namespace RavelCleanup.Coleta;

public static class Maquina
{
    public static Resultado PlacaMae(Sensores sensores, DriverTemporario drv, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "placa-mae" };
        p.Etapa("Lendo placa-mãe e BIOS", 15);
        var sis = Wmi.Tentar(r, "Sistema", "SELECT Manufacturer,Model,SystemFamily,SystemSKUNumber FROM Win32_ComputerSystem").FirstOrDefault();
        var prod = Wmi.Tentar(r, "Produto", "SELECT IdentifyingNumber,UUID FROM Win32_ComputerSystemProduct").FirstOrDefault();
        var pl = Wmi.Tentar(r, "Placa", "SELECT Manufacturer,Product,Version,SerialNumber FROM Win32_BaseBoard").FirstOrDefault();
        var b = Wmi.Tentar(r, "BIOS", "SELECT Manufacturer,SMBIOSBIOSVersion,ReleaseDate,SMBIOSMajorVersion,SMBIOSMinorVersion FROM Win32_BIOS").FirstOrDefault();
        r.Dados["sistema"] = new { fabricante = sis?.Texto("Manufacturer"), modelo = sis?.Texto("Model"), familia = sis?.Texto("SystemFamily"), sku = sis?.Texto("SystemSKUNumber"), serie = prod?.Texto("IdentifyingNumber"), uuid = prod?.Texto("UUID") };
        r.Dados["placa"] = new { fabricante = pl?.Texto("Manufacturer"), modelo = pl?.Texto("Product"), versao = pl?.Texto("Version"), serie = pl?.Texto("SerialNumber") };
        var data = b?.Data("ReleaseDate");
        r.Dados["bios"] = new { fabricante = b?.Texto("Manufacturer"), versao = b?.Texto("SMBIOSBIOSVersion"), data = data?.ToString("yyyy-MM-dd"), smbios = $"{b?.Num("SMBIOSMajorVersion")}.{b?.Num("SMBIOSMinorVersion")}" };
        p.Etapa("Listando chipset, PCI e USB", 40);
        var pnp = Wmi.Tentar(r, "Dispositivos", "SELECT Name,Manufacturer,DeviceID,PNPClass FROM Win32_PnPEntity WHERE DeviceID LIKE 'PCI%' OR DeviceID LIKE 'USB%'");
        object D(LinhaWmi x) => new { nome = x.Texto("Name"), fabricante = x.Texto("Manufacturer"), id = x.Texto("DeviceID"), classe = x.Texto("PNPClass") };
        r.Dados["dispositivosPci"] = pnp.Where(x => x.Texto("DeviceID")!.StartsWith("PCI")).Select(D).ToList();
        r.Dados["dispositivosUsb"] = pnp.Where(x => x.Texto("DeviceID")!.StartsWith("USB")).Select(D).ToList();
        r.Dados["slots"] = Wmi.Tentar(r, "Slots", "SELECT SlotDesignation,CurrentUsage FROM Win32_SystemSlot").Select(x => new { nome = x.Texto("SlotDesignation"), emUso = x.Num("CurrentUsage") == 4 }).ToList();
        p.Etapa("Lendo tensões e ventoinhas", 70);
        var l = sensores.Ler().Where(s => s.TipoHardware is "Motherboard" or "SuperIO" or "EmbeddedController" or "Cooler").ToList(); r.Dados["sensores"] = l;
        if (l.Count == 0) r.Limitacoes.Add("Tensões e ventoinhas não disponíveis nesta placa (driver: " + drv.Situacao + ").");
        if (l.FirstOrDefault(s => s.Tipo == "Voltage" && (s.Nome.Contains("CMOS", StringComparison.OrdinalIgnoreCase) || s.Nome.Contains("VBat", StringComparison.OrdinalIgnoreCase)))?.Valor is > 1 and < 2.7 and var vb)
            r.Achar("bateria-cmos", Estado.Atencao, "Bateria da placa-mãe fraca", $"{vb:0.00} V (o normal é cerca de 3 V).", "Trocar a bateria CR2032; ela causa perda de data e hora.");
        if (data < DateTime.Now.AddYears(-5)) r.Achar("bios-antiga", Estado.Ok, "BIOS antiga", $"Versão de {data:MM/yyyy}.", "Conferir no site do fabricante. O Ravel-Cleanup não atualiza BIOS.");
        r.Destaques["modelo"] = $"{sis?.Texto("Manufacturer")} {sis?.Texto("Model")}".Trim(); r.Destaques["bios"] = b?.Texto("SMBIOSBIOSVersion"); r.Destaques["serie"] = prod?.Texto("IdentifyingNumber");
        return r.Concluir(pl != null, "Placa-mãe identificada, sem alertas.");
    }

    public static Resultado Video(Sensores sensores, IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "video" };
        p.Etapa("Lendo placas de vídeo", 20);
        var g = Wmi.Tentar(r, "Vídeo", "SELECT * FROM Win32_VideoController");
        // AdapterRAM do WMI é de 32 bits e satura em 4 GB; o registro guarda o valor de 64 bits.
        var vram = new Dictionary<string, double>();
        using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
            foreach (var n in k?.GetSubKeyNames() ?? []) try { using var s = k!.OpenSubKey(n); if (s?.GetValue("DriverDesc") is string d && s.GetValue("HardwareInformation.qwMemorySize") is long m) vram[d] = m; } catch (System.Security.SecurityException) { }
        r.Dados["placas"] = g.Select(x => new { nome = x.Texto("Name"), fabricante = x.Texto("AdapterCompatibility"), chip = x.Texto("VideoProcessor"), memoriaMB = (vram.TryGetValue(x.Texto("Name") ?? "", out var m) ? m : x.Num("AdapterRAM")) is > 0 and var mb ? Math.Round(mb / 1048576) : (double?)null, driver = x.Texto("DriverVersion"), dataDriver = x.Data("DriverDate")?.ToString("yyyy-MM-dd"), resolucao = x.Num("CurrentHorizontalResolution") is { } h ? $"{h}x{x.Num("CurrentVerticalResolution")} @ {x.Num("CurrentRefreshRate")} Hz" : null, codigoErro = x.Num("ConfigManagerErrorCode") }).ToList();
        p.Etapa("Lendo sensores de vídeo", 60);
        var l = sensores.Ler().Where(s => s.TipoHardware.StartsWith("Gpu")).ToList(); r.Dados["sensores"] = l;
        var t = l.Where(s => s is { Tipo: "Temperature", Valor: not null } && !s.Nome.Contains("Hot Spot") && !s.Nome.Contains("Limit")).Max(s => s.Valor);
        foreach (var x in g)
        {
            // 22 = desativada de propósito; 45 = não conectada.
            if (x.Num("ConfigManagerErrorCode") is > 0 and not (22 or 45)) r.Achar("gpu-erro", Estado.Critico, "Placa de vídeo com erro no Windows", $"{x.Texto("Name")}: código {x.Num("ConfigManagerErrorCode")}.", "Reinstalar o driver de vídeo do fabricante.", "dispositivos-redetectar");
            if ((x.Texto("Name") ?? "").Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase) || (x.Texto("Name") ?? "").Contains("Vídeo Básico", StringComparison.OrdinalIgnoreCase)) r.Achar("gpu-basico", Estado.Atencao, "Driver de vídeo genérico em uso", "Sem aceleração, a máquina fica lenta.", "Instalar o driver do fabricante.", "drivers-windows-update");
        }
        if (t >= 88) r.Achar("gpu-quente", Estado.Atencao, "Placa de vídeo quente", $"{t:0} °C.", "Limpar o cooler da placa.");
        if (t == null) r.Limitacoes.Add("Temperatura de vídeo não informada (comum em vídeo integrado).");
        r.Destaques["nome"] = string.Join(" + ", g.Select(x => x.Texto("Name"))); r.Destaques["temperaturaC"] = t; r.Destaques["usoPct"] = l.Where(s => s.Tipo == "Load" && (s.Nome.Contains("Core") || s.Nome.Contains("3D"))).Max(s => s.Valor);
        return r.Concluir(g.Count > 0, "Vídeo sem erros informados pelo Windows.");
    }

    public static Resultado Bateria(IProgresso p, CancellationToken ct)
    {
        var r = new Resultado { Componente = "bateria" };
        p.Etapa("Lendo a bateria", 30);
        var b = Wmi.Tentar(r, "Bateria", "SELECT * FROM Win32_Battery");
        if (b.Count == 0 && r.Limitacoes.Count > 0) { r.Destaques["presente"] = null; return r.Concluir(false, ""); }
        if (b.Count == 0) { r.Destaques["presente"] = false; r.Estado = Estado.Ok; r.Resumo = "Este computador não tem bateria."; return r; }
        double? proj = Wmi.Tentar(r, "Capacidade de projeto", "SELECT DesignedCapacity FROM BatteryStaticData", @"root\wmi").Sum(x => x.Num("DesignedCapacity")), cheia = Wmi.Tentar(r, "Capacidade atual", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", @"root\wmi").Sum(x => x.Num("FullChargedCapacity"));
        double? ciclos = Wmi.Tentar(r, "Ciclos", "SELECT CycleCount FROM BatteryCycleCount", @"root\wmi").FirstOrDefault()?.Num("CycleCount");
        double? saude = proj > 0 && cheia > 0 ? Math.Round(Math.Min(100, 100 * cheia.Value / proj.Value), 1) : null;
        r.Dados["bateria"] = new { nome = b[0].Texto("Name"), cargaPct = b[0].Num("EstimatedChargeRemaining"), projetoMWh = proj, atualMWh = cheia, ciclos, saudePct = saude };
        r.Destaques["presente"] = true; r.Destaques["cargaPct"] = b[0].Num("EstimatedChargeRemaining"); r.Destaques["saudePct"] = saude; r.Destaques["ciclos"] = ciclos;
        if (saude < 40) r.Achar("bateria-ruim", Estado.Critico, "Bateria muito desgastada", $"Guarda só {saude}% da capacidade original.", "Trocar a bateria.");
        else if (saude < 65) r.Achar("bateria-gasta", Estado.Atencao, "Bateria desgastada", $"Guarda {saude}% da capacidade original.", "Planejar a troca.");
        return r.Concluir(saude != null, $"Bateria com {saude}% da capacidade original.");
    }
}
