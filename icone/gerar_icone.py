"""Gera o icone do Ravel-Cleanup a partir do monograma GR do logo do Grupo Ravel."""
from pathlib import Path
import shutil
from PIL import Image, ImageDraw, ImageFilter
A = Path(__file__).parent; N = 1024
im = Image.open(A/'logo-grupo-ravel.png').convert('RGBA'); f = Image.new('RGBA', im.size, 'white'); f.alpha_composite(im)
tinta = f.convert('L').point(lambda v: 255 - v)
gr = tinta.crop((160, 14, 515, 162)); gr = gr.crop(gr.getbbox())
def forma(m, larg):
    alt = round(m.height * larg / m.width); return m.resize((larg, alt), Image.LANCZOS).point(lambda v: max(0, min(255, (v - 96) * 4)))
CORES = [(0, (150, 222, 40)), (.42, (30, 158, 62)), (1, (6, 52, 28))]  # mesmo desenho do icone do GR BKP, em verde
def cor(t):
    for (a, x), (b, y) in zip(CORES, CORES[1:]):
        if t <= b: k = (t - a) / (b - a); return tuple(round(m + (n - m) * k) for m, n in zip(x, y))
    return CORES[-1][1]
def fundo():
    d = Image.linear_gradient('L').resize((N, N)); h = d.rotate(90)  # claro em cima a esquerda, escuro embaixo a direita
    diag = Image.blend(d, h.transpose(Image.FLIP_LEFT_RIGHT) if h.getpixel((0, 0)) > 128 else h, .3)
    tab = [cor(v / 255) for v in range(256)]; b = Image.merge('RGB', [diag.point([c[k] for c in tab]) for k in range(3)]).convert('RGBA')
    m = Image.new('L', (N, N)); ImageDraw.Draw(m).rounded_rectangle((16, 16, N-17, N-17), 210, fill=255); b.putalpha(m)
    ImageDraw.Draw(b).rounded_rectangle((16, 16, N-17, N-17), 210, outline='#d5f7b0', width=22); return b
def colar(b, m, pos):
    s = Image.new('L', (N, N)); s.paste(m, (pos[0] + 6, pos[1] + 12)); s = s.filter(ImageFilter.GaussianBlur(14)).point(lambda v: v * 6 // 10)
    b.alpha_composite(Image.merge('RGBA', [Image.new('L', (N, N), v) for v in (4, 40, 20)] + [s])); b.paste('white', pos, m)
def grande():
    b = fundo(); m = forma(gr, 780); colar(b, m, (122, 235))
    p = [(125, 760), (360, 760), (430, 665), (530, 865), (610, 720), (650, 760), (899, 760)]; d = ImageDraw.Draw(b)
    d.line(p, fill='#d9ff3d', width=50, joint='curve')
    for x, y in (p[0], p[-1]): d.ellipse((x-25, y-25, x+25, y+25), fill='#d9ff3d')
    return b
def pequeno():
    # So o R: em 16 px o monograma inteiro vira borrao.
    r = gr.crop((round(gr.width * .478), 0, gr.width, gr.height)); b = fundo(); m = forma(r, 740); colar(b, m, ((N - m.width)//2, 160))
    ImageDraw.Draw(b).rounded_rectangle((142, 790, 882, 880), 45, fill='#d9ff3d'); return b
g, p = grande(), pequeno(); tam = [16, 20, 24, 32, 40, 48, 64, 128, 256]
imgs = [(p if t <= 32 else g).resize((t, t), Image.LANCZOS) for t in tam]
imgs[-1].save(A/'ravel-cleanup.ico', format='ICO', sizes=[(t, t) for t in tam], append_images=imgs[:-1])
g.resize((256, 256), Image.LANCZOS).save(A/'ravel-cleanup.png')
W = A.parent/'src/RavelCleanup/wwwroot'; shutil.copy(A/'ravel-cleanup.ico', W/'favicon.ico'); shutil.copy(A/'ravel-cleanup.png', W/'icone.png')
folha = Image.new('RGB', (760, 300), '#d9dde2'); x = 12
for i in reversed(imgs): folha.paste(i, (x, 20), i); x += i.width + 12
folha.save(A/'previa.png')
