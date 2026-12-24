"""Gera "Ravel-Manual.pdf" na raiz da pasta. Uso: python docs/manual/gerar_manual.py (precisa de Playwright, PyMuPDF e Edge)."""
import pathlib
import pymupdf
from playwright.sync_api import sync_playwright
aqui = pathlib.Path(__file__).resolve().parent; raiz = aqui.parents[1]
with sync_playwright() as pw:
    n = pw.chromium.launch(channel="msedge", headless=True); p = n.new_page(); p.goto((aqui / "manual.html").as_uri())
    faltam = p.evaluate("[...document.images].filter(i=>!i.naturalWidth).map(i=>i.src)")
    if faltam: raise SystemExit(f"Imagens que faltam: {faltam}")
    saida = raiz / "Ravel-Manual.pdf"
    pdf = lambda: p.pdf(path=saida, format="A4", prefer_css_page_size=True, print_background=True, outline=True, tagged=True, display_header_footer=True, header_template="<span></span>",
          footer_template='<div style="width:100%;font:8pt Segoe UI;color:#55705d;padding:0 17mm;display:flex;justify-content:space-between"><span>Ravel-Cleanup: manual de uso</span><span class="pageNumber"></span></div>')
    pdf()
    with pymupdf.open(saida) as d: paginas = {"".join(x["text"] for x in l["spans"]).strip(): i for i, pg in enumerate(d, 1) for b in pg.get_text("dict")["blocks"] for l in b.get("lines", []) if l["spans"][0]["size"] > 17}
    p.evaluate("ps=>document.querySelectorAll('.sumario a').forEach(a=>a.lastChild.textContent=ps[a.firstChild.textContent]??'')", paginas)
    pdf(); n.close()
