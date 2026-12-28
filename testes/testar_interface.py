"""Testa a interface de verdade: abre o Ravel-Cleanup, clica em tudo e confere o que aparece.

  python testes/testar_interface.py                      usa app\\x64\\Ravel-Cleanup.exe
  python testes/testar_interface.py --exe CAMINHO        usa outra compilação
  python testes/testar_interface.py --parte 1 (ou 2)     metade do roteiro; as duas podem rodar juntas
  python testes/testar_interface.py --previa             só os casos ruins, com dados fictícios (testes/previa.py); aceita --parte 1 (geral) ou 2 (testar componentes)

Precisa de `pip install playwright` e do Edge. Nenhum reparo é executado: qualquer pedido sem `simular` é barrado
antes de sair do navegador e conta como falha.
"""
import argparse, re, socket, subprocess, sys, threading, time
from pathlib import Path
from playwright.sync_api import sync_playwright

sys.stdout.reconfigure(encoding="utf-8")
RAIZ = Path(__file__).resolve().parent.parent
a = argparse.ArgumentParser(); a.add_argument("--exe", default=str(RAIZ / "app/x64/Ravel-Cleanup.exe")); a.add_argument("--previa", action="store_true"); a.add_argument("--parte", type=int, choices=(1, 2), help="1 = diagnósticos, testes e sensores; 2 = reparos, listas, relatórios e teclado"); a.add_argument("--prints", help="pasta para guardar um print de cada falha"); a = a.parse_args()
falhas, feitos = [], 0
LARGURAS = [(1440, 900), (1180, 860), (1024, 768), (768, 1024), (390, 844), (320, 640)]
LIXO = re.compile(r"undefined|\[object|\bNaN\b|Infinity|\bnull\b")


def ok(nome, cond, extra=""):
    global feitos
    feitos += 1
    if not cond: falhas.append(nome)
    print(("ok    " if cond else "FALHA ") + nome + (f"  [{extra}]" if extra and not cond else ""), flush=True)
    if not cond and a.prints: Path(a.prints).mkdir(exist_ok=True, parents=True); pg.screenshot(path=f"{a.prints}/falha-{len(falhas)}.png")


def barrar(rota):
    """Só simulação passa."""
    r = rota.request; corpo = r.post_data_json if r.post_data else {}
    if re.search("/(reparos/executar|problemas/resolver)$", r.url) and corpo.get("simular") is True or "/solucionador" in r.url and "simular=true" in r.url: return rota.continue_()
    barrados.append(r.url); rota.abort()


def nova_pagina(ctx):
    p = ctx.new_page(); p.set_default_timeout(15000)
    p.on("console", lambda m: m.type == "error" and erros.append(m.text)); p.on("pageerror", lambda e: erros.append("exceção: " + str(e)))
    return p


def ir(rota): pg.evaluate("h => { location.hash = h }", rota); pg.wait_for_timeout(260)
def titulo(): return pg.locator("#conteudo h1").inner_text()
def texto(): return pg.locator("#conteudo").inner_text()
def botao(nome, exato=False): return pg.locator("#conteudo").get_by_role("button", name=nome, exact=exato)
def dialogo(nome): pg.locator("#dialogo").get_by_role("button", name=nome, exact=True).click()
def esperar(js, seg=30, arg=None):
    """wait_for_function não funciona aqui: a CSP do app proíbe eval na página, e ela tem de continuar valendo no teste."""
    fim = time.time() + seg
    while not pg.evaluate(js, arg):
        if time.time() > fim: raise TimeoutError(f"não aconteceu em {seg} s: {js} {arg or ''}; está em {pg.evaluate('location.hash')}")
        pg.wait_for_timeout(50)
def terminar(rota, seg=120): esperar("h => location.hash === h", seg, rota); pg.wait_for_timeout(250)
def limpo(onde): m = LIXO.search(texto()); ok(f"{onde}: sem valor vazado", not m, m and texto()[max(0, m.start() - 60):m.end() + 40])
def abrir_dobras():
    for i in range(pg.locator("#conteudo details:not([open]) > summary").count()): pg.locator("#conteudo details:not([open]) > summary").first.click()


def cabe(onde):
    for w, h in LARGURAS:
        pg.set_viewport_size({"width": w, "height": h}); pg.wait_for_timeout(60)
        r = pg.evaluate("""() => { const c = document.querySelector('#conteudo'), v = innerWidth, fora = [...document.querySelectorAll('#conteudo button,#conteudo a,#conteudo h1,#conteudo h3,#conteudo p,header *')]
          .filter(e => !e.closest('.rola') && e.getClientRects().length && (e.getBoundingClientRect().right > v + 1 || e.getBoundingClientRect().left < -1)).map(e => e.textContent.slice(0, 40));
          const p = [...document.querySelectorAll('#conteudo button,#conteudo .botao,header button')].filter(e => e.getClientRects().length && e.getBoundingClientRect().height < 43).length;
          return { x: c.scrollWidth - c.clientWidth, pg: document.documentElement.scrollWidth - v, fora, p } }""")
        if r["x"] > 1 or r["pg"] > 1 or r["fora"] or r["p"]: ok(f"{onde}: cabe em {w}x{h}", False, r)
    ok(f"{onde}: conferido em {len(LARGURAS)} larguras", True); pg.set_viewport_size({"width": 1180, "height": 860})


def com_sensores():
    global d
    d = pg.locator("#dialogo"); componentes = ["processador", "memoria", "armazenamento", "video", "placa-mae", "bateria", "windows", "logs"]
    ok("início mostra os 8 componentes", pg.locator("[data-componente]").count() == 8); ok("nada aparece como saudável antes de verificar", pg.locator("[data-estado=ok]").count() == 0 and "Funcionando bem" not in texto()); cabe("início")

    print("\nComponentes, um a um")
    for c in componentes:
        ir("#/"); pg.locator(f"[data-componente={c}]").click(); esperar("h => ['#/tarefa', h].includes(location.hash)", 5, "#/componente/" + c)
        if c not in ("bateria", "placa-mae"): ok(f"{c}: mostra o progresso", pg.get_by_role("progressbar").count() == 1)
        terminar("#/componente/" + c)
        ok(f"{c}: tem estado e resumo", pg.locator("#conteudo .estado").count() > 0 and len(pg.locator(".resumo").first.inner_text()) > 8); abrir_dobras(); limpo(c); cabe(c)
        ir("#/"); est = pg.locator(f"[data-componente={c}]"); ok(f"{c}: cartão do início atualizado", "Não verificado" not in est.inner_text(), est.inner_text())
    ir("#/componente/logs"); pg.locator("select").select_option("30"); terminar("#/tarefa", 5); terminar("#/componente/logs"); ok("logs: troca o período", "30 dias" in texto() or "30" in pg.locator(".medidores").inner_text())

    print("\nVerificar tudo")
    conferir_periodo = pg.locator("#conteudo select").input_value() == "30"; ok("logs: o seletor mostra o período lido", conferir_periodo); ir("#/"); botao("Verificar tudo").click(); pg.wait_for_selector(".passos li"); ok("progresso por componente", pg.locator(".passos li").count() == 8)
    botoes = pg.get_by_role("button", name="Encerrar"); botoes.click(); dialogo("Encerrar"); pg.get_by_text("Ainda não dá para encerrar").wait_for(); ok("não encerra com tarefa em andamento", True); dialogo("Voltar"); pg.wait_for_timeout(250)
    ir("#/reparos"); ok("faixa acompanha em outra tela", pg.locator("#faixa .mini").count() == 1); botao("Executar: Limpar cache de DNS").click(); dialogo("Simular"); pg.wait_for_timeout(300); ok("segunda tarefa é recusada com aviso", "Já existe uma tarefa" in pg.locator("#faixa").inner_text())
    pg.reload(); pg.wait_for_selector(".passos li"); ok("recarregar a janela retoma a tarefa", True)
    outra = nova_pagina(pg.context); outra.goto(BASE + "/"); outra.wait_for_selector(".passos li"); ok("janela nova acompanha a tarefa em andamento", True); outra.close()
    terminar("#/"); ok("início mostra quantos problemas há", re.search(r"^\d+ problemas? encontrado|^Nenhum problema pendente", titulo()), titulo()); limpo("início depois de verificar"); cabe("início depois de verificar"); ir("#/geral"); limpo("geral"); cabe("geral"); ok("lista os 8 componentes", pg.locator("[data-componente]").count() == 8)
    ir("#/componente/logs"); ok("logs: depois de Verificar tudo o seletor volta a 7 dias", pg.locator("#conteudo select").input_value() == "7"); ir("#/geral"); botao("Copiar resumo").click(); pg.get_by_text("Copiado").wait_for(); copia = pg.evaluate("navigator.clipboard.readText()"); ok("copia o resumo em texto", copia.startswith("Ravel-Cleanup, ") and "Processador:" in copia and not LIXO.search(copia), copia[:200])
    y = pg.evaluate("() => { const c = document.querySelector('#conteudo'); c.scrollTop = 400; return c.scrollTop }"); pg.locator("[data-componente=memoria]").evaluate("e => e.click()"); pg.wait_for_timeout(300); pg.go_back(); pg.wait_for_timeout(400); ok("Voltar devolve a rolagem", abs(pg.evaluate("document.querySelector('#conteudo').scrollTop") - y) < 3)

    print("\nCancelar")
    ir("#/"); botao("Verificar de novo").click(); pg.wait_for_selector(".passos li"); pg.wait_for_timeout(1200); botao("Cancelar").click(); pg.get_by_role("heading", name="Tarefa cancelada").wait_for(); ok("cancela a verificação", True); botao("Tentar de novo").click(); pg.wait_for_selector(".passos li"); botao("Cancelar").click(); pg.get_by_role("heading", name="Tarefa cancelada").wait_for(); ok("tentar de novo funciona", True)

    print("\nFazer uma geral (simulada)")
    ir("#/reparos"); botao("Fazer uma geral").click(); ok("lista o que será corrigido antes", d.locator("li").count() >= 3); d.get_by_role("button", name="Voltar").click(); pg.wait_for_timeout(300)
    ok("Voltar fecha e devolve o foco", not d.is_visible() and "Fazer uma geral" in pg.evaluate("document.activeElement.textContent"))
    botao("Fazer uma geral").dblclick(); pg.wait_for_timeout(500); ok("clique duplo não fecha a confirmação", d.is_visible()); pg.mouse.click(20, 400); pg.wait_for_timeout(300); ok("clicar fora fecha", not d.is_visible())
    botao("Fazer uma geral").click(); dialogo("Simular"); terminar("#/solucao", 180)
    ok("deixa claro que é simulação", titulo() == "Resultado da simulação" and "nada foi alterado" in texto()); limpo("geral simulada"); cabe("geral simulada")
    solucionador()

    print("\nTestes")
    ir("#/testes"); ok("endereço antigo de Testes cai no início", pg.locator(".principais").count() == 1); botao("Testar componentes").click(); pg.wait_for_selector(".pecas"); cabe("testar"); marcar("processador", "memoria"); botao("Testar 2 componentes").click(); pg.wait_for_selector(".cena.processador")
    ok("teste não mexe no computador e pode ser cancelado", botao("Cancelar").is_enabled()); pg.wait_for_selector(".cena.memoria", timeout=70000); pg.wait_for_selector(".agora-mesmo dd", timeout=30000); limpo("teste em andamento"); pg.wait_for_selector(".veredito", timeout=90000)
    ok("resultado das duas peças", pg.locator(".peca-testada").count() == 2 and "Cálculos errados" in texto() and "Posições com erro" in texto(), texto()[:300]); abrir_dobras(); limpo("resultado do teste"); cabe("resultado do teste")
    ir("#/componente/memoria"); pg.get_by_role("link", name="Testar", exact=True).click(); pg.wait_for_selector(".pecas"); ok("Testar da memória já vem só com ela", pg.locator(".pecas input:checked").evaluate_all("l => l.map(e => e.value)") == ["memoria"]); ir("#/relatorios"); ok("teste vira relatório", "Teste de componentes" in texto())

    print("\nSensores ao vivo")
    ir("#/sensores"); esperar("document.querySelectorAll('tbody tr').length > 5"); ok("lê o uso do processador", "%" in pg.locator(".vivos strong").nth(1).inner_text()); limpo("sensores"); cabe("sensores")
    for o in pg.locator("#filtro-sensor option").evaluate_all("l => l.map(e => e.value)"): pg.locator("#filtro-sensor").select_option(o); pg.wait_for_timeout(1100); ok(f"filtro {o}", pg.locator("tbody tr").count() > 0 and not LIXO.search(texto()))
    botao("Gravar em CSV").click(); botao("Parar gravação").wait_for(); ir("#/"); ok("avisa que está gravando em outra tela", "Gravando sensores" in pg.locator("#faixa").inner_text()); pg.wait_for_timeout(3500); pg.reload(); pg.locator("#faixa").get_by_text("Gravando sensores").wait_for(); ok("recarregar não perde a gravação", True)
    ir("#/sensores"); botao("Parar gravação").click(); pg.get_by_text("Gravação salva em").wait_for(); ok("salva a gravação", True)


def marcar(*ids):
    for i in pg.locator(".pecas input:not(:disabled)").all(): i.set_checked(i.get_attribute("value") in ids)


def simular_solucao():
    """Clica em Simular no problema aberto e espera o fim. Marca um item quando a solução pede escolha."""
    # Marca o resultado anterior: sem isso ele passa por novo enquanto a caixa de escolha ainda não abriu.
    pg.evaluate("document.querySelectorAll('.etapas').forEach(e => { e.dataset.velha = 1; })"); botao("Simular", True).click(); pg.wait_for_timeout(150)
    try: esperar("document.querySelector('#dialogo').open || document.querySelector('.andando') || document.querySelector('.etapas:not([data-velha])')", 15)
    except TimeoutError: return False
    if d.is_visible():
        if not d.locator("input").count(): dialogo("Voltar"); pg.wait_for_timeout(250); return None
        d.locator("input").first.check(); dialogo("Simular")
    esperar("!document.querySelector('.andando') && document.querySelector('.det .etapas:not([data-velha])')", 60); pg.wait_for_timeout(200); return True


def solucionador():
    print("\nSolucionador de problemas (simulado)")
    ir("#/solucionador"); ok("abre o solucionador", titulo() == "Solucionador de problemas"); chaves = pg.locator("[data-chave]").evaluate_all("l => l.map(e => e.dataset.chave)")
    if not chaves: ok("sem problemas, explica", "Nenhum problema" in texto(), texto()); return
    limpo("solucionador"); cabe("solucionador"); n = 0
    for c in chaves:
        pg.locator(f"[data-chave='{c}']").click(); t = pg.locator(".det").inner_text(); q = pg.locator(".det input[type=radio]:not(:disabled)").count(); ok(f"{c}: diz o que fazer, com impacto e duração", "O que fazer" in t and t.count("Impacto:") >= pg.locator(".det input[type=radio]").count() and not LIXO.search(t), t[:200])
        for i in range(q):
            pg.locator(".det input[type=radio]:not(:disabled)").nth(i).check(); r = simular_solucao(); n += 1
            if r is not None and not (r and "nada foi alterado" in pg.locator(".det").inner_text()): ok(f"{c}, solução {i + 1}: simula", False, pg.locator(".det").inner_text()[-200:])
    ok(f"{n} soluções simuladas na própria tela", n > 0 and pg.evaluate("location.hash").startswith("#/solucionador")); limpo("solucionador depois de simular")
    todos = pg.locator(".todos button")
    if todos.count(): todos.click(); ok("resolver todos lista as ações antes", d.locator("li").count() > 1 and "Impacto:" in d.inner_text()); dialogo("Simular"); pg.wait_for_selector(".andando"); ok("mostra barra e Cancelar", pg.get_by_role("progressbar").count() == 1 and botao("Cancelar").count() == 1); esperar("!document.querySelector('.andando')", 90); pg.locator(".det", has_text="nada foi alterado").wait_for(timeout=5000); ok("resolver todos simulado", "nada foi alterado" in texto())
    ir("#/geral"); l = pg.locator("#conteudo a[href^='#/solucionador/']").first; alvo = l.get_attribute("aria-label").replace("Resolver: ", ""); l.click(); pg.wait_for_timeout(300); ok("Resolver leva ao problema certo", pg.locator(".det h2").inner_text() in alvo, alvo)


def sem_sensores():
    """Não abre o driver de temperatura, então pode rodar ao mesmo tempo que a outra parte."""
    global d
    d = pg.locator("#dialogo"); ir("#/componente/windows"); botao("Verificar").click(); terminar("#/tarefa", 5); terminar("#/componente/windows")

    print("\nReparos, um a um (simulados)")
    ir("#/reparos"); cabe("reparos"); ids = pg.locator("[data-reparo]").evaluate_all("l => l.map(e => e.dataset.reparo)"); ok("catálogo completo", len(ids) >= 15, ids)
    for i in ids:
        ir("#/reparos"); pg.locator(f"[data-reparo={i}]").click(); esperar("document.querySelector('#dialogo').open", 8); t = d.inner_text()
        if d.locator("input").count(): dialogo("Simular"); pg.wait_for_timeout(300); ok(f"{i}: pede para marcar", "Marque ao menos um item" in d.inner_text()); d.locator("input").first.check()
        elif d.get_by_role("button", name="Simular", exact=True).count() == 0: ok(f"{i}: explica que não há o que escolher", len(t) > 40, t); dialogo("Voltar"); pg.wait_for_timeout(250); continue
        dialogo("Simular"); terminar("#/reparo"); r = texto()
        sem_grbkp = i == "grbkp-abrir" and "não está em nenhum disco" in r  # depende do SSD conectado
        ok(f"{i}: mostra impacto e simula", sem_grbkp or "Impacto:" in t and "Duração:" in t and "nada foi alterado" in r and ": simulado" in r and not LIXO.search(r), r[-160:])
    cabe("resultado do reparo")

    print("\nInicialização")
    ir("#/inicializacao"); cabe("inicialização"); f = pg.locator("form").first; n = f.locator("input").count()
    f.locator("button[type=submit]").click(); ok("pede para marcar um programa", "Marque ao menos um programa" in pg.locator("#faixa").inner_text())
    f.locator("input").nth(0).check(); f.locator("input").nth(1).check(); ok("o botão conta os marcados", "2 marcados" in f.locator("button[type=submit]").inner_text()); f.get_by_role("button", name="Marcar todos").click(); ok("marca todos", f.locator("input:checked").count() == n); f.get_by_role("button", name="Desmarcar todos").click(); ok("desmarca todos", f.locator("input:checked").count() == 0)
    for k, verbo in ((0, "desativar"), (1, "reativar")):
        ir("#/inicializacao"); f = pg.locator("form").nth(k)
        if not f.locator("input").count(): print("      sem itens para", verbo); continue
        f.locator("input").first.check(); f.locator("button[type=submit]").click(); ok(f"{verbo}: diz quais programas", "Programas: " in d.inner_text()); dialogo("Simular"); terminar("#/reparo"); ok(f"{verbo}: simulado", ": simulado" in texto(), texto())

    print("\nEvolução dos discos")
    ir("#/historico"); pg.get_by_role("heading", name="Evolução dos discos").wait_for(); pg.wait_for_timeout(400)
    if not pg.locator("#conteudo h2").count():  # computador novo: ainda sem histórico
        t = pg.locator("#conteudo").inner_text(); ok("histórico vazio explica o que fazer", "disco" in t.lower().replace("evolução dos discos", "") and not LIXO.search(t), t)
        ir("#/"); pg.locator("[data-componente=armazenamento]").click(); esperar("location.hash === '#/componente/armazenamento'"); ir("#/historico")
    pg.wait_for_selector("#conteudo h2"); cabe("histórico")
    for s in range(pg.locator("#conteudo select").count()):
        for o in pg.locator("#conteudo select").nth(s).locator("option").evaluate_all("l => l.map(e => e.value)"): pg.locator("#conteudo select").nth(s).select_option(o)
    abrir_dobras(); limpo("histórico")

    print("\nRelatórios")
    ir("#/relatorios"); pg.wait_for_selector(".linhas li"); cabe("relatórios"); tipos = pg.locator("#conteudo select option").evaluate_all("l => l.map(e => e.value).filter(Boolean)")
    for t in tipos:
        ir("#/relatorios"); pg.wait_for_selector(".linhas li"); pg.locator("#conteudo select").select_option(t); l = pg.locator(".linhas li").first
        if t == "Gravação de sensores":
            with pg.expect_download() as x: l.get_by_role("link", name="Baixar CSV").click()
            linhas = Path(x.value.path()).read_text(encoding="utf-8-sig").splitlines(); ok("CSV baixado tem cabeçalho e leituras", linhas[0].startswith("dataHora;") and len(linhas) > 50 and len({x.split(";")[0] for x in linhas[1:]}) >= 3, linhas[:2]); continue
        with pg.context.expect_page() as x: l.get_by_role("link", name="Versão para imprimir").click()
        x.value.wait_for_load_state(); h = x.value.locator("body").inner_text(); ok(f"{t}: versão para imprimir", len(h) > 150 and not LIXO.search(h), h[:120]); x.value.close()
        l.get_by_role("link", name="Abrir").click(); pg.wait_for_timeout(400); ok(f"{t}: abre na tela", titulo() == t or t.startswith("Reparo"), titulo()); abrir_dobras(); limpo("relatório " + t); ok(f"{t}: relatório salvo não oferece reparo nem leva ao estado atual", pg.locator("#conteudo [data-reparo],#conteudo [data-componente],#conteudo a[href='#/inicializacao']").count() == 0)

    print("\nTeclado, rotas e movimento")
    ir("#/"); pg.reload(); pg.wait_for_selector("[data-componente]"); vistos = []
    for _ in range(24): pg.keyboard.press("Tab"); vistos.append(pg.evaluate("() => { const e = document.activeElement, s = getComputedStyle(e); return e === document.body ? ['', true] : [e.textContent.trim().slice(0, 30), s.outlineStyle !== 'none' && parseFloat(s.outlineWidth) >= 2] }"))
    ok("Tab passa por tudo, com foco visível", all(v[1] for v in vistos if v[0]) and all(any(n in v[0] for v in vistos) for n in ("Encerrar", "Solucionador de problemas" if pg.locator("#conteudo .destaque").inner_text().startswith("Solucionador") else "Fazer uma geral", "Verificar", "Processador", "Logs do Windows", "Relatórios")), vistos)
    ir("#/reparos"); pg.locator("#conteudo").get_by_role("button", name="Fazer uma geral").focus(); pg.keyboard.press("Enter"); ok("Enter abre a confirmação com foco em Voltar", pg.evaluate("document.activeElement.textContent") == "Voltar"); pg.keyboard.press("Escape"); pg.wait_for_timeout(300); ok("Esc fecha a confirmação", not d.is_visible())
    ir("#/reparos"); pg.keyboard.press("Escape"); pg.wait_for_timeout(300); ok("Esc volta ao início", pg.evaluate("location.hash") == "#/")
    for r in ("#/naoexiste", "#/componente/xyz", "#/relatorio/nao-existe", "#/relatorio/%E0%A4%A", "#/__proto__"): ir(r); pg.wait_for_timeout(300); ok(f"rota inválida {r}", len(titulo()) > 3)
    pg.emulate_media(reduced_motion="reduce"); ir("#/"); ir("#/reparos"); ok("movimento reduzido: botões não se mexem", pg.evaluate("parseFloat(getComputedStyle(document.querySelector('#conteudo button')).transitionDuration)") < .01); pg.emulate_media(reduced_motion="no-preference")


def encerrar():
    print("\nEncerrar")
    ir("#/"); pg.get_by_role("button", name="Encerrar").click(); dialogo("Encerrar"); pg.get_by_role("heading", name="Ravel-Cleanup encerrado").wait_for(); ok("mostra que encerrou", True)
    try: ok("o programa sai", proc.wait(15) == 0, proc.returncode)
    except subprocess.TimeoutExpired: ok("o programa sai", False)


def solucoes_previa(d):
    """Aqui o pedido vai de verdade, para a prévia: nada roda no computador."""
    fim = lambda: (esperar("!document.querySelector('.andando')", 40), pg.wait_for_timeout(600)); det = lambda: pg.locator(".det").inner_text(); abre = lambda c: pg.locator(f"[data-chave='{c}']").click()
    ok("início conta problemas, com três botões sem legenda", re.match(r"\d+ problemas encontrados", titulo()) and pg.locator(".principais > button").count() == 3 and pg.locator(".principais p").count() == 0, titulo()); botao("Solucionador de problemas").click(); pg.wait_for_timeout(300); cabe("solucionador ruim")
    y = pg.evaluate("() => { const b = document.querySelector('.todos button').getBoundingClientRect(), l = document.querySelector('.duplo nav button').getBoundingClientRect(); return b.bottom <= l.top + 2 && b.bottom < innerHeight }"); ok("Resolver os automáticos fica no topo", y)
    abre("volume-sujo-D"); ok("disco com defeito trava o reparo", pg.locator(".det input[type=radio]:not(:disabled)").count() == 0 and botao("Tentar esta solução").is_disabled()); pg.locator(".det .aviso input").check(); ok("backup confirmado libera", pg.locator(".det input[type=radio]:not(:disabled)").count() == 2 and botao("Tentar esta solução").is_enabled())
    abre("sem-reiniciar"); botao("Tentar esta solução").click(); ok("reiniciar pede confirmação", d.is_visible() and "Salve o que estiver aberto" in d.inner_text() and pg.evaluate("document.activeElement.textContent") == "Voltar"); dialogo("Voltar"); pg.wait_for_timeout(250)
    abre("mem-alta"); botao("Tentar esta solução").click(); d.locator("input").first.wait_for(); ok("fechar programas não vem com nada marcado", d.locator("input:checked").count() == 0); dialogo("Voltar"); pg.wait_for_timeout(250)
    pg.route("**/escolhas/**", lambda r: r.fulfill(status=500, content_type="application/json", body='{"erro":"A lista não abriu."}')); abre("mem-alta"); botao("Tentar esta solução").click(); pg.wait_for_timeout(400); ok("lista que não abre avisa o motivo", "lista não abriu" in pg.locator("#faixa").inner_text(), pg.locator("#faixa").inner_text()); pg.unroute("**/escolhas/**")
    ir("#/solucionador/sem-reiniciar"); abre("dispositivos-erro"); botao("Tentar esta solução").click(); pg.wait_for_selector(".andando"); ir("#/"); ok("em outra tela, a faixa acompanha", pg.locator("#faixa .mini").count() == 1); ir("#/solucionador"); ok("de volta ao solucionador, sem faixa", pg.locator("#faixa .mini").count() == 0 and pg.locator(".andando").count() == 1)
    pg.reload(); pg.wait_for_selector(".andando"); ok("recarregar volta ao andamento", pg.evaluate("location.hash").startswith("#/solucionador")); fim(); t = det(); ok("ao terminar, continua no problema escolhido", pg.locator(".det h2").inner_text() != "" and pg.evaluate("decodeURIComponent(location.hash)") == "#/solucionador/dispositivos-erro" and pg.locator("[aria-current=true][data-chave]").get_attribute("data-chave") == "dispositivos-erro", pg.evaluate("location.hash")); ok("tenta a segunda quando a primeira não basta", "Resolvido" in t and "Não bastou. " in t and "O problema continua" in t, t)
    n = pg.locator(".todos button").inner_text(); botao(n).click(); dialogo(n.replace(" automáticos", "")); pg.wait_for_selector(".andando"); botao("Cancelar").click(); fim(); ok("cancelar devolve os problemas", "Cancelado" in texto() and pg.locator(".todos button").count() == 1, det())
    botao(n).click(); dialogo(n.replace(" automáticos", "")); pg.wait_for_selector(".andando"); fim(); ok("resolve todos", pg.locator(".todos button").count() == 0 and "Resolvido" in texto() and "Feito, confirmar depois" in texto(), texto()[:400]); limpo("solucionador"); cabe("solucionador resolvido")
    ir("#/"); ok("início desconta o que foi tratado", titulo().startswith("8 "), titulo())


def testes_previa(cenario):
    cenario("ruim"); botao("Testar componentes").click(); pg.wait_for_selector(".pecas"); ok("bateria que não existe vem travada", pg.locator(".pecas input:disabled").count() == 1 and "não tem bateria" in texto()); cabe("testar")
    botao("Desmarcar todos").click(); pg.locator(".escolher button[type=submit]").click(); ok("sem nada marcado, avisa", "Marque ao menos um" in pg.locator("#faixa").inner_text()); pg.locator(".pecas input").first.focus(); pg.keyboard.press("Space"); ok("um só: o botão diz qual", botao("Testar processador").count() == 1)
    antes = pg.locator("[data-tempo=rapidoSegundos]").inner_text(); botao("Marcar todos").click(); ok("o tempo acompanha a escolha", pg.locator("[data-tempo=rapidoSegundos]").inner_text() != antes); botao("Testar 5 componentes").click(); vistas = set(); pg.wait_for_selector(".cena"); vistas.add("processador")
    ir("#/"); ok("em outra tela, a faixa acompanha o teste", pg.locator("#faixa .mini").count() == 1); pg.locator("#faixa").get_by_role("button", name="Acompanhar").click(); pg.reload(); pg.wait_for_selector(".cena"); ok("recarregar volta à animação", True); cabe("teste em andamento")
    fim = time.time() + 40
    while time.time() < fim and not pg.locator(".veredito").count(): vistas.add(pg.evaluate("() => { const c = document.querySelector('.cena'); return c && c.classList[1] + (c.querySelector('.braco') ? '-hd' : '') }")); pg.wait_for_timeout(120)
    ok("cada peça tem a sua animação", {"memoria", "armazenamento", "armazenamento-hd", "video", "placa-mae"} <= vistas, vistas); ok("resultado: problemas antes dos gargalos", pg.locator("h2").all_inner_texts()[:3] == ["2 problemas e 1 gargalo", "Problemas", "Gargalo"], pg.locator("h2").all_inner_texts()); ok("cada ponto diz o que fazer", pg.locator(".ponto .fazer").count() == 3); abrir_dobras(); limpo("resultado ruim"); cabe("resultado ruim")
    botao("Copiar resumo").click(); pg.get_by_text("Copiado").wait_for(); t = pg.evaluate("navigator.clipboard.readText()"); ok("copia o resultado do teste", "[Gargalo]" in t and "Processador:" in t and not LIXO.search(t), t[:200]); ir("#/relatorios"); pg.locator("li[data-tipo='Teste de componentes']").first.get_by_role("link", name="Abrir").click(); pg.wait_for_selector(".veredito"); limpo("relatório do teste"); ok("relatório não oferece ações", pg.locator(".pontos .botao").count() == 0)
    ir("#/testar"); pg.wait_for_selector(".pecas"); botao("Testar 5 componentes").click(); pg.wait_for_selector(".cena.memoria"); botao("Cancelar").click(); pg.wait_for_selector(".veredito", timeout=10000); ok("cancelar no meio mostra o que já foi testado", "Cancelado antes do fim" in texto() and pg.locator(".peca-testada").count() == 1); limpo("teste cancelado")
    ir("#/testar"); pg.wait_for_selector(".pecas"); botao("Testar 5 componentes").click(); pg.wait_for_selector(".cena"); botao("Cancelar").click(); pg.get_by_role("heading", name="Tarefa cancelada").wait_for(); ok("cancelar no começo não inventa resultado", "Parte dos reparos" not in texto())
    cenario("saudavel"); ir("#/testar"); pg.wait_for_selector(".pecas"); botao("Testar 6 componentes").click(); pg.wait_for_selector(".cena.memoria"); botao("Cancelar").click(); pg.wait_for_selector(".veredito", timeout=10000); botao("Copiar resumo").click(); pg.get_by_text("Copiado").wait_for(); t = pg.evaluate("navigator.clipboard.readText()")
    ok("cancelado não vira tudo certo, nem no texto copiado", "Está tudo" not in texto() + t and "Não foram testados: Memória" in t and pg.locator(".veredito .estado.desconhecido").count() == 1, t[:300])
    pg.emulate_media(reduced_motion="reduce"); cenario("saudavel"); ir("#/testar"); pg.wait_for_selector(".pecas"); botao("Testar 6 componentes").click(); pg.wait_for_selector(".cena"); ok("movimento reduzido: nada gira nem corre", pg.evaluate("[...document.querySelectorAll('.cena *')].every(e => ['none', 'acende'].includes(getComputedStyle(e).animationName))")); pg.wait_for_selector(".veredito", timeout=40000); pg.emulate_media(reduced_motion="no-preference"); ok("tudo certo é dito com todas as letras", "Está tudo funcionando bem" in texto() and pg.locator(".veredito .estado.ok").count() == 1); cabe("resultado bom")
    cenario("nulos"); ir("#/testar"); pg.wait_for_selector(".pecas"); marcar("video", "placa-mae"); botao("Testar 2 componentes").click(); pg.wait_for_selector(".veredito", timeout=40000); ok("o que não deu para ler não vira saudável", pg.locator(".veredito .estado.desconhecido").count() == 1 and "Está tudo" not in texto()); limpo("resultado sem leitura")


def volta_previa():
    """O voltar fica no topo, fora da área que rola: numa tela longa ele não pode sumir."""
    v, i = pg.locator("#voltar"), pg.locator("#inicio"); esta = lambda: pg.evaluate("location.hash || '#/'")
    def clicar(b): b.click(); pg.wait_for_timeout(300)
    ir("#/"); ok("início não mostra o voltar", not v.is_visible() and not i.is_visible())
    for rota in ("#/geral", "#/componente/logs", "#/teste", "#/relatorios"):
        ir("#/"); ir(rota); pg.evaluate("() => { const c = document.querySelector('#conteudo'); c.scrollTop = c.scrollHeight }"); r = v.bounding_box()
        ok(f"{rota}: voltar à vista no canto, mesmo no fim da tela", r and r["x"] < 60 and r["y"] < 60 and pg.evaluate("() => { const r = voltar.getBoundingClientRect(); return document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2).closest('#voltar') !== null }"), r)
        clicar(v); ok(f"{rota}: volta para o início", esta() == "#/", esta())
    ir("#/relatorios"); ok("vindo do início, só um botão", v.is_visible() and not i.is_visible())
    pg.get_by_role("link", name="Abrir", exact=True).first.click(); pg.wait_for_timeout(400); rel = esta(); ok("abriu um relatório", rel.startswith("#/relatorio/"), rel)
    clicar(v); ok("voltar leva à tela anterior", esta() == "#/relatorios", esta()); clicar(v); ok("e depois ao início", esta() == "#/", esta())
    ir("#/geral"); ir("#/componente/logs"); ok("tela mais funda também tem o início", i.is_visible()); clicar(i); ok("início vai direto", esta() == "#/", esta())
    ir("#/testar"); botao("Testar 5 componentes").click(); terminar("#/teste", 60); clicar(v); ok("depois do teste, volta para a escolha e não para a tarefa", esta() == "#/testar", esta()); clicar(v); ok("sem ficar indo e vindo", esta() == "#/", esta())
    ir("#/relatorios"); ir(rel); pg.reload(); pg.wait_for_selector("#conteudo h1"); pg.wait_for_timeout(300); clicar(v); ok("janela recarregada volta para o início", esta() == "#/", esta())
    ir("#/geral"); ir("#/componente/logs")
    for w, h in LARGURAS:
        pg.set_viewport_size({"width": w, "height": h}); pg.wait_for_timeout(60)
        ok(f"topo sem sobreposição em {w}", pg.evaluate("() => { const r = [...document.querySelectorAll('#volta a, header .logo, #encerrar')].filter(e => e.getClientRects().length).map(e => e.getBoundingClientRect()); return r.length >= 3 && r.every((x, n) => x.left >= 0 && x.right <= innerWidth && (!n || x.left >= r[n - 1].right)) }"))
    pg.set_viewport_size({"width": 1180, "height": 860}); ir("#/")


def previa():
    d = pg.locator("#dialogo")
    def cenario(c): ir("#/"); pg.goto(f"{BASE}/?previa={c}"); pg.wait_for_timeout(500)
    if a.parte != 1: testes_previa(cenario)
    if a.parte != 1: cenario("ruim"); botao("Verificar tudo").click(); terminar("#/", 30); volta_previa()
    if a.parte == 2: return
    cenario("nulos"); ok("avisa que falta permissão", "sem permissão de administrador" in texto()); botao("Verificar tudo").click(); terminar("#/", 30); ir("#/geral"); limpo("nulos"); ir("#/"); ok("sem leitura vira 'não disponível'", "não disponível" in texto() and pg.locator("[data-estado=desconhecido]").count() > 0); cabe("nulos")
    cenario("ruim"); botao("Verificar tudo").click(); terminar("#/", 30); ir("#/geral"); ok("crítico aparece primeiro", "critico" in pg.locator(".linhas .estado").first.get_attribute("class")); ir("#/"); ok("cartão crítico destacado", pg.locator("[data-estado=critico]").count() >= 1); cabe("ruim"); solucoes_previa(d)
    ir("#/reparos"); pg.locator("[data-reparo=rede-redefinir]").click(); d.get_by_role("button", name="Executar", exact=True).click(); terminar("#/reparo", 30); ok("sem ponto de restauração o avançado não roda", "não executado" in texto()); pg.locator("[data-sem-ponto]").click(); ok("avisa o risco antes de insistir", "não há como desfazer" in d.inner_text()); dialogo("Voltar")
    pg.wait_for_timeout(250); ir("#/reparos"); pg.locator("[data-reparo=chkdsk-agendar]").click(); d.get_by_role("button", name="Executar", exact=True).click(); pg.wait_for_selector("[data-com-backup]", timeout=30000); pg.locator("[data-com-backup]").click(); dialogo("Executar")
    pg.wait_for_selector("[data-sem-ponto]", timeout=30000); pg.locator("[data-sem-ponto]").click(); dialogo("Executar"); pg.wait_for_timeout(600); terminar("#/reparo", 30); ok("backup e sem ponto valem juntos", pg.locator("[data-com-backup],[data-sem-ponto]").count() == 0 and "Agendado" in texto(), texto()[:300])
    pg.wait_for_timeout(250); ir("#/reparos"); pg.locator("[data-reparo=sfc]").click(); d.get_by_role("button", name="Executar", exact=True).click(); pg.wait_for_selector(".tarefa pre:not([hidden])"); ok("mostra as linhas do comando", True); botao("Cancelar").click(); terminar("#/reparo", 30); ok("reparo cancelado no meio fica claro", titulo() == "Reparo cancelado no meio" and "não foi feito" in texto())
    cenario("erro"); botao("Verificar tudo").click(); pg.get_by_role("heading", name="A tarefa parou com erro").wait_for(); ok("erro mostra o motivo", "Acesso negado" in texto())
    cenario("ocupado"); botao("Verificar tudo").click(); pg.wait_for_timeout(500); ok("ocupado avisa", "Já existe uma tarefa" in pg.locator("#faixa").inner_text())
    cenario("queda"); botao("Verificar tudo").click(); pg.get_by_role("heading", name="A tarefa parou com erro").wait_for(timeout=30000); ok("tarefa sumida não vira sucesso", "não tem mais o registro" in texto())
    cenario("sessao"); pg.get_by_role("heading", name="Sessão encerrada").wait_for(); ok("sessão vencida explica o que fazer", "abra o Ravel-Cleanup de novo" in texto())
    

barrados, erros = [], []
with socket.socket() as x: x.bind(("127.0.0.1", 0)); porta = x.getsockname()[1]
if a.previa: proc = subprocess.Popen([sys.executable, str(RAIZ / "testes/previa.py"), str(porta)], stdout=subprocess.PIPE); proc.stdout.readline(); BASE = entrada = f"http://127.0.0.1:{porta}"
else:
    proc = subprocess.Popen([a.exe, "--sem-navegador", "--mostrar-link"], stdout=subprocess.PIPE, text=True, encoding="utf-8", creationflags=0x08000000)
    entrada = next(l.strip() for l in proc.stdout if "convite=" in l); BASE = entrada.split("/entrar")[0]; threading.Thread(target=lambda: [None for _ in proc.stdout], daemon=True).start()
ini = time.time()
try:
    with sync_playwright() as pw:
        nav = pw.chromium.launch(channel="msedge", headless=True); ctx = nav.new_context(viewport={"width": 1180, "height": 860}, permissions=["clipboard-read", "clipboard-write"], accept_downloads=True, locale="pt-BR")
        if not a.previa: ctx.route(re.compile(r"/api/(reparos/executar|problemas/resolver|solucionador)"), barrar)
        pg = nova_pagina(ctx); pg.goto(entrada); pg.wait_for_selector("[data-componente]")
        try:
            if a.previa: previa()
            else:
                if a.parte != 2: com_sensores()
                if a.parte != 1: sem_sensores()
                encerrar()
        except Exception as e: ok("roteiro completo", False, str(e)[:600])
        if not a.previa:
            ok("nenhum reparo de verdade foi pedido", not barrados, barrados)
            ruins = [e for e in erros if not re.search(r"status of (404|409)|ERR_CONNECTION|ERR_INCOMPLETE", e)]; ok("console sem erros", not ruins, ruins[:5])
        nav.close()
finally:
    if proc.poll() is None: proc.terminate()
print(f"\n{feitos} conferências em {time.time() - ini:.0f} s. FALHAS: {len(falhas)}"); [print(" -", f) for f in falhas]
sys.exit(bool(falhas))
