"""Refaz os prints do manual com os dados fictícios de testes/previa.py. Uso: python docs/manual/tirar_prints.py; depois, gerar_manual.py."""
import io, re, subprocess, sys
from pathlib import Path
from PIL import Image
from playwright.sync_api import sync_playwright
AQUI = Path(__file__).resolve().parent; RAIZ = AQUI.parents[1]


def tirar(parte):
    porta = str(18996 + parte); base = "http://127.0.0.1:" + porta
    previa = subprocess.Popen([sys.executable, "-B", str(RAIZ / "testes/previa.py"), porta], stdout=subprocess.PIPE, cwd=RAIZ); previa.stdout.readline()
    try:
        with sync_playwright() as pw:
            n = pw.chromium.launch(channel="msedge", headless=True); pg = n.new_page(viewport={"width": 1180, "height": 860}, device_scale_factor=1.6, locale="pt-BR"); pg.set_default_timeout(12000)
            d = pg.locator("#dialogo")

            def chegar(h):
                for _ in range(900):
                    if pg.evaluate("location.hash") == h: return pg.wait_for_timeout(500)
                    pg.wait_for_timeout(50)
                raise TimeoutError("não chegou em " + h)

            def foto(k):
                pg.mouse.move(2, 2); pg.wait_for_timeout(200)
                Image.open(io.BytesIO(pg.screenshot())).convert("RGB").resize((1534, 1118), Image.LANCZOS).save(AQUI / f"{k}.jpg", quality=90, subsampling=0, optimize=True)

            def vai(h, t=500): pg.evaluate("h => { location.hash = h }", h); pg.wait_for_timeout(t)
            def botao(nome, onde=pg): onde.get_by_role("button", name=nome, exact=True).first.click()
            def rolar(js): pg.evaluate(js + ".scrollIntoView()")
            pg.goto(base + ("/" if parte == 0 else "/?previa=ruim")); pg.wait_for_selector("[data-componente]"); pg.wait_for_timeout(400)
            if parte == 0:
                foto("inicio0"); botao("Verificar tudo"); pg.wait_for_selector(".passos li"); pg.wait_for_timeout(2600); foto("progresso"); chegar("#/"); foto("inicio1"); vai("#/geral"); foto("geral")
                for c in ("processador", "memoria", "armazenamento", "video", "placa-mae", "windows", "logs"): vai("#/componente/" + c); foto("c-" + c)
                vai("#/historico"); foto("historico")
            elif parte == 1:
                botao("Fazer uma geral"); pg.wait_for_timeout(500); foto("sol-dialogo"); botao("Fazer uma geral", d); chegar("#/solucao"); foto("solucao")
                vai("#/componente/windows"); vai("#/inicializacao"); pg.locator("form input").nth(4).check(); foto("inicializacao"); vai("#/relatorios"); foto("relatorios"); vai("#/"); botao("Encerrar"); pg.wait_for_timeout(700); foto("encerrar")
            elif parte == 2:
                vai("#/reparos"); foto("reparos"); rolar("[...document.querySelectorAll('h2')].at(-1)"); foto("reparos2")
                vai("#/"); vai("#/reparos"); pg.locator("li", has_text="fila de impress").get_by_role("button").click(); pg.wait_for_timeout(500); foto("rep-dialogo"); botao("Simular", d); chegar("#/reparo"); foto("rep-resultado")
                vai("#/testar"); foto("teste-escolha"); botao("Testar 5 componentes"); pg.wait_for_selector(".cena.armazenamento"); pg.wait_for_timeout(1500); foto("teste-andamento"); pg.wait_for_selector(".veredito", timeout=40000); pg.wait_for_timeout(500); foto("teste-resultado")
                vai("#/relatorios"); pg.locator("li", has_text="completa").first.get_by_role("link", name="Abrir", exact=True).click(); pg.wait_for_timeout(700); foto("relatorio")
                vai("#/sensores", 14000); botao("Gravar em CSV"); pg.wait_for_timeout(2500); foto("sensores")
            if parte == 3:
                vai("#/"); pg.get_by_role("button", name=re.compile("^Verificar (tudo|de novo)$")).first.click(); pg.wait_for_selector(".passos li"); chegar("#/"); vai("#/solucionador"); abre = lambda c: (pg.locator(f"[data-chave='{c}']").click(), pg.wait_for_timeout(300))
                abre("espaco-baixo"); foto("s-tela"); abre("volume-sujo-D"); foto("s-backup"); abre("mem-alta"); botao("Tentar esta solução"); d.locator("input").first.wait_for(); d.locator("input").nth(1).check(); pg.wait_for_timeout(300); foto("s-escolha"); botao("Voltar", d); pg.wait_for_timeout(300)
                abre("dispositivos-erro"); botao("Tentar esta solução"); pg.get_by_text("Não bastou.").first.wait_for(); pg.wait_for_timeout(1200); foto("s-andamento")
            n.close()
    finally: previa.terminate()


if len(sys.argv) > 1: tirar(int(sys.argv[1]))
else: raise SystemExit(max(p.wait() for p in [subprocess.Popen([sys.executable, "-B", __file__, str(i)]) for i in range(4)]))
