using System.Diagnostics;
using RavelCleanup.Coleta;
namespace RavelCleanup.Nucleo;

public record PedidoTeste(string[]? Componentes, bool Completo = false);

/// <summary>"Testar componentes": lê a saúde de cada peça escolhida, roda a bateria de testes dela e resume o que fazer.</summary>
public sealed class Bancada(Servico svc, Problemas pb, Sensores sensores, DriverTemporario drv, ILogger<Bancada> log)
{
    public record Peca(string Id, string Nome, string Faz, int Rapido, int Completo);
    public static readonly Peca[] Pecas =
    [
        new("processador", "Processador", "Todos os núcleos no máximo, com contas conferidas e temperatura vigiada", 40, 135),
        new("memoria", "Memória", "Grava e relê padrões para achar defeito; mede a velocidade", 30, 200),
        new("armazenamento", "Discos (SSD/HD)", "Saúde, leitura do disco inteiro por amostra, velocidade e dados conferidos", 20, 110),
        new("video", "Vídeo", "Contas e memória da placa conferidas, com a placa trabalhando", 22, 66),
        new("placa-mae", "Placa-mãe", "Tensões da fonte, ventoinhas e dispositivos, em repouso e com carga", 16, 16),
        new("bateria", "Bateria", "Capacidade, carga e consumo", 18, 43),
    ];
    /// <summary>Achados da leitura comum que limitam o computador, em vez de serem defeito.</summary>
    static readonly HashSet<string> Limitam = ["mem-pouca", "mem-alta", "mem-esgotada", "cpu-uso-alto", "cpu-limitado", "teste-cpu-queda"];
    public static bool EhGargalo(string chave) => chave.StartsWith("gargalo-") || Limitam.Contains(chave);

    public static object Listar()
    {
        int discos = 1; try { discos = Math.Max(1, Wmi.Consultar("SELECT DeviceId,Size FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage", 8).Count(d => d.Num("Size") > 30e9)); } catch (Exception e) when (e is System.Management.ManagementException or System.Runtime.InteropServices.COMException) { }
        return Pecas.Select(c => { var falta = c.Id == "bateria" && !TestePecas.TemBateria() ? "Este computador não tem bateria" : null; int n = c.Id == "armazenamento" ? discos : 1; return new { c.Id, c.Nome, c.Faz, rapidoSegundos = c.Rapido * n, completoSegundos = c.Completo * n, disponivel = falta == null, motivo = falta }; }).ToList();
    }
    public static string? Validar(PedidoTeste q)
    {
        if (q.Componentes is not { Length: > 0 }) return "Escolha ao menos um componente.";
        foreach (var c in q.Componentes) if (Pecas.All(x => x.Id != c)) return $"Componente sem teste: {c}.";
        return q.Componentes.All(c => c == "bateria") && !TestePecas.TemBateria() ? "Este computador não tem bateria." : null;
    }

    sealed class Item(Peca c, double peso) : IProgresso
    {
        readonly Lock _t = new(); readonly List<(string N, string V)> _vivo = []; string? _cena, _quem; public Action Mudou = () => { };
        public Peca C => c; public double Peso => peso; public string Estado = "fila", EtapaAtual = ""; public double Pct; public double De, Ate = 100;
        public void Etapa(string s, double? p = null) { lock (_t) { EtapaAtual = s; if (p is { } x) Pct = Math.Max(Pct, De + (Ate - De) * Math.Clamp(x, 0, 100) / 100); } Mudou(); }
        public void Detalhe(string l) { }
        public void Vivo(string n, string v) { lock (_t) { if (n == "_cena") { _cena = v; return; } if (n == "_quem") { _quem = v; _vivo.Clear(); return; } var i = _vivo.FindIndex(x => x.N == n); if (i < 0) _vivo.Add((n, v)); else _vivo[i] = (n, v); } }
        public object Foto() { lock (_t) return new { id = c.Id, nome = c.Nome, estado = Estado, percentual = Math.Round(Pct, 1), etapa = EtapaAtual, vivo = _vivo.Select(x => new { nome = x.N, valor = x.V }).ToArray(), cena = _cena, quem = _quem }; }
    }

    public record Ponto(string Chave, string Componente, string Tipo, Estado Gravidade, string Titulo, string Detalhe, string? Fazer, bool TemSolucao);
    public record Testado(string Id, Estado Estado, string Resumo, List<Medida> Medidas, List<string> Limitacoes, double DuracaoSegundos, Dictionary<string, object?> Destaques, Dictionary<string, object?> Dados);

    /// <summary>Troca da leitura e do teste nos testes automáticos, para conferir a sequência sem forçar a máquina.</summary>
    internal Func<string, IProgresso, CancellationToken, Task<Resultado>>? LerFalso, TestarFalso; internal TimeSpan? LimiteFalso;

    public async Task<object?> Testar(PedidoTeste q, Tarefa t)
    {
        var ct = t.Token; var pedidos = Pecas.Where(c => q.Componentes!.Contains(c.Id) && (c.Id != "bateria" || TestarFalso != null || TestePecas.TemBateria())).ToList(); var itens = pedidos.Select(c => new Item(c, q.Completo ? c.Completo : c.Rapido)).ToList(); double soma = itens.Sum(i => i.Peso);
        void Mostrar() { var at = itens.FirstOrDefault(i => i.Estado == "rodando"); t.Publicar(itens.Select(i => i.Foto()).ToArray()); t.Etapa(at == null ? "Preparando" : $"{at.C.Nome}: {at.EtapaAtual}", itens.Sum(i => i.Peso * i.Pct) / soma); }
        foreach (var i in itens) i.Mudou = Mostrar; Mostrar(); var feitos = new List<Testado>(); var pontos = new List<(string Comp, Achado A)>(); bool cancelado = false; var sw = Stopwatch.StartNew();
        foreach (var i in itens)
        {
            if (ct.IsCancellationRequested) { cancelado = true; i.Estado = "pulado"; continue; }
            i.Estado = "rodando"; var um = Stopwatch.StartNew(); Resultado lei, tes;
            try
            {
                // A leitura comum vem primeiro: saúde do disco, desgaste da bateria e erros do Windows fazem parte da resposta.
                i.De = 0; i.Ate = 15; lei = LerFalso != null ? await LerFalso(i.C.Id, i, ct) : await svc.Um(i.C.Id, 7, i, ct); pb.Guardar(lei); i.De = 15; i.Ate = 100;
                tes = await Rodar(i, lei, q.Completo, ct); pb.Guardar(tes);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { cancelado = true; i.Estado = "pulado"; continue; }
            foreach (var a in lei.Achados.Concat(tes.Achados).Where(a => a.Gravidade >= Estado.Atencao)) if (pontos.All(x => x.A.Chave != a.Chave)) pontos.Add((i.C.Id, a));
            // A leitura só entra no estado pelo que ela achou: o que ela não conseguiu ler aparece nas limitações.
            var pior = pontos.Where(x => x.Comp == i.C.Id).Select(x => x.A.Gravidade).DefaultIfEmpty(Estado.Desconhecido).Max(); var est = pior >= Estado.Atencao ? pior : tes.Estado;
            var lim = tes.Limitacoes.Concat(lei.Limitacoes.Where(l => l.Contains("S.M.A.R.T."))).Distinct().ToList(); var resumo = pior >= Estado.Atencao ? string.Join("; ", pontos.Where(x => x.Comp == i.C.Id && x.A.Gravidade == pior).Select(x => Texto.SemContagem(x.A.Titulo)).Take(3)) + "." : tes.Resumo;
            var med = tes.Dados.GetValueOrDefault("medidas") as List<Medida> ?? []; tes.Dados.Remove("medidas"); if (i.C.Id == "armazenamento") foreach (var (d, vida, saude) in lei.Discos.Select(d => (d, d.VidaPct, d.Saude))) { var g = $"{d.Modelo} ({string.Join(" ", d.Letras)})"; if (med.FindIndex(x => x.Grupo == g) is >= 0 and var k) med.Insert(k, new("Saúde", vida is { } v ? $"{saude}, {v:0}% de vida" : saude, null, saude is "Alerta" or "Ruim", vida, vida != null ? 10 : null, g)); }
            feitos.Add(new(i.C.Id, est, resumo, med, lim, Math.Round(um.Elapsed.TotalSeconds, 1), tes.Destaques, tes.Dados)); i.Pct = 100; i.EtapaAtual = ""; i.Estado = est.ToString().ToLowerInvariant(); Mostrar();
            log.LogInformation("Teste {Id} completo={C}: {E} em {S:0} s. {R}", i.C.Id, q.Completo, est, um.Elapsed.TotalSeconds, resumo);
        }
        Mostrar(); if (cancelado && feitos.Count == 0) ct.ThrowIfCancellationRequested();
        var pbs = pb.Listar().ToDictionary(x => x.Chave); var lista = pontos.Select(x => { var s = pbs.GetValueOrDefault(x.A.Chave); return new Ponto(x.A.Chave, x.Comp, EhGargalo(x.A.Chave) ? "gargalo" : "problema", x.A.Gravidade, s?.Titulo ?? x.A.Titulo, x.A.Detalhe, s?.Quem == "app" && s.Acoes.Length > 0 ? null : s?.Tecnico ?? x.A.Recomendacao, s?.Acoes.Length > 0); }).OrderByDescending(x => x.Gravidade).ToList();
        int np = lista.Count(x => x.Tipo == "problema"), ng = lista.Count - np; var nao = feitos.Where(f => f.Estado == Estado.Desconhecido).Select(f => Pecas.First(c => c.Id == f.Id).Nome).ToList();
        var titulo = np + ng > 0 ? string.Join(" e ", new[] { np > 0 ? Texto.N(np, "problema", "problemas") : null, ng > 0 ? Texto.N(ng, "gargalo", "gargalos") : null }.Where(x => x != null)) : nao.Count == feitos.Count ? "Não deu para confirmar" : nao.Count > 0 || cancelado ? "Nada de errado no que deu para testar" : "Está tudo funcionando bem";
        var estado = lista.Count > 0 ? lista.Max(x => x.Gravidade) : nao.Count > 0 || cancelado ? Estado.Desconhecido : Estado.Ok;
        var o = new { estado, titulo, naoConfirmados = nao, completo = q.Completo, cancelado, naoTestados = itens.Where(i => i.Estado == "pulado").Select(i => i.C.Nome).ToList(), pontos = lista, componentes = feitos, duracaoSegundos = Math.Round(sw.Elapsed.TotalSeconds, 1) };
        return new { o.estado, o.titulo, o.naoConfirmados, o.completo, o.cancelado, o.naoTestados, o.pontos, o.componentes, o.duracaoSegundos, relatorio = Relatorios.Salvar("testes", o) };
    }

    async Task<Resultado> Rodar(Item i, Resultado lei, bool completo, CancellationToken ct)
    {
        var id = i.C.Id; using var meu = CancellationTokenSource.CreateLinkedTokenSource(ct); var mt = meu.Token;
        int n = id == "armazenamento" ? Math.Max(1, lei.Discos.Count) : 1; var limite = LimiteFalso ?? TimeSpan.FromSeconds((completo ? i.C.Completo * 2.5 : i.C.Rapido * 4) * n + 60);
        var corpo = Task.Run(async () => TestarFalso != null ? await TestarFalso(id, i, mt) : id switch
        {
            "processador" => await Testes.Cpu(completo ? 120 : 25, sensores, drv, i, mt), "memoria" => await Testes.Ram(i, mt, completo), "armazenamento" => TesteDisco.Testar(lei.Discos.ToList(), pb.Risco, completo, i, mt),
            "video" => await TesteVideo.Testar(completo, sensores, i, mt), "placa-mae" => await TestePecas.PlacaMae(sensores, drv, i, mt), "bateria" => await TestePecas.Bateria(completo, lei, sensores, i, mt), _ => throw new ArgumentException(id)
        }, mt);
        async Task Parar() { try { await corpo.WaitAsync(TimeSpan.FromSeconds(6)); } catch (Exception e) when (e is not OutOfMemoryException) { } }
        Resultado r;
        // A espera é abandonada se uma chamada ao Windows nunca voltar, como num disco que parou de responder.
        try { r = await corpo.WaitAsync(limite, ct); }
        catch (OperationCanceledException) { await Parar(); throw; }
        // Sem parar o corpo, ele seguiria usando a peça enquanto a próxima é medida.
        catch (TimeoutException) { meu.Cancel(); await Parar(); r = new() { Componente = "teste-" + id }; r.Limitacoes.Add($"O teste não terminou em {limite.TotalMinutes:0} min; a peça pode não estar respondendo."); r.Concluir(false, ""); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Teste {Id}", id); r = new() { Componente = "teste-" + id }; r.Limitacoes.Add("O teste falhou: " + e.Message.Trim()); r.Concluir(false, ""); }
        return r;
    }
}
