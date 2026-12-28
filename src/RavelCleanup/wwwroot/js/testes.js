// Testar componentes: escolha, andamento com uma cena por peça e resultado.
import { el, icone, iconeEstado, estado, aviso, api, num, tempo, ESTADOS } from './base.js';
import * as T from './tarefa.js';
import * as P from './solucionador.js';
import { qualquer } from './resultados.js';
import { criar } from './cenas.js';

const botao = (texto, f, classe) => el('button', { type: 'button', class: classe, onclick: f }, texto);
const curto = n => n.replace(/ \(.*/, '');
const cerca = s => s < 50 ? `${Math.max(10, Math.round(s / 10) * 10)} segundos` : `${Math.round(s / 60)} ${Math.round(s / 60) === 1 ? 'minuto' : 'minutos'}`;
const guardado = { completo: false, marcados: null };

/* ---------- Escolha ---------- */
export async function escolha(so, rodar, avisar) {
  const pecas = await api('/testes'), pode = pecas.filter(x => x.disponivel), marcado = x => x.disponivel && (so ? x.id === so : guardado.marcados ? guardado.marcados.includes(x.id) : true);
  const f = el('form', { class: 'escolher' },
    el('fieldset', null, el('legend', { class: 'so-leitor' }, 'Componentes'), el('div', { class: 'pecas' }, pecas.map(x => el('label', { class: 'escolha' + (x.disponivel ? '' : ' travada') },
      el('input', { type: 'checkbox', name: 'peca', value: x.id, checked: marcado(x), disabled: !x.disponivel }), el('span', { class: 'corpo' }, el('span', { class: 'nome' }, icone(x.id), x.nome), el('span', { class: 'fraco pequeno' }, x.disponivel ? x.faz + '.' : x.motivo + '.')))))),
    el('fieldset', { class: 'ritmo' }, el('legend', null, 'Duração'), [[false, 'Rápido', 'Acha a maioria dos defeitos'], [true, 'Completo', 'Para defeito que aparece só às vezes']].map(([v, t, d]) => el('label', { class: 'escolha solta' }, el('input', { type: 'radio', name: 'ritmo', value: v ? 'completo' : 'rapido', checked: guardado.completo === v }), el('span', { class: 'corpo' }, el('span', { class: 'nome' }, t, el('span', { class: 'onde', 'data-tempo': v ? 'completoSegundos' : 'rapidoSegundos' })), el('span', { class: 'fraco pequeno' }, d))))),
    el('p', { class: 'fraco' }, 'O computador fica lento e esquenta durante o teste. Salve o que estiver aberto.'),
    el('div', { class: 'acoes fim' }, el('button', { type: 'submit', class: 'destaque' }, 'Testar'), botao('Marcar todos', () => { const cs = [...f.elements.peca].filter(c => !c.disabled), tudo = cs.some(c => !c.checked); cs.forEach(c => { c.checked = tudo; }); contar(); }, 'texto')));
  const ids = () => [...f.elements.peca].filter(c => c.checked).map(c => c.value), soma = campo => pecas.filter(x => ids().includes(x.id)).reduce((s, x) => s + x[campo], 0);
  const contar = () => {
    const l = ids(), [b, todos] = f.querySelectorAll('.acoes button'); b.textContent = l.length === 1 ? `Testar ${curto(pecas.find(x => x.id === l[0]).nome).toLowerCase()}` : l.length ? `Testar ${l.length} componentes` : 'Testar';
    todos.textContent = l.length === pode.length ? 'Desmarcar todos' : 'Marcar todos'; for (const s of f.querySelectorAll('[data-tempo]')) s.textContent = l.length ? `cerca de ${cerca(soma(s.dataset.tempo))}` : '';
  };
  f.addEventListener('change', contar);
  f.addEventListener('submit', e => {
    e.preventDefault(); const l = ids(); if (!l.length) return avisar('Marque ao menos um componente.');
    guardado.completo = f.elements.ritmo.value === 'completo'; if (!so) guardado.marcados = l;
    rodar({ nome: 'Testando componentes', caminho: '/testes', corpo: { componentes: l, completo: guardado.completo }, destino: '#/teste', segundos: soma(guardado.completo ? 'completoSegundos' : 'rapidoSegundos') });
  });
  contar(); return f;
}

/* ---------- Andamento ---------- */
let partes = null;
export const rodando = () => T.ativa() && T.atual.pedido?.destino === '#/teste';
const NOMES = { processador: 'o processador', memoria: 'a memória', armazenamento: 'os discos', video: 'o vídeo', 'placa-mae': 'a placa-mãe', bateria: 'a bateria' };
export function andamento() {
  partes = { titulo: el('h1', null, 'Preparando o teste'), quem: el('p', { class: 'fraco quem' }), palco: el('div', { class: 'palco' }), etapa: el('p', { class: 'etapa', role: 'status' }), vivos: el('dl', { class: 'agora-mesmo' }), itens: el('ul', { class: 'passos', 'aria-label': 'Andamento por componente' }), li: new Map(), falta: el('p', { class: 'fraco' }), barra: el('i'), cancelar: botao('Cancelar', T.cancelar, 'discreto') };
  partes.caixa = el('div', { class: 'barra viva', role: 'progressbar', 'aria-label': 'Progresso do teste', 'aria-valuemin': 0, 'aria-valuemax': 100 }, partes.barra);
  const t = el('section', { class: 'tarefa bancada' }, partes.titulo, partes.quem, partes.palco, partes.etapa, partes.vivos, partes.caixa, partes.falta, partes.itens, el('div', { class: 'acoes fim' }, partes.cancelar)); partes.no = t; pintar(); return t;
}
function pintar() {
  if (!partes || partes.usada && !partes.no.isConnected) return; partes.usada = partes.no.isConnected;
  const f = T.atual.foto, itens = f?.itens; if (!Array.isArray(itens) || !itens.length) return;
  const at = itens.find(i => i.estado === 'rodando') || itens.findLast(i => i.estado !== 'fila') || itens[0], cancelando = T.atual.cancelando === T.atual.id && T.atual.id != null;
  const trocar = (n, t) => { if (n.textContent !== t) n.textContent = t; };
  trocar(partes.titulo, 'Testando ' + (NOMES[at.id] || at.nome)); trocar(partes.quem, at.quem || ''); trocar(partes.etapa, cancelando ? 'Cancelando…' : at.etapa || (itens.some(i => i.estado === 'fila' || i.estado === 'rodando') ? 'Preparando' : 'Juntando os resultados'));
  const chave = at.id + (at.cena || '');
  if (partes.cena?.chave !== chave) { partes.cena = criar(at.id, at.cena); partes.palco.replaceChildren(partes.cena.no); }
  partes.cena.atualizar(at);
  const vivos = at.vivo || []; if (partes.nomes !== chave + vivos.map(v => v.nome)) { partes.nomes = chave + vivos.map(v => v.nome); partes.vivos.replaceChildren(...vivos.map(v => el('div', null, el('dt', null, v.nome), el('dd')))); }
  vivos.forEach((v, i) => trocar(partes.vivos.children[i].lastChild, v.valor));
  partes.barra.style.transform = `scaleX(${f.percentual / 100})`; partes.caixa.setAttribute('aria-valuenow', Math.round(f.percentual)); partes.caixa.setAttribute('aria-valuetext', `${Math.round(f.percentual)}%, ${at.nome}`);
  const total = T.atual.pedido?.segundos, resta = total && total * (1 - f.percentual / 100); trocar(partes.falta, `${Math.round(f.percentual)}%` + (resta > 5 ? `, falta cerca de ${cerca(resta)}` : f.percentual > 0 && resta ? ', quase no fim' : ''));
  for (const i of itens) {
    let x = partes.li.get(i.id); if (!x) { x = { barra: el('i'), marca: el('span', { class: 'marca' }, icone(i.id)) }; x.li = el('li', null, x.marca, el('span', null, curto(i.nome)), el('span', { class: 'mini', 'aria-hidden': 'true' }, x.barra)); partes.li.set(i.id, x); partes.itens.append(x.li); partes.itens.style.setProperty('--n', itens.length); }
    x.barra.style.transform = `scaleX(${i.percentual / 100})`; x.li.classList.toggle('lendo', i.estado === 'rodando'); if (i.estado === 'rodando') x.li.setAttribute('aria-current', 'step'); else x.li.removeAttribute('aria-current');
    if (ESTADOS[i.estado] && !x.pronto) { x.pronto = true; x.li.classList.add('pronto', i.estado); x.marca.replaceChildren(iconeEstado(i.estado)); x.li.append(el('span', { class: 'so-leitor' }, ESTADOS[i.estado])); }
  }
  partes.cancelar.disabled = cancelando || T.atual.fim; trocar(partes.cancelar, cancelando ? 'Cancelando…' : 'Cancelar');
}
T.ouvir(pintar);

/* ---------- Resultado ---------- */
const PECAS = { processador: 'Processador', memoria: 'Memória', armazenamento: 'Discos', video: 'Vídeo', 'placa-mae': 'Placa-mãe', bateria: 'Bateria' };
function ponto(x, salvo) {
  return el('li', { class: 'ponto' }, icone(x.componente), el('div', null, el('h3', null, x.titulo), el('p', null, x.detalhe), x.fazer && el('p', { class: 'fazer' }, el('b', null, 'O que fazer: '), x.fazer)),
    !salvo && x.temSolucao && P.tem(x.chave) && el('div', { class: 'acoes' }, el('a', { class: 'botao ' + (x.fazer ? 'discreto' : 'destaque'), href: '#/solucionador/' + encodeURIComponent(x.chave), 'aria-label': 'Resolver: ' + x.titulo }, 'Resolver')));
}
function medida(m) {
  const b = m.barra != null && el('span', { class: 'regua' + (m.ruim ? ' ruim' : ''), 'aria-hidden': 'true' }, el('i', { style: `width:${Math.max(1, Math.min(100, m.barra))}%` }), m.marca != null && el('s', { style: `left:${m.marca}%` }));
  return el('div', { class: m.ruim ? 'ruim' : null }, el('dt', null, m.nome), el('dd', null, m.ruim && iconeEstado('atencao'), m.valor, m.ruim && el('span', { class: 'so-leitor' }, ' (fora do esperado)')), b, m.referencia && el('dd', { class: 'ref' }, m.referencia));
}
function cartao(c) {
  const grupos = new Map(); for (const m of c.medidas || []) { const g = m.grupo || ''; grupos.set(g, [...(grupos.get(g) || []), m]); }
  return el('li', { class: 'peca-testada', 'data-estado': c.estado }, el('h3', null, icone(c.id), PECAS[c.id] || c.id, estado(c.estado)), el('p', null, c.resumo), [...grupos].map(([g, l]) => [g && el('h4', null, g), el('dl', null, l.map(medida))]));
}
export function resultado(r, salvo) {
  const de = t => (r.pontos || []).filter(x => x.tipo === t), pr = de('problema'), ga = de('gargalo'), n = r.componentes?.length || 0, lim = (r.componentes || []).flatMap(c => (c.limitacoes || []).map(l => [PECAS[c.id], l])), dados = (r.componentes || []).filter(c => Object.keys(c.dados || {}).length);
  const frase = r.estado === 'ok' ? 'Nenhum defeito e nenhum gargalo.' : r.pontos?.length || !r.naoConfirmados?.length ? null : 'O que faltou está no fim da página.';
  return [
    el('div', { class: 'veredito', 'data-estado': r.estado }, estado(r.estado, ''), el('div', null, el('h2', null, r.titulo), el('p', { class: 'fraco' }, frase && frase + ' ', `${n} ${n === 1 ? 'componente testado' : 'componentes testados'} em ${tempo(r.duracaoSegundos)}.`, r.naoConfirmados?.length > 0 && ` Não foi possível confirmar: ${r.naoConfirmados.map(curto).join(', ')}.`))),
    r.cancelado && aviso(`Cancelado antes do fim. Não foram testados: ${r.naoTestados.map(curto).join(', ')}.`, true),
    pr.length > 0 && [el('h2', null, pr.length === 1 ? 'Problema' : 'Problemas'), el('ul', { class: 'pontos' }, pr.map(x => ponto(x, salvo)))],
    ga.length > 0 && [el('h2', null, ga.length === 1 ? 'Gargalo' : 'Gargalos'), el('p', { class: 'fraco' }, 'Funciona, mas deixa o computador mais lento do que poderia ser.'), el('ul', { class: 'pontos' }, ga.map(x => ponto(x, salvo)))],
    el('h2', null, 'Peça por peça'), el('ul', { class: 'pecas-testadas' }, (r.componentes || []).map(cartao)),
    lim.length > 0 && [el('h2', null, 'Limites do teste'), el('ul', { class: 'limites' }, lim.map(([c, l]) => el('li', null, `${c}: ${l}`)))],
    dados.length > 0 && el('details', null, el('summary', null, 'Dados completos'), dados.map(c => el('div', null, el('h3', null, PECAS[c.id]), qualquer(c.dados)))),
  ].flat(2).filter(Boolean);
}
/** Texto simples para colar num chamado. */
export function texto(r, maquina, quando) {
  const l = [`Ravel-Cleanup, teste de componentes, ${maquina}, ${quando}`, r.titulo + '.', r.cancelado && `Cancelado antes do fim. Não foram testados: ${r.naoTestados.map(curto).join(', ')}.`, r.naoConfirmados?.length > 0 && `Não foi possível confirmar: ${r.naoConfirmados.map(curto).join(', ')}.`, ''].filter(x => x !== false);
  for (const x of r.pontos || []) l.push(`[${x.tipo === 'gargalo' ? 'Gargalo' : 'Problema'}] ${x.titulo}. ${x.detalhe}${x.fazer ? ' O que fazer: ' + x.fazer : ''}`);
  for (const c of r.componentes || []) l.push('', `${PECAS[c.id]}: ${c.resumo}`, ...(c.medidas || []).map(m => `  ${m.grupo ? m.grupo + ', ' : ''}${m.nome}: ${m.valor}${m.referencia ? ` (${m.referencia})` : ''}`));
  return l.join('\r\n');
}
