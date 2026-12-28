using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RavelCleanup.Coleta;
using RavelCleanup.Reparos;
namespace RavelCleanup.Nucleo;

public record PedidoReparo(string[]? Ids, string[]? Confirmados, bool Simular = false, bool AceitarSemPontoRestauracao = false, bool BackupFeito = false, Dictionary<string, JsonElement>? Parametros = null);

public static class Relatorios
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    public static string? Salvar(string tipo, object corpo)
    {
        try
        {
            var nome = $"{DateTime.Now:yyyyMMdd-HHmmss}-{tipo}"; var o = new { maquina = Environment.MachineName, tipo, quando = DateTimeOffset.Now, resultado = corpo };
            var js = JsonSerializer.Serialize(o, Json); File.WriteAllText(Path.Combine(Ambiente.PastaLogs, nome + ".json"), js); File.WriteAllText(Path.Combine(Ambiente.PastaLogs, nome + ".html"), Html(tipo, JsonDocument.Parse(js).RootElement)); return nome;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
    static string Html(string tipo, JsonElement e)
    {
        const string css = "body{font:14px/1.45 Segoe UI,sans-serif;color:#12301f;background:#f3f8f4;margin:0}header{background:linear-gradient(135deg,#7fd61c,#27ae42 40%,#0a3a1e);color:#fff;padding:22px 28px}h1{font-size:22px;margin:0;text-shadow:0 1px 3px #0a3a1e}main{max-width:1100px;margin:20px auto;padding:0 16px 40px}table{border-collapse:collapse;width:100%;margin:4px 0;background:#fff}td,th{border:1px solid #cfdfd4;padding:5px 9px;text-align:left;vertical-align:top;overflow-wrap:anywhere;min-width:6.5em}th{background:#e6f2e9;font-weight:600;white-space:nowrap;width:1%}td .ok,td .atencao,td .critico,td .desconhecido{white-space:nowrap}.ok{color:#0b6b2b}.atencao{color:#8a5200}.critico{color:#b3261e}.desconhecido,.nd{color:#56635b}.ok,.atencao,.critico,.desconhecido{font-weight:600}@media print{body{background:#fff}header{color:#000;background:none}h1{text-shadow:none}}";
        var s = new StringBuilder($"<!doctype html><html lang=pt-BR><meta charset=utf-8><title>Ravel-Cleanup {E(tipo)}</title><style>{css}</style><header><h1>Relatório Ravel-Cleanup: {E(tipo)}</h1></header><main>");
        Val(s, e, 0); return s.Append("</main></html>").ToString();
    }
    /// <summary>Campos que só servem para a tela.</summary>
    static readonly HashSet<string> Internos = ["chave", "alvo", "barra", "marca", "ruim", "temSolucao"];
    static readonly Dictionary<string, string> Estados = new() { ["ok"] = "OK", ["atencao"] = "Atenção", ["critico"] = "Crítico", ["desconhecido"] = "Não verificado" };
    static readonly Dictionary<string, string> Palavras = new() { ["maquina"] = "Máquina", ["achados"] = "Achados", ["limitacoes"] = "Não verificado", ["recomendacao"] = "O que fazer", ["memoria"] = "Memória", ["titulo"] = "Título", ["serie"] = "Número de série", ["codigo"] = "Código", ["versao"] = "Versão", ["inicializacao"] = "Inicialização", ["antivirus"] = "Antivírus", ["atualizacoes"] = "Atualizações", ["nucleos"] = "Núcleos", ["modulos"] = "Módulos", ["ultimo"] = "Último", ["duracaoSegundos"] = "Duração (s)", ["reparoId"] = "Reparo sugerido" };
    static readonly Dictionary<string, string> Acentos = new() { ["inicializacao"] = "inicialização", ["ha"] = "há", ["reinicio"] = "reinício", ["saude"] = "saúde", ["servicos"] = "serviços", ["maxima"] = "máxima", ["minima"] = "mínima", ["media"] = "média", ["midia"] = "mídia", ["periodo"] = "período", ["ocorrencias"] = "ocorrências", ["paginacao"] = "paginação", ["restauracao"] = "restauração", ["simulacao"] = "simulação", ["automaticos"] = "automáticos", ["sugestoes"] = "sugestões", ["acao"] = "ação", ["memoria"] = "memória", ["codigo"] = "código", ["maquina"] = "máquina", ["virtualizacao"] = "virtualização", ["fisicos"] = "físicos", ["nucleo"] = "núcleo", ["nucleos"] = "núcleos", ["calculo"] = "cálculo", ["instrucoes"] = "instruções", ["serie"] = "série", ["horario"] = "horário", ["incorrigiveis"] = "incorrigíveis", ["rotacao"] = "rotação", ["resolucao"] = "resolução", ["familia"] = "família", ["tensao"] = "tensão", ["multinucleo"] = "multinúcleo", ["critica"] = "crítica" };
    /// <summary>"temperaturaC" vira "Temperatura (°C)".</summary>
    static string Rotulo(string k)
    {
        if (Palavras.TryGetValue(k, out var p)) return p;
        var un = ""; foreach (var (fim, u) in new[] { ("Pct", "%"), ("GB", "GB"), ("MB", "MB"), ("KB", "KB"), ("MTs", "MT/s"), ("Mhz", "MHz"), ("Rpm", "RPM"), ("MWh", "mWh"), ("C", "°C"), ("W", "W"), ("V", "V") })
            if (k.Length > fim.Length && k.EndsWith(fim, StringComparison.Ordinal) && char.IsLower(k[^(fim.Length + 1)])) { un = $" ({u})"; k = k[..^fim.Length]; break; }
        var t = System.Text.RegularExpressions.Regex.Replace(k, "(?<=\\p{Ll})\\p{Lu}", m => " " + m.Value.ToLowerInvariant()); t = string.Join(' ', t.Split(' ').Select(w => Acentos.GetValueOrDefault(w, w))); return t.Length == 0 ? un : char.ToUpperInvariant(t[0]) + t[1..] + un;
    }
    static string E(string? t) => WebUtility.HtmlEncode(t ?? "");
    static void Campo(StringBuilder s, string nome, JsonElement e, int n)
    {
        if (nome is "estado" or "gravidade" && e.ValueKind == JsonValueKind.String && Estados.TryGetValue(e.GetString()!, out var t)) s.Append($"<span class={e.GetString()}>{t}</span>"); else if (nome == "reparoId" && e.ValueKind == JsonValueKind.Null) s.Append("nenhum"); else Val(s, e, n);
    }
    static void Val(StringBuilder s, JsonElement e, int n)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object: s.Append("<table>"); foreach (var p in e.EnumerateObject().Where(p => !Internos.Contains(p.Name))) { s.Append("<tr><th>").Append(E(Rotulo(p.Name))).Append("</th><td>"); Campo(s, p.Name, p.Value, n + 1); s.Append("</td></tr>"); } s.Append("</table>"); break;
            case JsonValueKind.Array:
                var a = e.EnumerateArray().ToList(); if (a.Count == 0) { s.Append("nenhum"); break; }
                if (n > 1 && a.All(x => x.ValueKind == JsonValueKind.Object && x.EnumerateObject().All(p => p.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))))
                { var c = a.SelectMany(x => x.EnumerateObject().Select(p => p.Name)).Distinct().Where(k => !Internos.Contains(k)).ToList(); s.Append("<table><tr>"); foreach (var k in c) s.Append("<th>").Append(E(Rotulo(k))).Append("</th>"); s.Append("</tr>"); foreach (var x in a) { s.Append("<tr>"); foreach (var k in c) { s.Append("<td>"); if (x.TryGetProperty(k, out var v)) Campo(s, k, v, n + 1); s.Append("</td>"); } s.Append("</tr>"); } s.Append("</table>"); }
                else foreach (var x in a) { Val(s, x, n + 1); if (x.ValueKind is not JsonValueKind.Object) s.Append("<br>"); }
                break;
            case JsonValueKind.True: s.Append("sim"); break; case JsonValueKind.False: s.Append("não"); break; case JsonValueKind.Null: s.Append("<span class=nd>não disponível</span>"); break;
            case JsonValueKind.Number when e.TryGetDouble(out var num): s.Append(E(num.ToString("#,0.###", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")))); break;
            case JsonValueKind.String when e.GetString() is { Length: >= 19 } d && d[4] == '-' && d[10] == 'T' && DateTimeOffset.TryParse(d, System.Globalization.CultureInfo.InvariantCulture, out var q): s.Append(q.ToString("dd/MM/yyyy HH:mm:ss")); break;
            default: s.Append(E(e.ToString())); break;
        }
    }
}

public sealed class Servico(Sensores sensores, DriverTemporario drv, Problemas pb, ILogger<Servico> log)
{
    public static readonly (string Id, string Nome, int LimiteS)[] Componentes = [("processador", "Processador", 60), ("memoria", "Memória", 60), ("armazenamento", "Discos (SSD/HD)", 75), ("video", "Vídeo", 60), ("placa-mae", "Placa-mãe", 60), ("bateria", "Bateria", 30), ("windows", "Windows", 80), ("logs", "Logs do Windows", 90)];
    /// <summary>Folga abaixo dos 2 minutos pedidos para o diagnóstico completo.</summary>
    const int LimiteGeralS = 105;

    internal async Task<Resultado> Um(string id, int dias, IProgresso p, CancellationToken ct)
    {
        var lim = Componentes.First(c => c.Id == id).LimiteS; using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(lim)); var t = cts.Token; var sw = Stopwatch.StartNew();
        var corpo = Task.Run(() => id switch
        {
            "processador" => Processador.Diagnosticar(sensores, drv, p, t), "memoria" => Memoria.Diagnosticar(sensores, drv, p, t), "armazenamento" => Task.FromResult(Armazenamento.Diagnosticar(p, t)), "video" => Task.FromResult(Maquina.Video(sensores, p, t)),
            "placa-mae" => Task.FromResult(Maquina.PlacaMae(sensores, drv, p, t)), "bateria" => Task.FromResult(Maquina.Bateria(p, t)), "windows" => Task.FromResult(SaudeWindows.Diagnosticar(p, t)), "logs" => Task.FromResult(Eventos.Diagnosticar(dias, p, t)), _ => throw new ArgumentException(id)
        }, t);
        Resultado r;
        // WaitAsync abandona a espera mesmo se uma chamada nativa travar (disco com defeito, por exemplo).
        try { r = await corpo.WaitAsync(t); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { r = new() { Componente = id }; r.Limitacoes.Add($"Não terminou em {lim} s; um dispositivo pode não estar respondendo."); r.Concluir(false, ""); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Diagnóstico {Id}", id); r = new() { Componente = id }; r.Limitacoes.Add("Falha na leitura: " + e.Message.Trim()); r.Concluir(false, ""); }
        r.DuracaoSegundos = Math.Round(sw.Elapsed.TotalSeconds, 1); return r;
    }
    public async Task<object?> Diagnosticar(string id, int dias, Tarefa t)
    {
        if (id == "geral") return await Geral(dias, t, t.Token, 1);
        var r = await Um(id, dias, t, t.Token); pb.Guardar(r); return new { resultado = r, relatorio = Relatorios.Salvar(id, r) };
    }

    sealed class Parcial(IProgresso pai, string id, string nome, double[] v, int i, double escala) : IProgresso
    {
        public void Etapa(string s, double? p = null) { if (p is { } x) { v[i] = Math.Max(v[i], x); if (x < 100) pai.Passo(id, v[i]); } pai.Etapa($"{nome}: {s}", v.Average() * escala); }
        public void Detalhe(string l) => pai.Detalhe(l);
    }
    public record Completo(Estado Estado, string Resumo, List<Achado> Achados, List<Resultado> Componentes, double DuracaoSegundos, string? Relatorio);
    public async Task<Completo> Geral(int dias, IProgresso p, CancellationToken ct, double escala)
    {
        var sw = Stopwatch.StartNew(); using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(LimiteGeralS)); var v = new double[Componentes.Length]; foreach (var c in Componentes) p.Passo(c.Id, 0);
        async Task<Resultado> Rodar((string Id, string Nome, int LimiteS) c, int i)
        {
            var pp = new Parcial(p, c.Id, c.Nome, v, i, escala); Resultado r;
            try { r = await Um(c.Id, dias, pp, cts.Token); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { r = new() { Componente = c.Id }; r.Limitacoes.Add("Interrompido pelo limite de tempo do diagnóstico geral."); r.Concluir(false, ""); }
            pp.Etapa("concluído", 100); p.Passo(c.Id, 100, r.Estado); return r;
        }
        // O processador vai primeiro e sozinho: em paralelo, os outros coletores inflariam o uso e a temperatura medidos.
        var cpu = await Rodar(Componentes[0], 0);
        Resultado[] rs = [cpu, .. await Task.WhenAll(Componentes.Skip(1).Select((c, i) => Rodar(c, i + 1)))];
        foreach (var r in rs) pb.Guardar(r); var ach = rs.SelectMany(r => r.Achados).OrderByDescending(a => a.Gravidade).ToList(); var est = rs.Max(r => r.Estado); int cr = ach.Count(a => a.Gravidade == Estado.Critico), at = ach.Count(a => a.Gravidade == Estado.Atencao); var nao = rs.Where(r => r.Estado == Estado.Desconhecido).Select(r => r.Componente).ToList();
        var res = (cr + at == 0 ? "Nenhum problema encontrado" : string.Join(" e ", new[] { cr > 0 ? Texto.N(cr, "problema crítico", "problemas críticos") : null, at > 0 ? Texto.N(at, "ponto", "pontos") + " de atenção" : null }.Where(x => x != null))) + (nao.Count > 0 ? $". Não confirmado: {string.Join(", ", nao)}." : ".");
        var c0 = new Completo(est == Estado.Ok && nao.Count > 0 ? Estado.Desconhecido : est, res, ach, rs.ToList(), Math.Round(sw.Elapsed.TotalSeconds, 1), null); return c0 with { Relatorio = Relatorios.Salvar("geral", c0) };
    }

    public static string? Validar(PedidoReparo q)
    {
        if (q.Ids is not { Length: > 0 }) return "Informe ao menos um reparo em ids.";
        foreach (var id in q.Ids) { var r = Catalogo.Todos.FirstOrDefault(x => x.Id == id); if (r == null) return $"Reparo desconhecido: {id}"; if (!q.Simular && r.Nivel > Nivel.Automatico && !(q.Confirmados ?? []).Contains(id)) return $"O reparo {id} exige confirmação: inclua-o em confirmados."; }
        return !q.Simular && !Ambiente.Admin ? "Reparos exigem execução como administrador." : null;
    }
    public record Feito(string Id, string Titulo, bool Sucesso, string Mensagem, bool PrecisaReiniciar, object? Dados, double Segundos, bool FaltouPontoRestauracao = false, string? FaltouBackup = null);
    public async Task<object> Reparar(PedidoReparo q, IProgresso p, CancellationToken ct, double de = 0)
    {
        var lista = q.Ids!.Distinct().Select(i => Catalogo.Todos.First(r => r.Id == i)).OrderBy(r => r.Nivel).ToList(); var feitos = new List<Feito>(); string? ponto = null; bool pOk = true, cancelado = false;
        if (!q.Simular && lista.Any(r => r.ExigePonto)) { p.Etapa("Criando ponto de restauração", de + 1); (pOk, ponto) = await Task.Run(Catalogo.PontoDeRestauracao, ct); p.Detalhe(ponto); }
        for (int i = 0; i < lista.Count; i++)
        {
            var r = lista[i]; if (ct.IsCancellationRequested) { cancelado = true; break; } double b = de + (99 - de) * i / lista.Count, f = (99 - de) / lista.Count; p.Etapa(r.Titulo, b);
            var sw = Stopwatch.StartNew(); Saida s;
            try { s = await Rodar(r, new(q.Simular, new Faixa(p, b, f, r.Titulo), ct, q.Parametros ?? []), pOk || q.AceitarSemPontoRestauracao, ponto, q.BackupFeito); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { s = new(false, "Cancelado."); cancelado = true; }
            feitos.Add(new(r.Id, r.Titulo, s.Sucesso, s.Mensagem, s.PrecisaReiniciar, s.Dados, Math.Round(sw.Elapsed.TotalSeconds, 1), s.Mensagem.StartsWith("Não executado: sem ponto"), (s.Dados as SemBackup)?.Disco)); log.LogInformation("Reparo {Id} simular={S} sucesso={Ok}: {M}", r.Id, q.Simular, s.Sucesso, s.Mensagem);
        }
        var o = new { simulacao = q.Simular, cancelado, pontoDeRestauracao = ponto, precisaReiniciar = feitos.Any(x => x.PrecisaReiniciar), reparos = feitos }; return new { o.simulacao, o.cancelado, o.pontoDeRestauracao, o.precisaReiniciar, o.reparos, relatorio = Relatorios.Salvar(q.Simular ? "reparo-simulado" : "reparo", o) };
    }
    public record SemBackup(string Disco);
    /// <summary>Roda um reparo com as travas que valem em qualquer tela: ponto de restauração nos avançados e backup antes de mexer num disco com defeito.</summary>
    internal async Task<Saida> Rodar(Reparo r, Contexto c, bool pontoOk, string? ponto, bool backupFeito)
    {
        try
        {
            if (Problemas.UsaDisco(r.Id) && !backupFeito)
            {
                if (!pb.DiscosLidos) { c.P.Etapa("Conferindo a saúde do disco antes"); pb.Guardar(await Um("armazenamento", 7, new Calado(), c.Ct)); }
                var vol = Catalogo.VolumeDe(r.Id, c); if (pb.Risco(vol) is { } d) return new(false, $"Não executado: o disco {d} está com defeito. Faça o backup antes; o reparo pode piorar um disco que está falhando.", Dados: new SemBackup(d));
                if (!pb.DiscosLidos && vol != "") return new(false, $"Não executado: não deu para ler a saúde do disco {vol}. Faça o backup antes; o reparo pode piorar um disco que está falhando.", Dados: new SemBackup(vol));
            }
            if (r.Nivel == Nivel.Avancado && !pontoOk) return new(false, "Não executado: sem ponto de restauração. " + ponto);
            return await r.Executar(c);
        }
        catch (Exception e) when (e is not OperationCanceledException || !c.Ct.IsCancellationRequested) { log.LogError(e, "Reparo {Id}", r.Id); return new(false, "Falhou: " + e.Message.Trim()); }
    }
    sealed class Calado : IProgresso { public void Etapa(string s, double? p = null) { } public void Detalhe(string l) { } }
    sealed class Faixa(IProgresso pai, double b, double f, string t) : IProgresso { public void Etapa(string s, double? p = null) => pai.Etapa($"{t}: {s}", p is { } x ? b + f * x / 100 : null); public void Detalhe(string l) => pai.Detalhe(l); }

    /// <summary>"Faz uma geral": diagnostica, aplica os reparos automáticos e devolve os demais como sugestões para confirmar.</summary>
    public async Task<object?> Solucionar(bool simular, int dias, Tarefa t)
    {
        var d = await Geral(dias, t, t.Token, 0.6); var auto = Catalogo.Todos.Where(r => r.Nivel == Nivel.Automatico).Select(r => r.Id).ToArray(); var rep = await Reparar(new(auto, null, simular), t, t.Token, 60);
        var sug = d.Achados.Where(a => a.ReparoId != null).GroupBy(a => a.ReparoId!).Select(g => (R: Catalogo.Todos.FirstOrDefault(r => r.Id == g.Key), Mot: g.Select(a => a.Titulo).Distinct().ToList())).Where(x => x.R is { Nivel: > Nivel.Automatico }).Select(x => new { x.R!.Id, x.R.Nivel, x.R.Titulo, x.R.Descricao, x.R.Impacto, x.R.Duracao, motivos = x.Mot }).ToList();
        return new { diagnostico = d, reparosAutomaticos = rep, sugestoesParaConfirmar = sug, exigemAcaoManual = d.Achados.Where(a => a.ReparoId == null && a.Gravidade >= Estado.Atencao).ToList() };
    }
}
