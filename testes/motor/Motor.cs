// Confere a sequência do solucionador (tentar, conferir, seguir) com reparos de mentira: nada é executado no computador.
// Uso: dotnet run --project testes/motor
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using RavelCleanup.Coleta;
using RavelCleanup.Nucleo;
using RavelCleanup.Reparos;

Console.OutputEncoding = System.Text.Encoding.UTF8; System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
int falhas = 0; void Ok(string nome, bool c, object? extra = null) { if (!c) falhas++; Console.WriteLine((c ? "ok    " : "FALHA ") + nome + (c ? "" : $"  [{extra}]")); }

// Tabela
Ok("80 problemas na tabela", Problemas.Tabela.Length == 80, Problemas.Tabela.Length);
foreach (var s in Problemas.Tabela) foreach (var a in s.Tentar.Concat(s.Opcoes)) if (Problemas.Reparo(a) == null) Ok($"{s.Caso}: {a} existe", false);
foreach (var s in Problemas.Tabela)
{
    foreach (var a in s.Tentar.Select(x => Problemas.Reparo(x)!)) if (a.Escolha || a.Irreversivel || a.Nivel == Nivel.Consulta) Ok($"{s.Caso}: {a.Id} não pode rodar sozinho", false);
    if (s.Quem == "tecnico" && string.IsNullOrEmpty(s.Tecnico)) Ok($"{s.Caso}: falta dizer o que o técnico faz", false);
}
Ok("nenhuma solução irreversível ou com escolha roda sozinha", falhas == 0);

var dr = new DriverTemporario(NullLogger<DriverTemporario>.Instance); using var sens = new Sensores(dr, NullLogger<Sensores>.Instance);
Resultado Res(string comp, params Achado[] l) { var r = new Resultado { Componente = comp }; r.Achados.AddRange(l); r.Concluir(true, "ok"); return r; }
Achado A(string id, string comp, string titulo = "T", Estado g = Estado.Atencao, string? alvo = null, DateTime? q = null) => new(id, comp, g, titulo, "d", null, null, alvo, q);

// Roteiro: o que cada reparo responde e em que leitura o problema some.
async Task<(JsonElement R, List<string> Fez, int Leituras)> Rodar(Achado[] achados, ItemSolucao[] itens, Func<string, Saida> resposta, Func<int, Achado[]> depois, bool ponto = true, bool simular = false, bool aceitar = false, Action<Tarefa, string>? aoRodar = null, Problemas? usar = null)
{
    var pb = usar ?? new Problemas(); foreach (var g in achados.GroupBy(a => a.Componente)) pb.Guardar(Res(g.Key, g.ToArray()));
    var svc = new Servico(sens, dr, pb, NullLogger<Servico>.Instance); var fez = new List<string>(); int leituras = 0; var t = new Tarefa { Tipo = "solucao" };
    var sol = new Solucionador(svc, pb, sens, dr, NullLogger<Solucionador>.Instance) { EsperaMs = 0, Ponto = () => { fez.Add("ponto"); return (ponto, ponto ? "criado" : "recusado"); }, Ler = (c, p, ct) => { leituras++; return Task.FromResult(Res(c, depois(leituras))); } };
    sol.RodarReparo = (r, c, pok, pmsg, bk) => svc.Rodar(r with { Executar = x => { fez.Add(r.Id); aoRodar?.Invoke(t, r.Id); x.Ct.ThrowIfCancellationRequested(); return Task.FromResult(resposta(r.Id)); } }, c, pok, pmsg, bk);
    var q = new PedidoSolucao(itens, simular, false, aceitar); if (sol.Validar(q) is { } e && !e.Contains("administrador")) throw new Exception(e);
    var o = await sol.Resolver(q, t); ultimo = pb; return (JsonSerializer.SerializeToElement(o, new JsonSerializerOptions(JsonSerializerDefaults.Web)), fez, leituras);
}
string Est(JsonElement r, int i = 0) => r.GetProperty("problemas")[i].GetProperty("estado").GetString()!;
var bom = new Saida(true, "feito"); var ruim = new Saida(false, "não deu"); var nada = new Saida(true, "nada a fazer", Fez: false);
var espaco = A("espaco-baixo", "armazenamento"); var cheio = A("espaco-critico", "armazenamento");

var (r1, f1, l1) = await Rodar([espaco], [new("espaco-baixo")], _ => bom, _ => []);
Ok("para na primeira que resolve", Est(r1) == "resolvido" && f1.SequenceEqual(["ponto", "limpar-temporarios"]) && l1 == 1, string.Join(",", f1) + " " + Est(r1));
var (r2, f2, l2) = await Rodar([espaco], [new("espaco-baixo")], _ => bom, n => n == 1 ? [espaco] : []);
Ok("se não bastar, tenta a próxima e confere de novo", Est(r2) == "resolvido" && f2.Contains("componentes-limpar") && l2 == 2, string.Join(",", f2));
var (r3, f3, _) = await Rodar([espaco], [new("espaco-baixo")], _ => bom, _ => [espaco]);
Ok("nenhuma bastou: não resolvido", Est(r3) == "falhou" && f3.Count == 3, Est(r3)); Ok("nunca roda sozinho o que apaga de vez", !f3.Contains("lixeira-esvaziar") && !f3.Contains("windows-old-apagar"));
var (r4, _, _) = await Rodar([cheio], [new("espaco-critico")], _ => bom, _ => [espaco]);
Ok("crítico que virou atenção não conta como resolvido", Est(r4) == "falhou", Est(r4));
var (r5, f5, l5) = await Rodar([espaco], [new("espaco-baixo")], id => id == "limpar-temporarios" ? ruim : bom, _ => []);
Ok("reparo que falha passa para o próximo sem conferir", Est(r5) == "resolvido" && l5 == 1 && f5.Count == 3, l5);
var (r6, _, l6) = await Rodar([espaco], [new("espaco-baixo")], _ => nada, _ => []);
Ok("nada a mudar e o problema sumiu: resolvido", Est(r6) == "resolvido" && l6 == 1, Est(r6));
var ev = A("evt-Microsoft-20", "logs", "Falha ao instalar atualização (3x em 7 dias)", q: DateTime.Now.AddHours(-2));
var (r7, _, l7) = await Rodar([ev], [new(ev.Chave)], _ => bom, _ => []);
Ok("evento do log: feito, sem dizer que resolveu", Est(r7) == "feito" && l7 == 0, Est(r7));
var antigo = ultimo!; antigo.Guardar(Res("logs", ev)); Ok("evento antigo continua como tratado na próxima leitura", antigo.Listar()[0].Estado == "feito");
antigo.Guardar(Res("logs", ev with { Quando = DateTime.Now.AddMinutes(5) })); Ok("evento novo volta a ser problema", antigo.Listar()[0].Estado == "aberto");
var quente = A("teste-cpu-quente", "teste-processador"); var (r8, _, _) = await Rodar([quente], [new("teste-cpu-quente")], _ => bom, _ => []); Ok("conserto físico: ajudar não é resolver", Est(r8) == "feito", Est(r8));
var (r9, f9, _) = await Rodar([espaco], [new("espaco-baixo")], _ => bom, _ => [], simular: true); Ok("simulação não cria ponto nem marca o problema", Est(r9) == "aberto" && !f9.Contains("ponto") && ultimo!.Listar()[0].Estado == "aberto", Est(r9));

var gpu = A("gpu-erro", "video"); var (r10, f10, _) = await Rodar([gpu], [new("gpu-erro")], _ => bom, _ => [], ponto: false);
Ok("sem ponto de restauração, avançado não roda", Est(r10) == "falhou" && f10.SequenceEqual(["ponto"]) && r10.GetProperty("problemas")[0].GetProperty("faltouPontoRestauracao").GetBoolean(), string.Join(",", f10));
var (r11, f11, _) = await Rodar([gpu], [new("gpu-erro")], _ => bom, _ => [], ponto: false, aceitar: true); Ok("com o aceite do técnico, roda", Est(r11) == "resolvido" && f11.Contains("dispositivos-redetectar"), Est(r11));

var (r12, f12, _) = await Rodar([espaco, gpu], [new("espaco-baixo"), new("gpu-erro")], _ => bom, _ => []); Ok("vários problemas usam um ponto só", f12.Count(x => x == "ponto") == 1 && Est(r12) == "resolvido" && Est(r12, 1) == "resolvido", string.Join(",", f12));
var (r13, f13, _) = await Rodar([espaco, gpu], [new("espaco-baixo"), new("gpu-erro")], _ => bom, _ => [], aoRodar: (t, _) => t.Cancelar());
Ok("cancelar para tudo e devolve o que ficou aberto", r13.GetProperty("cancelado").GetBoolean() && Est(r13) == "aberto" && Est(r13, 1) == "aberto" && !f13.Contains("dispositivos-redetectar"), string.Join(",", f13));

// Disco com defeito: reparo travado até o backup.
var pbR = new Problemas(); pbR.Guardar(Res("armazenamento", A("disco1-setores", "armazenamento", g: Estado.Critico, alvo: "Q:"), A("volume-sujo-Q", "armazenamento", alvo: "Q:")));
var vol = pbR.Listar().First(p => p.Chave == "volume-sujo-Q"); Ok("disco com defeito avisa e sai dos automáticos", vol.DiscoEmRisco == "Q:" && !vol.Automatico);
Ok("reparar no reinício só aparece para o disco do Windows", vol.Acoes.All(a => a.Id != "chkdsk-agendar") && vol.Acoes.Any(a => a.Id == "disco-reparar"), string.Join(",", vol.Acoes.Select(a => a.Id)));
var svcR = new Servico(sens, dr, pbR, NullLogger<Servico>.Instance); bool rodou = false; var chk = Catalogo.Todos.First(r => r.Id == "disco-reparar") with { Executar = _ => { rodou = true; return Task.FromResult(bom); } }; var ctx = new Contexto(false, new Mudo(), default, [], pbR.Achar("volume-sujo-Q"));
var s1 = await svcR.Rodar(chk, ctx, true, null, false); Ok("sem backup, o reparo de disco não roda", !s1.Sucesso && !rodou && s1.Mensagem.Contains("backup"), s1.Mensagem);
pbR.Guardar(Res("armazenamento")); rodou = false; await svcR.Rodar(chk, ctx, true, null, false); Ok("uma leitura limpa depois não apaga o risco", !rodou);
await svcR.Rodar(chk, ctx, true, null, true); Ok("com o backup confirmado, roda", rodou);
var win = new Problemas(); var lw = Res("armazenamento", A("volume-sujo-C", "armazenamento", alvo: Ambiente.DiscoSistema[..2])); lw.Discos.Add(new("0", "M", false, true, false, 5e11, [Ambiente.DiscoSistema[..2]])); win.Guardar(lw); var vw = win.Listar()[0]; Ok("disco do Windows: verifica e agenda, sem chkdsk na hora", vw.Automatico && vw.Acoes.Select(a => a.Id).SequenceEqual(["chkdsk-verificar", "chkdsk-agendar"]), string.Join(",", vw.Acoes.Select(a => a.Id)));

// Validação
var sv = new Solucionador(svcR, win, sens, dr, NullLogger<Solucionador>.Instance); string? V(params ItemSolucao[] i) => sv.Validar(new(i, true));
Ok("recusa pedido vazio, desconhecido ou solução de outro problema", V() != null && V(new ItemSolucao("x")) != null && V(new ItemSolucao("volume-sujo-C", "reiniciar")) != null && V(new ItemSolucao("volume-sujo-C")) == null);

// Testes de componentes: a conta de referência, a detecção de defeito e o veredito.
var bloco = Testes.Bloco(Testes.Entrada()); Ok("conta do processador bate com a resposta gravada", bloco == Testes.Certo, $"0x{bloco:X}UL");
unsafe
{
    var mem = (ulong*)System.Runtime.InteropServices.NativeMemory.AlignedAlloc(Testes.BlocoMem, 4096);
    Testes.Encher(mem, 5); Ok("memória boa: nenhum erro", Testes.Trocar(mem, 5, ~5UL, false) == 0 && Testes.Trocar(mem, ~5UL, 5, true) == 0);
    mem[1234567] ^= 1UL << 40; Ok("um bit trocado é percebido", Testes.Trocar(mem, 5, null, false) == 1);
    Testes.Unico(mem, 9, 0, true); (mem[10], mem[900]) = (mem[900], mem[10]); Ok("duas posições trocadas são percebidas", Testes.Unico(mem, 9, 0, false) == 2);
    Testes.Unico(mem, 9, 0, true); Testes.Copiar(mem); Ok("cópia boa: nenhum erro", Testes.CopiaIgual(mem, 9) == 0); mem[Testes.Itens - 1] ^= 4; Ok("erro na cópia é percebido", Testes.CopiaIgual(mem, 9) == 1);
    Testes.Modulo20(mem, 7, 3, true); Ok("posições vizinhas: nenhum erro", Testes.Modulo20(mem, 7, 3, false) == 0); mem[3 + 20 * 77] = 0; Ok("vizinha estragada é percebida", Testes.Modulo20(mem, 7, 3, false) == 1);
    System.Runtime.InteropServices.NativeMemory.AlignedFree(mem);
}
async Task<JsonElement> Bancar(string[] quais, Func<string, Resultado> testa, Func<string, Resultado>? le = null, Action<Tarefa, string>? ao = null)
{
    var pb = new Problemas(); var svc = new Servico(sens, dr, pb, NullLogger<Servico>.Instance); var t = new Tarefa { Tipo = "testes" };
    var b = new Bancada(svc, pb, sens, dr, NullLogger<Bancada>.Instance) { LerFalso = (id, _, _) => Task.FromResult(le?.Invoke(id) ?? Res(id)), TestarFalso = (id, _, ct) => { ao?.Invoke(t, id); ct.ThrowIfCancellationRequested(); return Task.FromResult(testa(id)); } };
    var o = await b.Testar(new(quais), t); ultimo = pb; var opc = new JsonSerializerOptions(JsonSerializerDefaults.Web); foreach (var c in Relatorios.Json.Converters) opc.Converters.Add(c); return JsonSerializer.SerializeToElement(o, opc);
}
string Tit(JsonElement e) => e.GetProperty("titulo").GetString()! + "/" + e.GetProperty("estado").GetString();
var t1 = await Bancar(["memoria", "video"], id => Res("teste-" + id)); Ok("tudo bem", Tit(t1) == "Está tudo funcionando bem/ok", Tit(t1));
var t2 = await Bancar(["memoria", "armazenamento"], id => id == "memoria" ? Res("teste-memoria", A("teste-ram-erro", "teste-memoria", g: Estado.Critico)) : Res("teste-armazenamento", A("gargalo-disco-hd", "teste-armazenamento", alvo: "C:")));
Ok("defeito e limite contam separados", Tit(t2) == "1 problema e 1 gargalo/critico", Tit(t2)); Ok("os achados do teste vão para o solucionador", ultimo!.Listar().Count == 2);
Ok("o mais grave vem primeiro, com o que fazer", t2.GetProperty("pontos")[0].GetProperty("chave").GetString() == "teste-ram-erro" && t2.GetProperty("pontos")[0].GetProperty("fazer").GetString()!.Contains("módulo"));
var t3 = await Bancar(["processador", "video"], id => id == "video" ? new Resultado { Componente = "teste-video" }.Concluir(false, "") : Res("teste-" + id)); Ok("o que não foi confirmado não aparece como saudável", Tit(t3) == "Nada de errado no que deu para testar/desconhecido" && t3.GetProperty("componentes")[1].GetProperty("estado").GetString() == "desconhecido", Tit(t3));
var t4 = await Bancar(["armazenamento"], _ => Res("teste-armazenamento"), _ => Res("armazenamento", A("disco1-ruim", "armazenamento", g: Estado.Critico, alvo: "Q:"))); Ok("disco ruim na leitura reprova mesmo com o teste bom", Tit(t4) == "1 problema/critico", Tit(t4));
var t5 = await Bancar(["processador", "memoria", "video"], id => Res("teste-" + id), ao: (t, id) => { if (id == "memoria") t.Cancelar(); }); Ok("cancelar guarda o que já terminou", t5.GetProperty("cancelado").GetBoolean() && t5.GetProperty("componentes").GetArrayLength() == 1 && t5.GetProperty("naoTestados").GetArrayLength() == 2, t5.ToString());
var t6 = await Bancar(["memoria"], id => Res("teste-" + id), id => Res(id, A("mem-pouca", id))); Ok("pouca memória é gargalo", Tit(t6) == "1 gargalo/atencao", Tit(t6));
Ok("recusa pedido vazio ou desconhecido", Bancada.Validar(new(null)) != null && Bancada.Validar(new(["windows"])) != null && Bancada.Validar(new(["memoria"])) == null);
Ok("leitura ruim no teste trava o reparo do disco", await Task.Run(() => { var q = new Problemas(); q.Guardar(Res("teste-armazenamento", A("disco1-leitura", "teste-armazenamento", g: Estado.Critico, alvo: "Q:"))); return q.Risco("Q:") != null; }));

// Defeitos corrigidos na 0.5.1.
{
    DiscoFisico D(bool ssd = false, bool usb = false, bool hd = false) => new("1", "M", false, ssd, usb, 5e11, ["C:"], Hd: hd); var semDisco = Res("armazenamento"); semDisco.Limitacoes.Add("Não terminou em 75 s."); semDisco.Concluir(false, "");
    var q = new Problemas(); q.Guardar(Res("logs", A("evt-x", "logs", "Sistema de arquivos corrompido no volume Q: (1x em 7 dias)", alvo: "Q:"))); q.Guardar(semDisco); var pq = q.Listar()[0];
    Ok("leitura de disco que falhou não conta como disco saudável", !q.DiscosLidos); Ok("com a saúde incerta, a tela pede o backup", pq.SaudeIncerta && pq.DiscoEmRisco == "Q:" && !pq.Automatico, pq);
    q.Guardar(ComDisco()); Ok("com a saúde lida, não pede à toa", q.DiscosLidos && q.Listar()[0].DiscoEmRisco == null);
    Resultado ComDisco() { var r = Res("armazenamento"); r.Discos.Add(D()); return r; }

    var dp = A("dispositivos-erro", "windows"); var pd = new Problemas(); pd.Guardar(Res("windows")); pd.Guardar(Res("teste-placa-mae", dp)); pd.Marcar("dispositivos-erro", "resolvido", null); pd.Guardar(Res("windows"));
    Ok("dispositivo corrigido não volta por causa de um teste antigo", pd.Listar().Count == 0, pd.Listar().Count); pd.Guardar(Res("teste-placa-mae", dp)); pd.Marcar("dispositivos-erro", "resolvido", null); pd.Guardar(Res("teste-placa-mae", dp)); Ok("achado de novo, volta a ser problema", pd.Listar()[0].Estado == "aberto");

    var t7 = await Bancar(["processador", "memoria"], id => Res("teste-" + id), ao: (t, id) => { if (id == "memoria") t.Cancelar(); }); Ok("teste cancelado não diz que está tudo bem", Tit(t7) == "Nada de errado no que deu para testar/desconhecido", Tit(t7));
    var frio = A("cpu-quente-ocioso", "processador"); var (rf, _, _) = await Rodar([frio], [new("cpu-quente-ocioso")], _ => nada, _ => []); Ok("conserto físico sem nada a mudar também não vira resolvido", Est(rf) == "feito", Est(rf));

    bool parou = false; var bl = new Bancada(new Servico(sens, dr, new(), NullLogger<Servico>.Instance), new(), sens, dr, NullLogger<Bancada>.Instance) { LimiteFalso = TimeSpan.FromMilliseconds(300), LerFalso = (id, _, _) => Task.FromResult(Res(id)), TestarFalso = async (id, _, c) => { try { await Task.Delay(4000, c); } catch (OperationCanceledException) { parou = true; throw; } return Res("teste-" + id); } };
    await bl.Testar(new(["memoria"]), new Tarefa { Tipo = "testes" }); Ok("teste que passa do tempo é interrompido", parou);

    var ini = Eventos.LetrasDoDisco; Eventos.LetrasDoDisco = (n, _) => n == "1" ? "P:" : "Q:"; var agora = DateTime.Now; GrupoEvento G(int n) => new("armazenamento-7-" + n, "armazenamento", Estado.Critico, "Bloco defeituoso no disco", "System", "disk", 7, 1, agora, agora, $@"O dispositivo \Device\Harddisk{n}\DR{n} tem um bloco defeituoso.", "", null);
    var re = new Resultado { Componente = "logs" }; Eventos.Avaliar(re, [G(1), G(2)], 7); Ok("bloco defeituoso em dois discos marca os dois", re.Achados.Count == 1 && re.Achados[0].Alvo == "P: Q:", re.Achados[0].Alvo); Eventos.LetrasDoDisco = ini;
    var dia = DateTime.Now.AddDays(-3); Ok("evento antigo não culpa o disco de hoje", !Armazenamento.MesmoDisco(true, agora, dia) && !Armazenamento.MesmoDisco(true, null, dia) && Armazenamento.MesmoDisco(true, dia, agora) && Armazenamento.MesmoDisco(false, dia, agora) && Armazenamento.MesmoDisco(false, null, dia) && !Armazenamento.MesmoDisco(false, agora, dia));
    Ok("disco do Windows continua ligado aos próprios eventos", Armazenamento.LetrasEm(Wmi.Consultar("SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter='" + Ambiente.DiscoSistema[..1] + "'", @"root\Microsoft\Windows\Storage")[0].Texto("DiskNumber")!, agora).Contains(Ambiente.DiscoSistema[..2]));

    Ok("teste do disco do Windows não sai dele", TesteDisco.PastaDeTeste(Ambiente.DiscoSistema, @"Z:\Temp\").StartsWith(Ambiente.DiscoSistema[..2]) && TesteDisco.PastaDeTeste(@"Q:\", @"Z:\Temp\") == @"Q:\", TesteDisco.PastaDeTeste(Ambiente.DiscoSistema, @"Z:\Temp\"));
    Ok("tipo não informado e resposta de SSD não é HD", !TesteDisco.EhHd(D(), 0.1) && !TesteDisco.EhHd(D(), null) && TesteDisco.EhHd(D(hd: true), 12) && TesteDisco.EhHd(D(hd: true), null)); Ok("gravação muito lenta é apontada", TesteDisco.Lento(D(usb: true), 120, 3, 1) && TesteDisco.Lento(D(hd: true), 120, 3, 12) && !TesteDisco.Lento(D(usb: true), 120, 40, 1) && !TesteDisco.Lento(D(hd: true), 150, 90, 12));
    Ok("limitar o processador nunca sobe o limite", Energia.Menor(70, 99) == 70 && Energia.Menor(100, 99) == 99 && Energia.Menor(2, 0) == 0);
    Energia.Antes E() => new(Guid.NewGuid(), default, default, 100, 100); Energia.Antes apagado = E(), falha = E(), certo = E(); var volta = new List<Energia.Antes>(); (int Feitos, List<Energia.Antes> Faltam) dv = (0, []);
    try { dv = Energia.Devolver([apagado, falha, certo], g => g != apagado.Plano, x => { if (x != certo) throw new System.ComponentModel.Win32Exception(5); volta.Add(x); }); } catch (System.ComponentModel.Win32Exception) { } Ok("plano de energia apagado não impede o desfazer", volta.Contains(certo) && dv.Feitos == 1 && dv.Faltam.SequenceEqual([falha]), dv);
    Ok("perfil normal em uso não é trocado", !Catalogo.PerfilPreso(@"C:\Users\ana.novo") && Catalogo.PerfilPreso(null) && Catalogo.PerfilPreso(@"C:\Users\TEMP") && Catalogo.PerfilPreso(@"C:\Users\TEMP.PC01.000"));

    var rq = Res("teste-placa-mae"); Ok("parar por calor vira problema", TestePecas.Quente(rq, 97, 100) && rq.Achados.Any(a => a.Id == "teste-cpu-quente") && !TestePecas.Quente(Res("x"), 70, 100) && !TestePecas.Quente(Res("x"), null, 100));
    Ok("dispositivos não lidos: placa-mãe não é aprovada", TestePecas.ConcluirPlaca(new() { Componente = "x" }, false, false).Estado == Estado.Desconhecido && TestePecas.ConcluirPlaca(new() { Componente = "x" }, true, false).Estado == Estado.Ok); Ok("bateria sem carga medida não é aprovada", TestePecas.ConcluirBateria(new() { Componente = "x" }, true, false).Estado == Estado.Desconhecido && TestePecas.ConcluirBateria(new() { Componente = "x" }, true, true).Estado == Estado.Ok);
    var (_, eco) = await Processo.Rodar("cmd.exe", ["/v", "/c", "set /p x=Agendar? & echo resposta=!x!"], default, limite: TimeSpan.FromSeconds(5), entrada: "N"); Ok("pergunta de uma ferramenta recebe resposta", eco.Contains("resposta=N"), eco);
    var meu = Path.Combine(Ambiente.DiscoSistema, "$Recycle.Bin", System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value); int nl = Directory.Exists(meu) ? Directory.GetFileSystemEntries(meu, "$I*").Select(Path.GetFileName).Count(n => Path.Exists(Path.Combine(meu, "$R" + n![2..]))) : 0; var lx = Catalogo.ConsultarLixeira(Ambiente.DiscoSistema); Ok($"Lixeira: conta os itens em {IntPtr.Size * 8} bits", lx.Codigo == 0 && lx.Itens == nl, $"{lx} esperado {nl}");
}

// Todo problema que o app detecta tem linha na tabela.
var regras = (System.Collections.IEnumerable)typeof(Eventos).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public).First(f => f.Name == "Regras").GetValue(null)!; int nr = 0;
foreach (var r in regras) { nr++; var tit = (string)r.GetType().GetProperty("Titulo")!.GetValue(r)!; var s = Problemas.Para(A("evt-x", "logs", tit + " (2x em 7 dias)")); if (!Problemas.Tabela.Contains(s)) Ok("evento sem solução: " + tit, false); }
Ok($"{nr} tipos de evento têm solução", nr > 15, nr);
var fonte = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/RavelCleanup/Coleta")); if (!Directory.Exists(fonte)) fonte = args.FirstOrDefault() ?? "";
var ids = Directory.GetFiles(fonte, "*.cs").SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "Achar\\((pre \\+ )?\\$?\"([^\"]+)\"")).Select(m => m.Groups[1].Success ? "disco1" + (m.Groups[2].Value.StartsWith('-') ? "" : "-") + m.Groups[2].Value : m.Groups[2].Value.Replace("{letra}", "C").Replace("{l}", "C")).Where(i => !i.StartsWith("evt-") && !i.Contains('{')).Distinct().ToList();
foreach (var id in ids) if (!Problemas.Tabela.Contains(Problemas.Para(A(id, "x")))) Ok("achado sem solução: " + id, false);
Ok($"{ids.Count} tipos de achado têm solução", ids.Count > 30, string.Join(",", ids));
Console.WriteLine($"FALHAS: {falhas}"); return falhas > 0 ? 1 : 0;

partial class Program { static Problemas? ultimo; }
sealed class Mudo : IProgresso { public void Etapa(string s, double? p = null) { } public void Detalhe(string l) { } }
