"""Desenha as variações do logo (SVG) e a folha de comparação. O logo em uso no app é a cópia de 6-pulso-bloco.svg em wwwroot/img/logo.svg. Uso: python icone/variacoes/gerar_variacoes.py"""
import re
from pathlib import Path
from playwright.sync_api import sync_playwright
A = Path(__file__).resolve().parent; WWW = A.parents[1] / "src/RavelCleanup/wwwroot"; atual = (A / "0-anterior.svg").read_text(encoding="utf-8")
LIMA = "#c6f432"; fino = re.search(r'<g transform="translate\(171 118\)".*?</g>', atual, re.S).group(0)
# Letras pesadas, altura 100, desenhadas de pé: (caminho, largura)
L = {"R": ("M0 0H91C112 0 124 11 124 28V36C124 53 113 63 95 64L127 100H93L61 64H28V100H0V29H28V43H87C93 43 96 40 96 35V29C96 24 93 21 87 21H0Z", 127),
     "A": ("M46 0H84L130 100H99L91 82H38L30 100H0ZM65 22 83 62H46Z", 130), "V": ("M0 0H31L65 73 98 0H129L84 100H46Z", 129),
     "E": ("M0 0H106V21H0ZM0 29H28V40H96V60H28V79H106V100H0Z", 106), "L": ("M0 0H28V79H100V100H0Z", 100),
     "C": ("M24 0H106V21H36Q28 21 28 29V71Q28 79 36 79H106V100H24Q0 100 0 76V24Q0 0 24 0Z", 106),
     "N": ("M0 0H36L90 64V0H118V100H82L28 36V100H0Z", 118), "U": ("M0 0H28V71Q28 79 36 79H82Q90 79 90 71V0H118V76Q118 100 94 100H24Q0 100 0 76Z", 118),
     "P": ("M0 0H91C112 0 124 11 124 29V39C124 57 112 68 91 68H28V100H0V29H28V47H87C93 47 96 44 96 38V31C96 24 93 21 87 21H0Z", 124)}
def palavra(t, xs, cor="#fff", troca={}): return f'<g fill="{cor}" fill-rule="evenodd">' + "".join(troca.get(c) or f'<path transform="translate({x})" d="{L[c][0]}"/>' for c, x in zip(t, xs)) + "</g>"
RAVEL = (0, 131, 224, 361, 476); CLEANUP = (0, 116, 224, 330, 466, 594, 722)  # fim em 576 e 846
# Monograma GR do Grupo Ravel, já inclinado; altura 100, largura 255.
GR = '<path transform="scale(.216) translate(-42 -72)" d="M565 72H285C180 72 100 140 75 245L45 385C30 465 90 535 185 535H657L682 350Q688 338 705 338H815Q822 338 828 346L975 528Q980 535 988 535H1110L940 338H1030C1150 338 1222 275 1222 185C1222 110 1165 72 1090 72H628V175H1060C1080 175 1092 188 1092 210C1092 238 1075 255 1045 255H324V348H583L568 430H232C195 430 172 400 180 365L203 262C210 210 250 175 300 175H565Z" fill="#fff"/>'
inc = lambda x, corpo: f'<g transform="matrix(1 0 -.231 1 {x} 0)">{corpo}</g>'
esc = lambda x, y, k, corpo: f'<g transform="translate({x} {y}) scale({k})">{corpo}</g>'
def svg(vb, corpo): return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{vb}" role="img" aria-label="Ravel-Cleanup">{corpo}</svg>\n'
pulso = f'<path d="M0 133.500H56L74 113 98 154 114 126 121 133.500H152" fill="none" stroke="{LIMA}" stroke-width="7" stroke-linejoin="round"/>'
pulso6 = f'<path d="M0 144H46L66 121 91 165 109 134 117 144H146" fill="none" stroke="{LIMA}" stroke-width="10" stroke-linejoin="round"/>'
visto = f'<path transform="translate(224)" fill="{LIMA}" d="M0 0H31L65 73 111.500 -30H142.500L84 100H46Z"/>'
V = [("0-anterior", "Anterior", "O primeiro logo do programa.", atual),
     ("1-irmao-gr-bkp", "Irmão do GR BKP", "O monograma GR seguido do nome, na mesma construção do GR BKP.", svg("0 0 1140 100", GR + inc(288, palavra("CLEANUP", CLEANUP)))),
     ("2-pulso", "Pulso", "O traço vira a linha de batimento que já existe no ícone e no carregamento.", svg("0 0 616 160", inc(35, palavra("RAVEL", RAVEL) + pulso + fino))),
     ("3-bloco", "Bloco", "As duas palavras com o mesmo peso e a mesma largura.", svg("0 0 622 186", inc(43, palavra("RAVEL", RAVEL) + esc(0, 116, .681, palavra("CLEANUP", CLEANUP, LIMA))))),
     ("4-visto", "Visto", "O V é um sinal de conferido.", svg("0 -32 616 182", inc(35, palavra("RAVEL", RAVEL, troca={"V": visto}) + fino.replace("translate(171 118)", "translate(174 118)")))),
     ("5-institucional", "Institucional", "Segue a montagem do logo do Grupo Ravel: GR ao lado do nome.", svg("0 0 580 100", GR + inc(290, esc(0, 0, .497, palavra("RAVEL", RAVEL)) + esc(0, 62, .338, palavra("CLEANUP", CLEANUP, LIMA))))),
     ("6-pulso-bloco", "Pulso + Bloco (escolhido)", "Une a 2 e a 3: o pulso entra no CLEANUP pesado, tudo em lima.", svg("0 0 622 176", inc(41, palavra("RAVEL", RAVEL) + pulso6 + esc(160, 119, .4917, palavra("CLEANUP", CLEANUP, LIMA)))))]
for n, _, _, s in V[1:]: (A / f"{n}.svg").write_text(s, encoding="utf-8")
G = "linear-gradient(to bottom right,#e4f9cf 0%,#a5de5c 7%,#35a548 18%,#1b8a3c 30%,#0c6630 62%,#043a1b 100%)"
cel = lambda i, v: f'<section><h2>{f"{i}. " if i else ""}{v[1]}</h2><p>{v[2]}</p><div class="g"><img src="{(A/(v[0]+".svg")).as_uri()}"></div><div class="app"><header><img src="{(A/(v[0]+".svg")).as_uri()}"></header><main><b>O que deseja fazer?</b><i class="l">Fazer uma geral</i><i>Verificar tudo</i></main></div></section>'
html = f'''<!doctype html><meta charset="utf-8"><style>*{{box-sizing:border-box}}body{{margin:0;padding:36px;width:1500px;font:16px/1.4 "Segoe UI";background:#f3f7f2;color:#16261b;display:grid;grid-template-columns:1fr 1fr;gap:36px 32px}}
h2{{margin:0;font-size:22px}}p{{margin:0 0 10px;color:#476050}}.g{{height:210px;border-radius:16px;background:linear-gradient(to bottom right,#1b8a3c,#0c6630 60%,#043a1b);display:grid;place-items:center}}.g img{{max-width:600px;max-height:150px;width:600px;height:150px;object-fit:contain}}
.app{{margin-top:10px;height:230px;border-radius:16px;overflow:hidden;padding:0 18px;background:{G}}}.app header{{height:104px;display:grid;place-items:center}}.app header img{{height:76px;max-width:470px;object-fit:contain}}
.app main{{height:140px;border:2px solid rgb(172 238 150/.62);border-radius:20px;background:rgb(10 64 35/.89);color:#fff;text-align:center;padding:18px}}b{{display:block;margin-bottom:12px;font-size:19px}}i{{display:inline-block;font:600 14px "Segoe UI";width:190px;padding:9px;margin:0 6px;border-radius:12px;background:#1b7538;border:1px solid #9fe3a4}}.l{{background:{LIMA};color:#0a3a1e}}</style>''' + "".join(cel(i, v) for i, v in enumerate(V))
f = A / "folha.html"; f.write_text(html, encoding="utf-8")
with sync_playwright() as pw:
    n = pw.chromium.launch(channel="msedge", headless=True); p = n.new_page(viewport={"width": 1500, "height": 900}, device_scale_factor=1.4); p.goto(f.as_uri()); p.screenshot(path=A / "comparacao.png", full_page=True); n.close()
f.unlink()
