// Tarefa em andamento: início, acompanhamento pelo SSE, tela de carregamento e faixa em segundo plano.
import { $, el, svg, icone, iconeEstado, ESTADOS, api, tempo, ErroApi } from './base.js';

/** pedido = { caminho, corpo, destino, nome }. Fica na sessão para retomar se a janela recarregar. */
export const atual = { id: null, pedido: null, foto: null, fim: false };
let fonte = null, ouvintes = { fim() {}, perdeu() {} }, ultimoPct = -1, paradoDesde = 0, falhas = 0;
export const configurar = o => { ouvintes = o; };
const quemOuve = [];
/** Chamado a cada mudança de andamento, para as telas que têm andamento próprio. */
export const ouvir = f => { quemOuve.push(f); };
export const ativa = () => atual.id != null && !atual.fim;

const guardar = () => ativa() ? sessionStorage.setItem('tarefa', JSON.stringify({ id: atual.id, pedido: atual.pedido })) : sessionStorage.removeItem('tarefa');

export async function iniciar(pedido) {
  const r = await api(pedido.caminho, 'POST', pedido.corpo);
  seguir(r.tarefaId, pedido);
}
/** emCurso: tarefa que o backend diz estar rodando, para uma janela nova conseguir acompanhar e cancelar. */
export async function retomar(emCurso) {
  for (const g of [JSON.parse(sessionStorage.getItem('tarefa') || 'null'), emCurso]) {
    if (!g) continue;
    try { await api('/tarefas/' + g.id); } catch (e) { if (e.codigo === 404) { sessionStorage.removeItem('tarefa'); continue; } return false; }
    seguir(g.id, g.pedido);
    return true;
  }
  return false;
}

function seguir(id, pedido) {
  fonte?.close();
  Object.assign(atual, { id, pedido, foto: { percentual: 0, etapa: 'Iniciando', decorridoSegundos: 0, ultimasLinhas: [] }, fim: false, vista: false });
  ultimoPct = -1; paradoDesde = Date.now(); falhas = 0;
  guardar();
  fonte = new EventSource(`/api/tarefas/${id}/eventos`);
  fonte.addEventListener('progresso', e => { falhas = 0; receber(JSON.parse(e.data)); });
  fonte.addEventListener('fim', e => { fonte.close(); encerrar(JSON.parse(e.data)); });
  fonte.onerror = conferir;
}
function receber(f) {
  if (f.percentual !== ultimoPct) { ultimoPct = f.percentual; paradoDesde = Date.now(); }
  atual.foto = f; atualizar();
}
function encerrar(f) {
  const pedido = atual.pedido, naTela = (partes?.pct.isConnected || document.querySelector('.andando,.bancada')) && f.estado === 'concluida' && f.decorridoSegundos > 1;
  atual.foto = f; atual.fim = true; guardar(); atualizar();
  // Deixa a linha chegar ao fim antes de trocar de tela.
  if (naTela) setTimeout(() => ouvintes.fim(f, pedido), 420); else ouvintes.fim(f, pedido);
}
/** O SSE caiu: pode ser só uma reconexão. Pergunta o estado da tarefa antes de dar por perdida. */
async function conferir() {
  const id = atual.id;
  try {
    const r = await fetch('/api/tarefas/' + id);
    if (id !== atual.id || atual.fim) return;
    if (r.status === 401) { fonte.close(); atual.fim = true; return ouvintes.perdeu('sessao'); }
    if (r.status === 404) { fonte.close(); return encerrar({ ...atual.foto, estado: 'erro', erro: 'O Ravel-Cleanup não tem mais o registro desta tarefa. Confira os relatórios salvos antes de repetir.' }); }
    const f = await r.json();
    if (f.estado !== 'executando') { fonte.close(); encerrar(f); }
    else if (fonte.readyState === EventSource.CLOSED) setTimeout(() => id === atual.id && !atual.fim && seguir(id, atual.pedido), 1500);
  } catch {
    if (id !== atual.id || atual.fim) return;
    if (++falhas >= 3) { fonte.close(); atual.fim = true; ouvintes.perdeu('conexao'); }
    else if (fonte.readyState === EventSource.CLOSED) setTimeout(conferir, 1500);
  }
}
export async function cancelar() {
  if (!ativa()) return;
  atual.cancelando = atual.id; atualizar();
  try { await api(`/tarefas/${atual.id}/cancelar`, 'POST'); } catch (e) { if (!(e instanceof ErroApi)) throw e; atual.cancelando = null; atualizar(); }
}

/* ---------- Tela ---------- */
const LINHA = 'M4 60H250L285 24 330 102 368 44 386 60H596';
let partes = null;
export function tela() {
  const feito = svg('path', { class: 'feito', d: LINHA, pathLength: 100, 'stroke-dashoffset': 100 });
  partes = {
    feito, pct: el('p', { class: 'pct', 'aria-hidden': 'true' }), etapa: el('p', { class: 'etapa', role: 'status' }), tempo: el('p', { class: 'fraco' }), nota: el('p', { class: 'fraco', hidden: true }), linhas: el('pre', { hidden: true, 'aria-label': 'Últimas linhas do comando' }),
    cancelar: el('button', { type: 'button', class: 'discreto', onclick: cancelar }, 'Cancelar'),
    pulso: el('div', { role: 'progressbar', 'aria-label': 'Progresso', 'aria-valuemin': 0, 'aria-valuemax': 100, style: 'width:100%' }, svg('svg', { class: 'pulso', viewBox: '0 0 600 120' }, svg('path', { class: 'trilho', d: LINHA }), feito, svg('path', { class: 'vivo', d: LINHA, pathLength: 100 }))),
  };
  partes.passos = el('ul', { class: 'passos', hidden: true, 'aria-label': 'Andamento por componente' }); partes.itens = new Map();
  const t = el('section', { class: 'tarefa' }, el('h1', null, atual.pedido?.nome || 'Trabalhando'), partes.pulso, partes.pct, partes.etapa, partes.passos, partes.tempo, partes.nota, partes.linhas, el('div', { class: 'acoes fim' }, partes.cancelar));
  atualizar();
  return t;
}
function atualizar() {
  const f = atual.foto; if (!f) return; quemOuve.forEach(o => o());
  const pct = Math.round(f.percentual), cancelando = atual.cancelando === atual.id && atual.id != null;
  if (partes?.pct.isConnected || partes && !partes.usada) {
    partes.usada = true;
    partes.feito.setAttribute('stroke-dashoffset', 100 - f.percentual);
    partes.pulso.setAttribute('aria-valuenow', pct); partes.pulso.setAttribute('aria-valuetext', `${pct}%, ${f.etapa}`);
    partes.pct.textContent = pct + '%';
    const etapa = cancelando && !atual.fim ? 'Cancelando. O passo atual pode precisar terminar.' : f.etapa;
    if (partes.etapa.textContent !== etapa) partes.etapa.textContent = etapa;
    partes.tempo.textContent = tempo(f.decorridoSegundos);
    const parado = !cancelando && Date.now() - paradoDesde > 20000;
    partes.nota.hidden = !parado; if (parado) partes.nota.textContent = 'Ainda trabalhando. Esta etapa pode ficar no mesmo valor por vários minutos.';
    const l = f.ultimasLinhas || []; partes.linhas.hidden = !l.length; partes.linhas.textContent = l.join('\n');
    partes.cancelar.disabled = cancelando || atual.fim; partes.cancelar.textContent = cancelando ? 'Cancelando…' : 'Cancelar';
    pintarPassos(f.passos || []);
  }
  const m = $('faixa').querySelector('.mini i');
  if (m) { m.style.transform = `scaleX(${f.percentual / 100})`; $('faixa').querySelector('[data-pct]').textContent = pct + '%'; }
}
const CURTOS = { armazenamento: 'Discos', logs: 'Logs', 'placa-mae': 'Placa-mãe', memoria: 'Memória', video: 'Vídeo' };
/** Um item por componente: barra enquanto lê, estado assim que termina. */
function pintarPassos(ps) {
  partes.passos.hidden = !ps.length;
  for (const p of ps) {
    let i = partes.itens.get(p.id);
    if (!i) {
      i = { barra: el('i'), marca: el('span', { class: 'marca' }, icone(p.id)), nome: CURTOS[p.id] || p.id.replace(/^./, c => c.toUpperCase()) };
      i.li = el('li', null, i.marca, el('span', null, i.nome), el('span', { class: 'mini', 'aria-hidden': 'true' }, i.barra));
      partes.itens.set(p.id, i); partes.passos.append(i.li);
    }
    i.barra.style.transform = `scaleX(${p.percentual / 100})`;
    i.li.classList.toggle('lendo', !p.estado && p.percentual > 0);
    if (p.estado && !i.pronto) { i.pronto = true; i.li.classList.add('pronto', p.estado); i.marca.replaceChildren(iconeEstado(p.estado)); i.li.append(el('span', { class: 'so-leitor' }, ESTADOS[p.estado])); }
  }
}
/** Faixa no alto do painel, para acompanhar a tarefa enquanto outra tela está aberta. */
export function faixa(abrir) {
  const f = el('div', null, el('p', null, atual.pedido?.nome || 'Tarefa em andamento'), el('span', { class: 'mini', 'aria-hidden': 'true' }, el('i')), el('span', { 'data-pct': true }), el('button', { type: 'button', class: 'texto', onclick: abrir }, 'Acompanhar'));
  queueMicrotask(atualizar);
  return f;
}
