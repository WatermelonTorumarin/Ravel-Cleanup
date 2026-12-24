// Sensores ao vivo, gravação em CSV e evolução dos discos.
import { $, el, svg, api, valor, vazio, num, dataHora, aviso, NULO } from './base.js';
import { tabela } from './resultados.js';

let fonte = null, gravando = null, tela = null, erro = false;
const historico = { cpuT: [], cpuU: [], mem: [], gpu: [] };
const PONTOS = 90;
export const arquivoGravando = () => gravando;

/** Fluxo aberto só enquanto a tela está visível; a gravação em CSV corre no backend. */
function ligar() {
  if (fonte) return;
  fonte = new EventSource('/api/sensores/eventos?intervaloMs=1000');
  fonte.addEventListener('sensores', e => { erro = false; receber(JSON.parse(e.data)); });
  fonte.onerror = () => { erro = true; if (tela) tela.situacao.textContent = 'Sem leitura no momento. Tentando de novo…'; if (fonte?.readyState === EventSource.CLOSED) { fonte = null; api('/status').then(() => tela && setTimeout(() => tela && ligar(), 2000), () => {}); } };
}
function desligar() { if (!tela) { fonte?.close(); fonte = null; } }
export function sair() { tela = null; desligar(); }
export function parar() { tela = gravando = null; desligar(); }
export function continuarGravacao(arquivo) { gravando = arquivo; }

const TIPOS = { Temperature: 'Temperatura', Load: 'Uso', Fan: 'Ventoinha', Power: 'Consumo', Clock: 'Clock', Voltage: 'Tensão', Control: 'Controle', Level: 'Nível', Data: 'Dados', SmallData: 'Memória', Throughput: 'Transferência', Current: 'Corrente', Energy: 'Energia', Timing: 'Temporização', Factor: 'Fator' };
const principal = s => ['Temperature', 'Fan', 'Power'].includes(s.tipo) ? !/Distance|Limit/.test(s.nome) : s.tipo === 'Load' && !/Thread|Core #/.test(s.nome);
function medida(v, u) {
  if (vazio(v)) return NULO;
  if (u === 'B/s') return v >= 1e6 ? num(v / 1e6) + '\u00a0MB/s' : num(v / 1e3) + '\u00a0KB/s';
  return num(v, u === 'V' ? 3 : u === 'MHz' || u === 'RPM' ? 0 : 1) + (u === '%' ? '%' : u ? '\u00a0' + u : '');
}
const achar = {
  cpuT: l => { const t = l.filter(s => s.tipoHardware === 'Cpu' && s.tipo === 'Temperature' && !vazio(s.valor) && !s.nome.includes('Distance')); return t.find(s => /Package|Tctl|Tdie/.test(s.nome))?.valor ?? (t.length ? Math.max(...t.map(s => s.valor)) : null); },
  cpuU: l => l.find(s => s.tipoHardware === 'Cpu' && s.nome === 'CPU Total')?.valor ?? null,
  mem: l => l.find(s => s.tipoHardware === 'Memory' && s.tipo === 'Load' && !/Virtual/i.test(s.nome + s.hardware))?.valor ?? null,
  gpu: l => { const t = l.filter(s => s.tipoHardware.startsWith('Gpu') && s.tipo === 'Temperature' && !vazio(s.valor) && !/Hot Spot|Limit/.test(s.nome)); return t.length ? Math.max(...t.map(s => s.valor)) : null; },
};
const VIVOS = [['cpuT', 'Temperatura do processador', '°C', 20, 100], ['cpuU', 'Uso do processador', '%', 0, 100], ['mem', 'Uso da memória', '%', 0, 100], ['gpu', 'Temperatura do vídeo', '°C', 20, 100]];

function receber(l) {
  for (const k in historico) { historico[k].push(achar[k](l)); if (historico[k].length > PONTOS) historico[k].shift(); }
  if (tela) pintar(l);
}
function pintar(l) {
  tela.ultimo = l; tela.situacao.textContent = '';
  for (const [k, , u, min, max] of VIVOS) {
    const h = historico[k], v = h.at(-1), n = tela.vivos[k];
    n.valor.textContent = medida(v, u); n.valor.className = vazio(v) ? 'nulo' : '';
    let d = '', aberto = false;
    h.forEach((x, i) => { if (vazio(x)) { aberto = false; return; } d += `${aberto ? 'L' : 'M'}${((i + PONTOS - h.length) / (PONTOS - 1) * 200).toFixed(1)} ${(38 - Math.max(0, Math.min(1, (x - min) / (max - min))) * 36).toFixed(1)}`; aberto = true; });
    n.linha.setAttribute('d', d || 'M0 0');
  }
  const f = tela.filtro.value, vis = l.filter(s => f === 'principais' ? principal(s) : f === 'todos' || s.tipo === f);
  const chave = f + '|' + vis.map(s => s.id).join();
  if (chave !== tela.chave) {
    tela.chave = chave; tela.linhas = new Map(); const corpo = []; let hw;
    for (const s of vis) {
      if (s.hardware !== hw) corpo.push(el('tr', { class: 'grupo' }, el('th', { colspan: 6, scope: 'colgroup' }, hw = s.hardware)));
      const c = [1, 2, 3, 4].map(() => el('td', { class: 'n' })); tela.linhas.set(s.id, c);
      corpo.push(el('tr', null, el('td', null, s.nome), el('td', { class: 'fraco' }, TIPOS[s.tipo] || s.tipo), c));
    }
    tela.corpo.replaceChildren(...(corpo.length ? corpo : [el('tr', null, el('td', { colspan: 6 }, l.length ? 'Nenhum sensor deste tipo nesta máquina.' : 'Nenhum sensor lido nesta máquina.'))]));
  }
  for (const s of vis) tela.linhas.get(s.id).forEach((c, i) => { const v = [s.valor, s.min, s.max, s.media][i]; c.textContent = medida(v, s.unidade); c.classList.toggle('nulo', vazio(v)); });
}

export function telaSensores(aoGravar) {
  const vivos = {}, blocos = VIVOS.map(([k, nome]) => {
    const v = vivos[k] = { valor: el('strong', { class: 'nulo' }, 'lendo…'), linha: svg('path', { class: 'serie', d: 'M0 0' }) };
    return el('div', null, el('p', null, nome), v.valor, svg('svg', { viewBox: '0 0 200 40', preserveAspectRatio: 'none', 'aria-hidden': 'true' }, v.linha));
  });
  const filtro = el('select', { id: 'filtro-sensor', onchange: () => tela.ultimo && pintar(tela.ultimo) }, el('option', { value: 'principais' }, 'Principais'), ['Temperature', 'Load', 'Fan', 'Power', 'Clock', 'Voltage'].map(t => el('option', { value: t }, TIPOS[t])), el('option', { value: 'todos' }, 'Todos'));
  const botao = el('button', { type: 'button', class: 'discreto' }), nota = el('div');
  const rotular = () => { botao.textContent = gravando ? 'Parar gravação' : 'Gravar em CSV'; nota.replaceChildren(...(gravando ? [aviso(`Gravando em ${gravando}. A gravação continua se você abrir outra tela.`, true)] : [])); };
  botao.addEventListener('click', async () => {
    botao.disabled = true;
    try {
      if (gravando) { const { arquivo } = await api('/sensores/gravacao/parar', 'POST'); gravando = null; rotular(); if (arquivo) nota.replaceChildren(aviso(`Gravação salva em ${arquivo}. `, true, el('a', { href: '#/relatorios' }, 'Abrir relatórios'))); }
      else { gravando = (await api('/sensores/gravacao/iniciar', 'POST')).arquivo; rotular(); }
      aoGravar();
    } catch (e) { nota.replaceChildren(aviso(e.message)); }
    botao.disabled = false;
  });
  rotular();
  const corpo = el('tbody'), situacao = el('p', { class: 'fraco', role: 'status' }, 'Abrindo os sensores. A primeira leitura pode levar alguns segundos.');
  tela = { vivos, filtro, corpo, situacao, linhas: new Map(), chave: null };
  ligar();
  api('/status').then(s => { if (tela?.corpo === corpo && gravando !== s.gravandoSensores) { gravando = s.gravandoSensores; rotular(); } }, () => {});
  return [el('div', { class: 'vivos' }, blocos), el('div', { class: 'acoes' }, el('label', { class: 'campo' }, 'Mostrar', filtro), botao), nota, situacao,
    el('div', { class: 'rola' }, el('table', null, el('thead', null, el('tr', null, ['Sensor', 'Tipo'].map(t => el('th', { scope: 'col' }, t)), ['Agora', 'Mínimo', 'Máximo', 'Média'].map(t => el('th', { scope: 'col', class: 'n' }, t)))), corpo))];
}

/* ---------- Evolução dos discos ---------- */
const METRICAS = { vidaPct: ['Vida restante', '%'], tempC: ['Temperatura', '°C'], gravadoGB: ['Total gravado', 'GB'], horas: ['Horas ligado', 'h'], pendentes: ['Setores pendentes', ''], realocados: ['Setores realocados', ''], incorrigiveis: ['Setores incorrigíveis', ''], errosMidia: ['Erros de mídia', ''], errosCrc: ['Erros de cabo (CRC)', ''] };
export async function telaHistorico() {
  const discos = await api('/historico/discos');
  if (!discos.length) return [el('p', null, 'Ainda não há histórico nesta máquina. Cada verificação dos discos grava um ponto aqui.')];
  return discos.map(d => {
    const tem = Object.keys(METRICAS).filter(k => d.pontos.some(p => !vazio(p[k]))), area = el('div'), id = 'metrica-' + d.serie;
    const s = el('select', { id, onchange: () => area.replaceChildren(grafico(d.pontos, s.value)) }, tem.map(k => el('option', { value: k }, METRICAS[k][0])));
    if (tem.length) area.append(grafico(d.pontos, tem[0]));
    return el('section', null, el('h2', null, d.modelo || 'Disco sem nome'), el('p', { class: 'fraco' }, `Número de série ${d.serie}. ${d.pontos.length === 1 ? 'Uma verificação' : d.pontos.length + ' verificações'}.`),
      tem.length ? [el('div', { class: 'acoes fim' }, el('label', { class: 'campo' }, 'Mostrar', s)), area] : el('p', null, 'Os pontos gravados não têm nenhuma medida.'),
      el('details', null, el('summary', null, 'Todas as medidas'), tabela([...d.pontos].reverse(), [['quando', 'Quando'], ...tem.map(k => [k, METRICAS[k][0] + (METRICAS[k][1] ? ` (${METRICAS[k][1]})` : '')])])));
  });
}
function grafico(pontos, k) {
  const [nome, u] = METRICAS[k], ps = pontos.map(p => ({ t: +new Date(p.quando), v: vazio(p[k]) ? null : p[k] })), bons = ps.filter(p => p.v != null), fmt = v => num(v) + (u === '%' ? '%' : u ? '\u00a0' + u : '');
  if (bons.length < 2) return el('p', { style: 'margin-top:12px' }, bons.length ? `${nome}: ${fmt(bons[0].v)}. A linha aparece a partir da segunda verificação.` : `${nome}: ${NULO}.`);
  let min = Math.min(...bons.map(p => p.v)), max = Math.max(...bons.map(p => p.v)); const passo = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 50000, 100000].find(x => (max - min || 1) / x <= 4) || (max - min) / 4;
  min = Math.max(0, Math.floor(min / passo) * passo); max = Math.max(min + passo, Math.ceil(max / passo) * passo); if (u === '%') max = Math.min(100, max);
  if (max <= min) min = Math.max(0, max - passo * 4); // medidas todas iguais no teto
  const W = 920, H = 240, E = 78, D = 24, T = 16, B = 34, t0 = ps[0].t, t1 = ps.at(-1).t, X = t => E + (t - t0) / (t1 - t0 || 1) * (W - E - D), Y = v => T + (max - v) / (max - min) * (H - T - B);
  const s = svg('svg', { viewBox: `0 0 ${W} ${H}`, role: 'img', 'aria-label': `${nome}: de ${fmt(bons[0].v)} em ${dataHora(bons[0].t)} para ${fmt(bons.at(-1).v)} em ${dataHora(bons.at(-1).t)}` });
  const txt = (x, y, a, c) => { const n = svg('text', { x, y, 'text-anchor': a }); n.textContent = c; return n; };
  for (let v = min; v <= max + passo / 1e6; v += passo) s.append(svg('line', { class: 'grade', x1: E, x2: W - D, y1: Y(v), y2: Y(v) }), txt(E - 10, Y(v) + 4, 'end', fmt(v)));
  const umDia = new Date(t0).toDateString() === new Date(t1).toDateString(), dia = t => umDia ? dataHora(t) : new Date(t).toLocaleDateString('pt-BR'); s.append(txt(E, H - 8, 'start', dia(t0)), txt(W - D, H - 8, 'end', dia(t1)));
  let d = '', aberto = false; for (const p of ps) { if (p.v == null) { aberto = false; continue; } d += `${aberto ? 'L' : 'M'}${X(p.t).toFixed(1)} ${Y(p.v).toFixed(1)}`; aberto = true; }
  const mira = svg('line', { class: 'mira', y1: T, y2: H - B, x1: 0, x2: 0, visibility: 'hidden' }); s.append(mira, svg('path', { class: 'serie', d }));
  for (const p of bons) s.append(svg('circle', { cx: X(p.t), cy: Y(p.v), r: 4.5 }));
  const dica = el('div', { class: 'dica', hidden: true }), g = el('div', { class: 'grafico' }, s, dica);
  s.addEventListener('pointermove', e => {
    const r = s.getBoundingClientRect(), x = (e.clientX - r.left) / r.width * W, p = bons.reduce((a, b) => Math.abs(X(b.t) - x) < Math.abs(X(a.t) - x) ? b : a), px = X(p.t);
    mira.setAttribute('x1', px); mira.setAttribute('x2', px); mira.setAttribute('visibility', 'visible');
    dica.hidden = false; dica.textContent = `${fmt(p.v)} em ${dia(p.t)}`; dica.style.left = Math.min(r.width - 80, Math.max(80, px / W * r.width)) + 'px'; dica.style.top = Math.max(34, Y(p.v) / H * r.height - 12) + 'px';
  });
  s.addEventListener('pointerleave', () => { dica.hidden = true; mira.setAttribute('visibility', 'hidden'); });
  return g;
}
