using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RavelCleanup.Coleta;
using RavelCleanup.Nucleo;
using RavelCleanup.Reparos;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
Console.OutputEncoding = Encoding.UTF8;
bool cli = args.Contains("--cli");
if (args is ["--teste-video", var segV, var pidV]) return TesteVideo.Filho(int.Parse(segV), int.Parse(pidV));
if (args is ["--vigia-driver", var pidPai]) { using var lf = LoggerFactory.Create(x => x.AddProvider(new LogArquivo())); return DriverTemporario.Vigiar(int.Parse(pidPai), lf.CreateLogger<DriverTemporario>()); }
var b = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot") });
b.Logging.ClearProviders(); b.Logging.AddProvider(new LogArquivo()); b.Logging.SetMinimumLevel(LogLevel.Information); b.Logging.AddFilter("Microsoft", LogLevel.Warning);
b.WebHost.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, 0));
b.Services.ConfigureHttpJsonOptions(o => { foreach (var c in Relatorios.Json.Converters) o.SerializerOptions.Converters.Add(c); o.SerializerOptions.Encoder = Relatorios.Json.Encoder; o.SerializerOptions.NumberHandling = Relatorios.Json.NumberHandling; });
b.Services.AddSingleton<DriverTemporario>().AddSingleton<Sensores>().AddSingleton<GerenteTarefas>().AddSingleton<Problemas>().AddSingleton<Solucionador>().AddSingleton<Servico>().AddSingleton<Bancada>();
b.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(3));
var app = b.Build();
var sensores = app.Services.GetRequiredService<Sensores>(); var drv = app.Services.GetRequiredService<DriverTemporario>(); var ger = app.Services.GetRequiredService<GerenteTarefas>(); var svc = app.Services.GetRequiredService<Servico>(); var pb = app.Services.GetRequiredService<Problemas>(); var sol = app.Services.GetRequiredService<Solucionador>(); var banc = app.Services.GetRequiredService<Bancada>();
AppDomain.CurrentDomain.ProcessExit += (_, _) => sensores.Dispose();
// Fechar a janela no X não dispara ProcessExit; o Windows dá cerca de 5 s para limpar.
using var aoFechar = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGHUP, _ => sensores.Dispose());

if (cli) return await Cli();

// O programa roda como administrador: só quem recebeu o link de uso único, na própria máquina, pode comandar.
string sessao = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), convite = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
bool conviteUsado = false; var travaConvite = new Lock();
static bool Igual(string? a, string x) => a != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(x));
app.Use(async (c, prox) =>
{
    var h = c.Request.Host; var origem = c.Request.Headers.Origin.ToString();
    if (h.Host != "127.0.0.1" || (origem != "" && origem != $"http://{h}")) { c.Response.StatusCode = 403; return; }
    c.Response.Headers["X-Frame-Options"] = "DENY"; c.Response.Headers["X-Content-Type-Options"] = "nosniff"; c.Response.Headers["Referrer-Policy"] = "no-referrer"; c.Response.Headers.CacheControl = "no-store";
    // Nomes de programas e trechos de log não são confiáveis: nenhum script embutido roda, mesmo que um texto escape da página.
    c.Response.Headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    if (c.Request.Path == "/entrar")
    {
        lock (travaConvite) { if (conviteUsado || !Igual(c.Request.Query["convite"], convite)) { c.Response.StatusCode = 403; return; } conviteUsado = true; }
        c.Response.Cookies.Append("ravel-cleanup", sessao, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
        // Página intermediária: com SameSite=Strict, um redirect direto não levaria o cookie quando o link vem de fora.
        c.Response.ContentType = "text/html; charset=utf-8"; await c.Response.WriteAsync("<!doctype html><meta http-equiv=refresh content=\"0;url=/\">"); return;
    }
    var chave = c.Request.Cookies["ravel-cleanup"] ?? (c.Request.Headers.Authorization.ToString() is { } a && a.StartsWith("Bearer ") ? a[7..] : null);
    if (!Igual(chave, sessao)) { c.Response.StatusCode = 401; await c.Response.WriteAsJsonAsync(new { erro = "Sessão inválida. Abra o Ravel-Cleanup de novo." }); return; }
    await prox();
});
app.UseDefaultFiles(); app.UseStaticFiles();
var api = app.MapGroup("/api");
IResult Tarefa(string tipo, Func<Tarefa, Task<object?>> f) => ger.Iniciar(tipo, f) is { } t ? Results.Accepted($"/api/tarefas/{t.Id}", new { tarefaId = t.Id }) : Results.Conflict(new { erro = "Já existe uma tarefa em andamento." });
IResult Ruim(string m) => Results.BadRequest(new { erro = m });

api.MapGet("/status", () => new { versao = typeof(Servico).Assembly.GetName().Version!.ToString(3), maquina = Environment.MachineName, administrador = Ambiente.Admin, arquitetura = Environment.Is64BitProcess ? "x64" : "x86", driver = drv.Situacao, temperaturaDisponivel = drv.Disponivel, pastaLogs = Ambiente.PastaLogs, ocupado = ger.Ocupado, tarefaId = ger.Atual?.Id, tarefaTipo = ger.Atual?.Tipo, gravandoSensores = sensores.ArquivoGravacao });
api.MapGet("/componentes", () => Servico.Componentes.Select(c => new { id = c.Id, nome = c.Nome, limiteSegundos = c.LimiteS }));
api.MapPost("/diagnosticos/{id}", (string id, int? dias) => id == "geral" || Servico.Componentes.Any(c => c.Id == id) ? Tarefa("diagnostico-" + id, t => svc.Diagnosticar(id, dias ?? 7, t)) : Results.NotFound(new { erro = "Componente desconhecido." }));
api.MapGet("/testes", () => Bancada.Listar());
api.MapPost("/testes", (PedidoTeste q) => Bancada.Validar(q) is { } e ? Ruim(e) : Tarefa("testes", t => banc.Testar(q, t)));
api.MapGet("/tarefas/{id}", (string id) => ger.Obter(id) is { } t ? Results.Ok(t.Foto(true).Foto) : Results.NotFound());
api.MapPost("/tarefas/{id}/cancelar", (string id) => { if (ger.Obter(id) is not { } t) return Results.NotFound(); t.Cancelar(); return Results.Accepted(); });
api.MapGet("/tarefas/{id}/eventos", async (string id, HttpContext c) =>
{
    if (ger.Obter(id) is not { } t) { c.Response.StatusCode = 404; return; }
    var ct = c.RequestAborted; Sse(c);
    try
    {
        while (true)
        {
            var (_, _, mudou, fim) = t.Foto(false); await Enviar(c, fim ? "fim" : "progresso", t.Foto(fim).Foto); if (fim) return;
            // Sem novidade, reenvia a cada 1 s: o tempo decorrido anda e a animação nunca parece parada.
            await Task.WhenAny(mudou, Task.Delay(1000, ct)); await Task.Delay(80, ct);
        }
    }
    catch (OperationCanceledException) { }
});
api.MapGet("/sensores", () => sensores.Ler());
api.MapGet("/sensores/eventos", async (int? intervaloMs, HttpContext c) =>
{
    Sse(c); var ms = Math.Clamp(intervaloMs ?? 1000, 500, 10_000); var ct = c.RequestAborted;
    try { while (true) { await Enviar(c, "sensores", await Task.Run(sensores.Ler, ct)); await Task.Delay(ms, ct); } } catch (OperationCanceledException) { }
});
api.MapPost("/sensores/gravacao/iniciar", () => new { arquivo = sensores.IniciarGravacao() });
api.MapPost("/sensores/gravacao/parar", () => new { arquivo = sensores.PararGravacao() });
api.MapGet("/reparos", () => Catalogo.Todos.Select(r => new { r.Id, r.Nivel, r.Titulo, r.Descricao, r.Impacto, r.Duracao, r.Escolha, r.Irreversivel }));
api.MapPost("/reparos/executar", (PedidoReparo q) => Servico.Validar(q) is { } e ? Ruim(e) : Tarefa("reparo", async t => await svc.Reparar(q, t, t.Token)));
api.MapPost("/solucionador", (bool? simular, int? dias) => simular != true && !Ambiente.Admin ? Ruim("O solucionador exige execução como administrador.") : Tarefa("solucionador", t => svc.Solucionar(simular == true, dias ?? 7, t)));
api.MapGet("/problemas", () => pb.Listar());
api.MapPost("/problemas/resolver", (PedidoSolucao q) => sol.Validar(q) is { } e ? Ruim(e) : Tarefa("solucao", t => sol.Resolver(q, t)));
// O que dá para escolher numa ação que pede escolha; o id volta em parametros.itens.
api.MapGet("/escolhas/{id}", async (string id, string? por, CancellationToken ct) => id switch
{
    "programas-fechar" => Results.Ok((await Programas.Listar(por == "processador", ct)).Select(x => new { x.Id, x.Nome, detalhe = $"{x.MemoriaMB:N0} MB de memória, {x.CpuPct:0.#}% do processador" })),
    "inicializacao-desativar" or "inicializacao-reativar" => Results.Ok(Inicializacao.Listar().Where(x => x.Ativo == (id == "inicializacao-desativar")).Select(x => new { x.Id, x.Nome, detalhe = x.Origem == "usuario" ? "Só para o usuário logado" : "Para todos os usuários" })),
    "disco-reparar" => Results.Ok(Catalogo.OutrosVolumes().Select(x => new { id = x.Letra, nome = $"{x.Letra} {x.Nome}", detalhe = $"{x.GB:N0} GB" })),
    _ => Results.NotFound(new { erro = "Esta ação não tem o que escolher." })
});
api.MapGet("/relatorios", () => new DirectoryInfo(Ambiente.PastaLogs).GetFiles().Where(f => f.Extension is ".json" or ".html" or ".csv").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => new { nome = f.Name, data = f.LastWriteTime, bytes = f.Length }));
api.MapGet("/relatorios/{nome}", (string nome) =>
{
    var f = new DirectoryInfo(Ambiente.PastaLogs).GetFiles().FirstOrDefault(x => x.Name == nome && x.Extension is ".json" or ".html" or ".csv" && x.Name == nome);
    return f == null ? Results.NotFound() : Results.File(f.FullName, f.Extension switch { ".html" => "text/html; charset=utf-8", ".csv" => "text/csv; charset=utf-8", _ => "application/json; charset=utf-8" });
});
api.MapGet("/historico/discos", () => Armazenamento.Historico().GroupBy(p => p.Serie).Select(g => new { serie = g.Key, modelo = g.Last().Modelo, pontos = g }));
// Sair no meio de um reparo deixaria serviços parados e ferramentas do Windows órfãs.
api.MapPost("/app/encerrar", () => { if (ger.Ocupado) return Results.Conflict(new { erro = "Há uma tarefa em andamento. Espere terminar ou cancele antes de encerrar." }); _ = Task.Run(async () => { await Task.Delay(300); app.Lifetime.StopApplication(); }); return Results.Accepted(); });

await app.StartAsync();
try { Console.Title = "Ravel-Cleanup"; } catch (IOException) { }
var url = app.Urls.First(); var link = $"{url}/entrar?convite={convite}";
Console.WriteLine($"Ravel-Cleanup em {url}\nMantenha esta janela aberta. Feche-a para sair e remover o driver temporário.");
if (args.Contains("--mostrar-link")) Console.WriteLine(link);
if (!args.Contains("--sem-navegador")) Janela.Abrir(link, app.Logger);
await app.WaitForShutdownAsync(); sensores.Dispose(); return 0;

static void Sse(HttpContext c) { c.Response.ContentType = "text/event-stream; charset=utf-8"; }
static async Task Enviar(HttpContext c, string ev, object d) { await c.Response.WriteAsync($"event: {ev}\ndata: {JsonSerializer.Serialize(d, new JsonSerializerOptions(Relatorios.Json) { WriteIndented = false })}\n\n", c.RequestAborted); await c.Response.Body.FlushAsync(c.RequestAborted); }

async Task<int> Cli()
{
    var r = args.Where(a => !a.StartsWith("--")).ToArray(); var oque = r.FirstOrDefault() ?? "geral"; bool sim = !args.Contains("--executar");
    var t = ger.Iniciar("cli", async x => oque switch
    {
        "sensores" => sensores.Ler(), _ when oque == "testar" => Bancada.Validar(new(r.Length > 1 ? r[1..] : Bancada.Pecas.Select(c => c.Id).ToArray())) is { } e ? throw new ArgumentException(e) : await banc.Testar(new(r.Length > 1 ? r[1..] : Bancada.Pecas.Select(c => c.Id).ToArray(), args.Contains("--completo")), x), "solucionador" => await svc.Solucionar(sim, 7, x),
        "reparo" => Servico.Validar(new(r[1..], r[1..], sim)) is { } e2 ? throw new ArgumentException(e2) : await svc.Reparar(new(r[1..], r[1..], sim), x, x.Token), _ when oque == "geral" || Servico.Componentes.Any(c => c.Id == oque) => await svc.Diagnosticar(oque, 7, x), _ => throw new ArgumentException("Comando desconhecido: " + oque)
    })!;
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; t.Cancelar(); };
    while (true) { var (_, _, m, fim) = t.Foto(false); if (fim) break; await Task.WhenAny(m, Task.Delay(1000)); }
    Console.WriteLine(JsonSerializer.Serialize(t.Foto(true).Foto, Relatorios.Json)); sensores.Dispose(); return t.Situacao == EstadoTarefa.Concluida ? 0 : 1;
}

sealed class LogArquivo : ILoggerProvider
{
    static readonly Lock T = new(); public ILogger CreateLogger(string n) => new L(n); public void Dispose() { }
    sealed class L(string n) : ILogger
    {
        public IDisposable? BeginScope<S>(S s) where S : notnull => null; public bool IsEnabled(LogLevel l) => l >= LogLevel.Information;
        public void Log<S>(LogLevel l, EventId id, S s, Exception? e, Func<S, Exception?, string> f) { lock (T) try { File.AppendAllText(Path.Combine(Ambiente.PastaLogs, "ravel-cleanup.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{l}] {n}: {f(s, e)}{(e != null ? "\n" + e : "")}\n"); } catch (IOException) { } }
    }
}
