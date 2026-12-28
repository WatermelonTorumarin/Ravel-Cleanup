// Desenho dos resultados: componente, diagnóstico geral, "fazer uma geral", reparos e dados completos.
import * as P from './solucionador.js';
import { resultado as testados } from './testes.js';
import { el, estado, aviso, rotulo, valor, vazio, num, dataHora, NULO, ESTADOS } from './base.js';

export const nomes = {}, catalogo = {};
export const nomeDe = c => nomes[c] || { 'teste-processador': 'Teste do processador', 'teste-memoria': 'Teste da memória', 'teste-armazenamento': 'Teste dos discos', 'teste-video': 'Teste do vídeo', 'teste-placa-mae': 'Teste da placa-mãe', 'teste-bateria': 'Teste da bateria' }[c] || rotulo(c);

const simples = v => v === null || typeof v !== 'object';
const celula = (v, k) => el('td', { class: [typeof v === 'number' && 'n', vazio(v) && 'nulo', /^\d{4}-\d\d-\d\d/.test(v) && 'data'].filter(Boolean).join(' ') || null }, valor(v, k));

/** Tabela com as colunas pedidas: [chave, título] ou só chave. */
export function tabela(linhas, colunas) {
  if (!linhas?.length) return el('p', { class: 'fraco' }, 'Nenhum registro.');
  const cs = (colunas || [...new Set(linhas.flatMap(Object.keys))]).map(c => Array.isArray(c) ? c : [c, rotulo(c)]);
  return el('div', { class: 'rola' }, el('table', null,
    el('thead', null, el('tr', null, cs.map(([k, t]) => el('th', { scope: 'col', class: linhas.some(l => typeof l[k] === 'number') && 'n' }, t)))),
    el('tbody', null, linhas.map(l => el('tr', null, cs.map(([k]) => simples(l[k] ?? null) ? celula(l[k], k) : el('td', null, qualquer(l[k]))))))));
}
/** Mostra qualquer dado do backend, por mais aninhado que venha. */
export function qualquer(v, k = '') {
  if (simples(v)) return el('span', { class: vazio(v) && 'nulo' }, valor(v, k));
  if (Array.isArray(v)) {
    if (!v.length) return el('p', { class: 'fraco' }, 'Nenhum registro.');
    if (v.every(simples)) return el('p', null, v.map(x => valor(x, k)).join(', '));
    if (v.every(x => !simples(x) && Object.values(x).every(simples))) return tabela(v);
    return el('div', null, v.map(x => qualquer(x)));
  }
  return el('div', { class: 'rola' }, el('table', null, el('tbody', null, Object.entries(v).map(([c, x]) => el('tr', null, el('th', { scope: 'row' }, rotulo(c)), el('td', null, qualquer(x, c)))))));
}
function dobra(titulo, montar) {
  const d = el('details', null, el('summary', null, titulo));
  d.addEventListener('toggle', () => { if (d.open && d.children.length < 2) d.append(montar()); });
  return d;
}

/* ---------- Cartão do início ---------- */
const m = (v, k, texto) => vazio(v) ? null : [el('b', null, valor(v, k)), ' ' + texto];
const temp = (v, k = 'temperaturaC') => vazio(v) ? ['Temperatura ', NULO] : [el('b', null, valor(v, k))];
const MEDIDAS = {
  processador: d => [temp(d.temperaturaC), m(d.usoPct, 'usoPct', 'de uso') || ['Uso ', NULO]],
  memoria: d => [m(d.usoPct, 'usoPct', 'de uso') || ['Uso ', NULO], m(d.livreGB, 'livreGB', 'livres')],
  armazenamento: d => [temp(d.temperaturaMaisAltaC), m(d.menorVidaRestantePct, 'xPct', 'de vida restante') || m(d.discos, '', d.discos === 1 ? 'disco' : 'discos')],
  video: d => [temp(d.temperaturaC), m(d.usoPct, 'usoPct', 'de uso') || ['Uso ', NULO]],
  'placa-mae': d => [vazio(d.modelo) ? ['Modelo ', NULO] : [d.modelo]],
  bateria: d => d.presente === false ? [] : [m(d.cargaPct, 'cargaPct', 'de carga') || ['Carga ', NULO], m(d.saudePct, 'saudePct', 'da capacidade original')],
  windows: d => [vazio(d.ligadoHaDias) ? null : ['Ligado há ', el('b', null, valor(d.ligadoHaDias, 'ligadoHaDias'))], d.reinicioPendente === true && ['Reinício pendente']],
  logs: d => [m(d.telasAzuis, '', d.telasAzuis === 1 ? 'tela azul' : 'telas azuis'), m(d.desligamentosInesperados, '', d.desligamentosInesperados === 1 ? 'desligamento inesperado' : 'desligamentos inesperados')],
};
export const medidas = r => (MEDIDAS[r.componente]?.(r.destaques || {}) || []).filter(Boolean).map(x => el('div', null, x));
/** Motivo principal, para o cartão não dizer só "Atenção". */
export const motivo = r => { const a = (r.achados || []).filter(x => x.gravidade === r.estado); return r.estado === 'atencao' || r.estado === 'critico' ? a[0] && a[0].titulo.replace(/ \(.*\)$/, '') + (a.length > 1 ? `\u00a0e\u00a0mais\u00a0${a.length - 1}` : '') : null; };
export const semBateria = r => r.componente === 'bateria' && r.destaques?.presente === false;

/* ---------- Listas ---------- */
const ORDEM = { critico: 0, atencao: 1, desconhecido: 2, ok: 3 };
/** Achado "ok" é só informação: vai sem selo de estado. */
function linhaAchado(a, comNome) {
  const r = catalogo[a.reparoId], resolver = a.gravidade !== 'ok' && P.tem(a.chave), inicio = /^inicializacao-(des|re)ativar$/.test(a.reparoId || '');
  return el('li', null, el('div', null,
    a.gravidade === 'ok' ? el('h3', null, a.titulo) : el('h3', null, estado(a.gravidade, comNome ? el('span', null, a.titulo, el('span', { class: 'onde' }, ` (${nomeDe(a.componente).replace(/ \(.*/, '')})`)) : a.titulo)),
    el('div', { class: a.gravidade !== 'ok' && 'recuo' }, el('p', null, a.detalhe), a.recomendacao && el('p', { class: 'fraco' }, 'O que fazer: ' + a.recomendacao))),
    resolver ? el('div', { class: 'acoes' }, el('a', { class: 'botao discreto', href: '#/solucionador/' + encodeURIComponent(a.chave), 'aria-label': 'Resolver: ' + a.titulo }, 'Resolver')) : r && el('div', { class: 'acoes' }, inicio ? el('a', { class: 'botao discreto', href: '#/inicializacao' }, 'Escolher programas') : el('button', { type: 'button', class: 'discreto', 'data-reparo': r.id }, r.titulo + '…')));
}
export function achados(lista, comNome) {
  const l = [...(lista || [])].sort((a, b) => ORDEM[a.gravidade] - ORDEM[b.gravidade]), agir = l.filter(a => a.gravidade !== 'ok'), info = l.filter(a => a.gravidade === 'ok');
  return [agir.length && [el('h2', null, 'Precisa de atenção'), el('ul', { class: 'linhas' }, agir.map(a => linhaAchado(a, comNome)))], info.length && [el('h2', null, 'Bom saber'), el('ul', { class: 'linhas' }, info.map(a => linhaAchado(a, comNome)))]].filter(Boolean).flat();
}
const limitacoes = l => l?.length ? [el('h2', null, 'O que não foi verificado'), el('ul', { class: 'limites' }, l.map(x => el('li', null, x)))] : [];

function medidores(d, teste) {
  const e = Object.entries(d || {}); if (!e.length) return null;
  return el('dl', { class: 'medidores' }, e.map(([k, v]) => el('div', { class: typeof v === 'string' && v.length > 14 && !vazio(v) && 'longo' }, el('dt', null, teste && k === 'temperaturaMaximaC' ? 'Temperatura máxima' : rotulo(k)), el('dd', { class: vazio(v) && 'nulo' }, simples(v) ? valor(v, k) : JSON.stringify(v)))));
}

/* ---------- Partes próprias de cada componente ---------- */
const SAUDE = { 'Saudável': 'ok', 'Alerta': 'atencao', 'Ruim': 'critico' };
function discos(d) {
  const nome = x => [x.modelo || 'Disco sem nome', x.letras?.length ? ` (${x.letras.join(' ')})` : ''];
  return [
    d.discos?.length && [el('h2', null, 'Discos'), el('ul', { class: 'linhas' }, d.discos.map(x => el('li', null, el('div', null,
      el('h3', null, estado(SAUDE[x.saude], nome(x).join(''))),
      el('div', { class: 'recuo fraco' }, el('p', null, [`Saúde: ${x.saude === 'Desconhecida' || !x.saude ? 'não verificada' : x.saude.toLowerCase()}`, `${valor(x.tamanhoGB, 'tamanhoGB')}`, `temperatura ${valor(x.temperaturaC, 'temperaturaC')}`, x.ssd !== false && `vida restante ${valor(x.vidaRestantePct, 'vidaRestantePct')}`, vazio(x.horasLigado) ? 'tempo ligado ' + NULO : `ligado por ${num(x.horasLigado, 0)} h`].filter(Boolean).join(', ') + '.'))))))],
    d.volumes?.length && [el('h2', null, 'Espaço livre'), el('ul', { class: 'linhas' }, d.volumes.map(v => { const g = v.livrePct < 5 ? 'critico' : v.livrePct < 12 ? 'atencao' : ''; return el('li', null, el('div', null, el('h3', null, [v.letra, v.nome].filter(Boolean).join(' ')), el('p', { class: 'fraco' }, `${valor(v.livreGB, 'livreGB')} livres de ${valor(v.tamanhoGB, 'tamanhoGB')} (${valor(v.livrePct, 'livrePct')})`), barra(100 - v.livrePct, g))); }))],
    el('p', { class: 'acoes fim' }, el('a', { class: 'botao discreto', href: '#/historico' }, 'Ver evolução dos discos')),
  ];
}
function barra(pct, classe) { const i = el('i'); i.style.width = Math.max(0, Math.min(100, pct)) + '%'; return el('div', { class: 'barra ' + classe, 'aria-hidden': 'true' }, i); }
const pesados = d => d.processosMaisPesados?.length ? [el('h2', null, 'Programas mais pesados'), tabela(d.processosMaisPesados, ['nome', 'cpuPct', 'memoriaMB', 'instancias'])] : [];
const PROPRIAS = {
  processador: pesados, memoria: pesados, armazenamento: discos,
  windows: d => d.inicializacao ? [el('p', { class: 'acoes fim' }, el('a', { class: 'botao discreto', href: '#/inicializacao' }, 'Programas da inicialização'))] : [],
  logs: d => [d.outrosErros?.length && [el('h2', null, 'Outros erros registrados'), tabela(d.outrosErros.map(x => ({ ...x, quando: x.ultimo })), [['quantidade', 'Vezes'], ['quando', 'Último'], ['origem', 'Origem'], ['codigo', 'Código'], ['exemplo', 'Exemplo']])]],
};

/** Corpo de um resultado de componente ou teste. */
export function componente(r) {
  const d = r.dados || {}, chaves = Object.keys(d).filter(k => !simples(d[k]) || !vazio(d[k]));
  return [
    el('div', null, estado(r.estado, semBateria(r) ? 'Sem bateria' : null), el('p', { class: 'resumo' }, r.resumo)),
    medidores(semBateria(r) ? null : r.destaques, r.componente.startsWith('teste-')),
    achados(r.achados), PROPRIAS[r.componente]?.(d) || [], limitacoes(r.limitacoes),
    chaves.length ? [el('h2', null, 'Dados completos'), chaves.map(k => dobra(rotulo(k), () => qualquer(d[k], k)))] : [],
  ].flat(3).filter(Boolean);
}
export function geral(g, salvo) {
  return [
    el('div', null, estado(g.estado), el('p', { class: 'resumo' }, g.resumo)),
    achados(g.achados, true),
    el('h2', null, 'Por componente'),
    el('ul', { class: 'linhas' }, (g.componentes || []).map(c => el('li', null, el('div', null, el('h3', null, estado(c.estado, nomeDe(c.componente) + (semBateria(c) ? '' : ': ' + ESTADOS[c.estado in ESTADOS ? c.estado : 'desconhecido'].toLowerCase()))), el('p', { class: 'recuo fraco' }, c.resumo), salvo && el('div', { class: 'recuo' }, dobra('Detalhes', () => el('div', null, componente(c))))), !salvo && el('div', { class: 'acoes' }, el('button', { type: 'button', class: 'texto', 'data-componente': c.componente, 'aria-label': 'Detalhes de ' + nomeDe(c.componente) }, 'Detalhes'))))),
  ].flat(2);
}

/** Lista do que cada reparo fez. */
export function reparos(o, pedido) {
  const falta = (o.reparos || []).filter(r => r.faltouPontoRestauracao), risco = (o.reparos || []).filter(r => r.faltouBackup);
  return [
    o.simulacao && aviso('Simulação: nada foi alterado no computador.', true),
    o.cancelado && aviso('Cancelado no meio. A lista abaixo mostra só o que chegou a rodar; o restante não foi feito.'),
    o.precisaReiniciar && aviso('Reinicie o computador para concluir. O Ravel-Cleanup não reinicia sozinho.'),
    o.pontoDeRestauracao && el('p', { class: 'fraco', style: 'margin-top:16px' }, 'Ponto de restauração: ' + o.pontoDeRestauracao),
    el('ul', { class: 'linhas' }, (o.reparos || []).map(r => el('li', null, el('div', null,
      el('h3', null, estado(r.sucesso ? (o.simulacao ? 'desconhecido' : 'ok') : /^(Cancelado\.$|Não executado)/.test(r.mensagem) ? 'atencao' : 'critico', `${r.titulo || catalogo[r.id]?.titulo || r.id}: ${r.sucesso ? (o.simulacao ? 'simulado' : 'feito') : r.mensagem === 'Cancelado.' ? 'cancelado' : /^Não executado/.test(r.mensagem) ? 'não executado' : 'falhou'}`)),
      el('div', { class: 'recuo' }, el('p', { class: 'fraco' }, r.mensagem), !vazio(r.dados) && dobra('Detalhes', () => r.dados.saida ? el('pre', null, r.dados.saida) : qualquer(r.dados))))))),
    falta.length && pedido && el('div', { class: 'acoes fim' }, el('button', { type: 'button', 'data-sem-ponto': falta.map(r => r.id).join(' ') }, 'Executar sem ponto de restauração…')),
    risco.length && pedido && el('div', { class: 'acoes fim' }, el('button', { type: 'button', 'data-com-backup': risco.map(r => r.id).join(' ') }, `O backup do disco ${risco[0].faltouBackup} está feito, executar…`)),
  ].filter(Boolean);
}
export function solucao(s, salvo) {
  const a = s.reparosAutomaticos || {}, sug = s.sugestoesParaConfirmar || [], manual = s.exigemAcaoManual || [];
  const escolhiveis = sug.filter(x => !/^inicializacao-(des|re)ativar$/.test(x.id)), inicio = sug.filter(x => !escolhiveis.includes(x));
  return [
    el('div', null, estado(s.diagnostico?.estado), el('p', { class: 'resumo' }, s.diagnostico?.resumo)),
    el('h2', null, a.simulacao ? 'O que seria corrigido' : 'Correções automáticas'), reparos(a),
    salvo && sug.length > 0 && [el('h2', null, 'Precisa da sua confirmação'), el('form', { id: 'sugestoes' },
      escolhiveis.map(x => el('label', { class: 'escolha' }, el('input', { type: 'checkbox', name: 'reparo', value: x.id }), el('span', { class: 'corpo' }, el('h3', null, x.titulo), el('p', null, x.descricao), el('p', { class: 'fraco' }, `Motivo: ${(x.motivos || []).join('; ')}. Impacto: ${x.impacto}. Duração: ${x.duracao}.`)))),
      escolhiveis.length > 0 && el('div', { class: 'acoes fim' }, el('button', { type: 'submit' }, 'Executar os marcados…'))),
      inicio.map(x => el('ul', { class: 'linhas' }, el('li', null, el('div', null, el('h3', null, x.titulo), el('p', { class: 'fraco' }, `Motivo: ${(x.motivos || []).join('; ')}. Impacto: ${x.impacto}.`)), el('div', { class: 'acoes' }, el('a', { class: 'botao discreto', href: '#/inicializacao' }, 'Escolher programas')))))],
    salvo && manual.length > 0 && [el('h2', null, 'Só dá para resolver manualmente'), el('ul', { class: 'linhas' }, manual.map(x => linhaAchado(x, true)))],
    !salvo && P.abertos().length > 0 && [el('h2', null, P.abertos().length === 1 ? 'Falta resolver 1 problema' : `Faltam resolver ${P.abertos().length} problemas`), el('p', { class: 'acoes fim' }, el('a', { class: 'botao destaque', href: '#/solucionador' }, 'Solucionador de problemas'))],
  ].flat(2).filter(Boolean);
}

/** Relatório do solucionador: o que foi tentado em cada problema. */
const FIM = { resolvido: ['ok', 'resolvido'], feito: ['desconhecido', 'feito, confirmar depois'], falhou: ['atencao', 'não resolvido'] };
const tentativas = o => [o.simulacao && aviso('Simulação: nada foi alterado no computador.', true), o.cancelado && aviso('Cancelado no meio.'), o.pontoDeRestauracao && el('p', { class: 'fraco' }, 'Ponto de restauração: ' + o.pontoDeRestauracao),
  el('ul', { class: 'linhas' }, o.problemas.map(p => { const [e, t] = FIM[p.estado] || ['desconhecido', o.simulacao ? 'simulado' : 'sem mudança']; return el('li', null, el('div', null, el('h3', null, estado(e, `${p.titulo}: ${t}`)), el('div', { class: 'recuo' }, (p.passos || []).map(s => el('p', { class: 'fraco' }, s.texto + (s.mensagem ? ': ' + s.mensagem : '.')))))); }))].filter(Boolean);

/** Texto simples para colar num chamado. */
export function texto(g, maquina, quando, reparados) {
  const l = [`Ravel-Cleanup, ${maquina}, ${quando}`, g.resumo, ''];
  for (const a of [...(g.achados || [])].filter(a => a.gravidade !== 'ok').sort((a, b) => ORDEM[a.gravidade] - ORDEM[b.gravidade])) l.push(`[${a.gravidade === 'critico' ? 'CRÍTICO' : 'Atenção'}] ${a.titulo}. ${a.detalhe}${a.recomendacao ? ' O que fazer: ' + a.recomendacao : ''}`);
  l.push('', ...(g.componentes || []).map(c => `${nomeDe(c.componente)}: ${c.resumo}`));
  if (reparados?.reparos?.length) l.push('', reparados.simulacao ? 'Simulação de reparos (nada foi alterado):' : 'Reparos feitos:', ...reparados.reparos.map(r => `${r.titulo}: ${r.mensagem}`));
  return l.join('\r\n');
}
/** Relatório salvo, já em JSON. */
export function relatorio(j) {
  const r = j.resultado, cab = el('p', { class: 'fraco' }, `${j.maquina}, ${dataHora(j.quando)}`);
  const t = el('div', null, [cab, r?.diagnostico ? solucao(r, true) : r?.problemas ? tentativas(r) : r?.pontos ? testados(r, true) : r?.componentes ? geral(r, true) : r?.reparos ? reparos(r) : r?.componente ? componente(r) : qualquer(r)].flat());
  // Registro do que foi visto naquele dia: sem botões que agiriam no computador de hoje.
  const limpar = () => t.querySelectorAll('[data-reparo],[data-sem-ponto],a.botao').forEach(b => (b.closest('.acoes') || b).remove());
  limpar(); t.addEventListener('toggle', () => setTimeout(limpar), true);
  return t;
}
