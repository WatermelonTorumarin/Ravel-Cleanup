// Uma cena para cada componente em teste. A fase e os números vêm do teste de verdade: a cena muda quando a etapa muda.
import { svg } from './base.js';

const p = (d, classe, mais) => svg('path', { d, class: classe, ...mais });
const r = (x, y, width, height, rx, classe, mais) => svg('rect', { x, y, width, height, rx, class: classe, ...mais });
const c = (cx, cy, raio, classe) => svg('circle', { cx, cy, r: raio, class: classe });
const g = (classe, ...f) => svg('g', { class: classe }, ...f);
/** Trilha com um sinal correndo por cima. */
const trilha = (d, atraso = 0, volta) => [p(d, 'trilha'), p(d, 'sinal' + (volta ? ' volta' : ''), { pathLength: 100, style: `animation-delay:${-atraso}s` })];
const vezes = (n, f) => Array.from({ length: n }, (_, i) => f(i));
const numero = (item, nome) => { const v = item.vivo?.find(x => x.nome === nome)?.valor; return v == null ? null : parseFloat(v.replace(/\./g, '').replace(',', '.')); };

function processador() {
  const n = Math.min(16, navigator.hardwareConcurrency || 8), col = n <= 4 ? 2 : n <= 9 ? 3 : 4, lin = Math.ceil(n / col), w = (132 - 6 * (col - 1)) / col, h = (132 - 6 * (lin - 1)) / lin;
  return [
    vezes(4, i => trilha(`M14 ${54 + i * 44}H${70 + i % 2 * 16}L${86 + i % 2 * 16} ${66 + i * 36}H136`, i * .45)), vezes(4, i => trilha(`M344 ${66 + i * 36}H${394 - i % 2 * 16}L${410 - i % 2 * 16} ${54 + i * 44}H466`, i * .45 + .3)),
    vezes(7, i => [p(`M${171 + i * 23} 22v16M${171 + i * 23} 202v16M142 ${51 + i * 23}h16M322 ${51 + i * 23}h16`, 'pino')]),
    r(158, 38, 164, 164, 18, 'peca'), vezes(n, i => r(174 + (i % col) * (w + 6), 54 + Math.floor(i / col) * (h + 6), w, h, 5, 'celula nucleo', { style: `animation-delay:${-(i * 7 % n) * .11}s` })),
  ];
}
function memoria() {
  return [
    p('M30 74a8 8 0 0 1 8-8h404a8 8 0 0 1 8 8v88a8 8 0 0 1-8 8H262v-9h-14v9H38a8 8 0 0 1-8-8z', 'peca'), vezes(32, i => i === 17 ? [] : [p(`M${46 + i * 12.600} 176v11`, 'pino')]),
    vezes(8, k => [r(44 + k * 50, 82, 42, 70, 5, 'chip'), vezes(12, i => r(49 + k * 50 + (i % 3) * 11.500, 88 + Math.floor(i / 3) * 15.500, 9, 12, 2, 'celula onda', { style: `animation-delay:${(k * 3 + i % 3) * .07}s` }))]),
    g('varre', p('M36 58V194', 'leitor')),
  ];
}
function hd() {
  return [
    r(124, 14, 232, 212, 20, 'peca'), c(222, 112, 82, 'chip'), g('gira', p('M222 40a72 72 0 0 1 62 36M222 184a72 72 0 0 1-62-36', 'arco'), p('M222 58a54 54 0 0 1 47 27M222 166a54 54 0 0 1-47-27', 'arco fino'), p('M222 76a36 36 0 0 1 31 18', 'arco fino')),
    c(222, 112, 20, 'peca'), c(222, 112, 5, 'ponto'), g('braco', p('M326 196L262 130', 'haste'), p('M268 128l-14-6 6 14z', 'ponta')), c(326, 196, 13, 'peca'), c(326, 196, 4, 'ponto'),
  ];
}
function ssd() {
  return [
    r(54, 54, 372, 132, 12, 'peca'), vezes(9, i => p(`M38 ${72 + i * 12}h16`, 'pino')), r(92, 90, 60, 60, 6, 'chip'), r(106, 104, 32, 32, 4, 'celula nucleo unico'),
    vezes(4, i => trilha(`M152 ${102 + i * 12}H${176 + i * 6}V${[78, 78, 162, 162][i]}H${[238, 350, 238, 350][i]}`, i * .35)), vezes(4, i => [r([204, 316, 204, 316][i], [66, 66, 128, 128][i], 88, 46, 6, 'chip'), vezes(10, k => r([204, 316, 204, 316][i] + 8 + (k % 5) * 15, [66, 66, 128, 128][i] + 7 + Math.floor(k / 5) * 17, 12, 14, 2, 'celula onda', { style: `animation-delay:${(i * 3 + k * 1.700) % 9 * .13}s` }))]),
  ];
}
function video() {
  const fio = p('', 'fio');
  return Object.assign([
    r(104, 12, 272, 170, 14, 'peca'), p('M240 182v26M186 212h108', 'haste'), g('modelo', fio),
    g('mosaico', ...vezes(60, i => r(118 + (i % 10) * 24.600, 25 + Math.floor(i / 10) * 24.600, 21, 21, 3, 'celula onda', { style: `animation-delay:${(i % 10 + Math.floor(i / 10)) * .09}s` }))),
  ], { fio });
}
function placa() {
  return [
    r(84, 10, 312, 220, 14, 'peca'), r(134, 40, 84, 84, 8, 'chip'), g('gira helice', ...vezes(5, i => svg('g', { transform: `rotate(${i * 72} 176 82)` }, p('M176 82c-2-12 4-24 16-27 5 11 1 22-16 27z', 'pa')))), c(176, 82, 6, 'ponto'),
    vezes(4, i => r(244 + i * 15, 36, 9, 92, 3, 'chip')), r(346, 44, 24, 76, 4, 'chip'), vezes(5, i => c(358, 54 + i * 14, 3, 'ponto')), r(112, 160, 168, 13, 4, 'chip'), r(112, 190, 168, 13, 4, 'chip'), r(312, 152, 52, 52, 6, 'chip'), r(326, 166, 24, 24, 4, 'celula nucleo unico'),
    trilha('M218 66H244', 0), trilha('M218 98H244', .6), trilha('M346 82H322V140H176V124', .3), trilha('M196 124V166', .9), trilha('M338 152V136H312', 1.200), trilha('M312 178H280', .5), trilha('M312 196H280', 1.100), trilha('M358 120V152', .2),
  ];
}
function bateria() {
  return [
    trilha('M10 120H104', 0), trilha('M10 104H60L68 112H104', .7), r(104, 62, 252, 116, 20, 'peca'), r(360, 98, 14, 44, 5, 'peca'), g('nivel', r(118, 76, 224, 88, 10, 'carga')), g('brilho', r(118, 76, 40, 88, 10, 'reflexo')),
    trilha('M374 120H470', .4), p('M244 82l-32 44h24l-8 32 34-46h-24z', 'raio'),
  ];
}
const DESENHO = { processador, memoria, hd, ssd, video, 'placa-mae': placa, bateria };
const FASE = [[/^Medindo um núcleo/, 'um'], [/^(Gravando|Virando|Copiando|Testando posições)/, 'grava'], [/^(Relendo|Conferindo|Lendo|Medindo a leitura)/, 'le'], [/tempo de resposta/, 'salta'], [/^(Contas|Fazendo contas|Preparando as contas)/, 'contas'], [/consumo na bateria/, 'gasta'], [/carga na tomada/, 'recebe']];

/* Icosaedro em arame, para o vídeo. */
const F = (1 + Math.sqrt(5)) / 2, VERT = [[-1, F, 0], [1, F, 0], [-1, -F, 0], [1, -F, 0], [0, -1, F], [0, 1, F], [0, -1, -F], [0, 1, -F], [F, 0, -1], [F, 0, 1], [-F, 0, -1], [-F, 0, 1]];
const ARESTAS = VERT.flatMap((a, i) => VERT.map((b, j) => [i, j, Math.hypot(a[0] - b[0], a[1] - b[1], a[2] - b[2])])).filter(([i, j, d]) => i < j && d < 2.100);
function arame(t) {
  const [s, k, s2, k2] = [Math.sin(t), Math.cos(t), Math.sin(t * .6), Math.cos(t * .6)], q = VERT.map(([x, y, z]) => { const x1 = x * k + z * s, z1 = z * k - x * s, y1 = y * k2 - z1 * s2, e = 34 / (1 - (z1 * k2 + y * s2) * .09); return `${(240 + x1 * e).toFixed(1)} ${(97 + y1 * e).toFixed(1)}`; });
  return ARESTAS.map(([i, j]) => `M${q[i]}L${q[j]}`).join('');
}

/** Devolve o desenho e a função que o ajusta a cada notícia do teste. */
export function criar(id, tipo) {
  const partes = DESENHO[id === 'armazenamento' ? tipo || 'ssd' : id](), no = svg('svg', { class: `cena ${id}`, viewBox: '0 0 480 240', 'aria-hidden': 'true' }, ...partes.flat(4));
  if (partes.fio) {
    const calmo = matchMedia('(prefers-reduced-motion:reduce)').matches; partes.fio.setAttribute('d', arame(.5)); let vista = false;
    const andar = t => { if (vista && !no.isConnected) return; vista ||= no.isConnected; if (no.dataset.fase !== 'grava' && no.dataset.fase !== 'le') partes.fio.setAttribute('d', arame(t / 1400)); requestAnimationFrame(andar); }; if (!calmo) requestAnimationFrame(andar);
  }
  return {
    no, chave: id + (tipo || ''),
    atualizar(item) {
      const fase = FASE.find(([re]) => re.test(item.etapa || ''))?.[1] || 'espera'; if (no.dataset.fase !== fase) no.dataset.fase = fase;
      const quente = numero(item, 'Temperatura') ?? numero(item, 'Processador'); no.classList.toggle('quente', quente >= 90); no.classList.toggle('erro', numero(item, 'Erros') > 0 || numero(item, 'Erros de cálculo') > 0);
      if (id === 'bateria') { const x = numero(item, 'Carga'); if (x != null) no.querySelector('.nivel').style.transform = `scaleX(${Math.max(.04, x / 100)})`; }
    },
  };
}
