// Solucionador de problemas: lista à esquerda, soluções e andamento à direita.
import { el, estado, aviso, api, perguntar } from './base.js';
import * as T from './tarefa.js';

let lista = [], sel = null, rodar = () => {}, avisar = () => {}, endereco = () => {}, partes = null, seguindo = true, assinatura = '';
const opcao = {}, backup = {}, ultimos = {}; // por problema: solução marcada, backup confirmado, última tentativa
export const configurar = (f, avisa, vai) => { rodar = f; avisar = avisa; endereco = vai; };
export async function carregar() { lista = await api('/problemas'); if (!lista.some(p => p.chave === sel)) sel = null; }

// "Feito" com conserto físico pendente ainda depende do técnico.
const tratado = p => p.estado === 'resolvido' || p.estado === 'feito' && p.quem !== 'tecnico';
/** Problemas que ainda pedem alguma coisa. "info" é só sugestão. */
export const abertos = () => lista.filter(p => p.quem !== 'info' && !tratado(p));
export const automaticos = () => abertos().filter(p => p.automatico && p.estado !== 'falhou');
export const tem = chave => lista.some(p => p.chave === chave);
export const total = () => lista.length;
/** Esta tarefa é acompanhada dentro da própria tela. */
export const rodando = () => T.ativa() && T.atual.pedido?.destino === '#/solucionador';
const itemDe = chave => (rodando() ? T.atual.foto?.itens?.find(i => i.chave === chave) : null) || null;

export function terminou(f, pedido) {
  for (const i of f.resultado?.problemas || f.itens || []) {
    ultimos[i.chave] = { ...i, simulacao: !!pedido?.corpo?.simular };
    // Não bastou: deixa marcada a próxima solução da lista.
    const p = lista.find(x => x.chave === i.chave); if (!p || i.estado !== 'falhou' || i.faltouPontoRestauracao) continue;
    const n = p.acoes.findLastIndex(a => i.passos.some(s => s.texto.endsWith(a.titulo))); if (p.acoes[n + 1]) opcao[p.chave] = p.acoes[n + 1].id;
  }
}

/* ---------- Pedidos ---------- */
const botao = (t, f, classe, mais) => el('button', { type: 'button', class: classe, onclick: f, ...mais }, t);
const enviar = (itens, simular, extra) => {
  seguindo = true; for (const i of itens) delete ultimos[i.chave]; if (itens.length === 1) sel = itens[0].chave;
  return rodar({ nome: simular ? 'Simulando a solução' : itens.length > 1 ? 'Resolvendo os problemas' : 'Resolvendo o problema', caminho: '/problemas/resolver', destino: '#/solucionador', fica: true, corpo: { itens, simular, ...extra } });
};
const VOLTAR = { texto: 'Voltar', classe: 'discreto', foco: true };
const minuscula = t => t.replace(/^./, c => c.toLowerCase());

/** Caixa com o que dá para marcar. Devolve { itens, simular } ou null. */
export async function escolher(acao, por) {
  const itens = await api(`/escolhas/${acao.id}${por ? '?por=' + por : ''}`);
  if (!itens.length) { await perguntar(acao.titulo, el('p', null, acao.id === 'disco-reparar' ? 'Não há outro disco para reparar. O disco do Windows só é reparado no próximo reinício.' : 'Nenhum programa para escolher agora.'), [VOLTAR]); return null; }
  let falta = false;
  for (;;) {
    const f = el('div', { role: 'group', 'aria-label': 'Opções' }, itens.map(i => el('label', { class: 'escolha' }, el('input', { type: acao.id === 'disco-reparar' ? 'radio' : 'checkbox', name: 'item', value: i.id }), el('span', { class: 'corpo' }, el('b', null, i.nome), el('p', { class: 'pequeno fraco' }, i.detalhe)))));
    const v = await perguntar(acao.titulo, [el('p', null, `Impacto: ${acao.impacto}. Duração: ${acao.duracao}.`), falta && aviso('Marque ao menos um item.'), f], [VOLTAR, { texto: 'Simular', classe: 'discreto', valor: 'simular' }, { texto: 'Executar nos marcados', valor: 'executar' }]);
    if (!v) return null;
    const marcados = [...f.querySelectorAll('input:checked')].map(i => i.value);
    if (marcados.length) return { itens: marcados, simular: v === 'simular' };
    falta = true;
  }
}
async function tentar(p, simular, extra = {}) {
  const a = p.acoes.find(x => x.id === opcao[p.chave]), corpo = { backupFeito: !!backup[p.chave], ...extra };
  if (a.escolha) { let v; try { v = await escolher(a, p.componente); } catch (e) { return avisar(e.message); } if (!v) return; corpo.parametros = { itens: v.itens }; simular = v.simular; }
  else if (a.irreversivel && !simular) {
    const reinicia = a.id.startsWith('reiniciar');
    if (!await perguntar(a.titulo + '?', [el('p', null, a.descricao), el('p', null, reinicia ? 'Todos os programas serão fechados. Salve o que estiver aberto.' : `Impacto: ${a.impacto}. Duração: ${a.duracao}.`)], [VOLTAR, { texto: reinicia ? 'Reiniciar agora' : 'Executar', valor: 1 }])) return;
  }
  enviar([{ chave: p.chave, acao: a.id }], simular, corpo);
}
async function semPonto(p) {
  if (await perguntar('Tentar sem ponto de restauração?', aviso('Sem ponto de restauração, não há como desfazer pelo Windows se algo der errado.'), [VOLTAR, { texto: 'Tentar mesmo assim', valor: 1 }])) tentar(p, false, { aceitarSemPontoRestauracao: true });
}
async function resolverTodos() {
  const ps = automaticos();
  const v = await perguntar(`Resolver ${ps.length} problemas`, [
    el('p', null, 'O app cria um ponto de restauração, tenta as soluções na ordem e confere cada uma. Só passa para a próxima se a anterior não bastar.'),
    el('ul', null, ps.map(p => el('li', null, el('h3', null, p.titulo), p.acoes.slice(0, p.tentar).map((a, i) => el('p', { class: 'pequeno' }, `${i + 1}. ${a.titulo}`, el('span', { class: 'fraco' }, `. Impacto: ${a.impacto}. Duração: ${a.duracao}.`)))))),
  ], [VOLTAR, { texto: 'Simular', classe: 'discreto', valor: 's' }, { texto: `Resolver os ${ps.length}`, classe: 'destaque', valor: 'x' }]);
  if (v) enviar(ps.map(p => ({ chave: p.chave })), v === 's');
}

/* ---------- Painel da esquerda ---------- */
const FRASE = { fila: 'Na fila', rodando: 'Resolvendo…', resolvido: 'Resolvido', feito: 'Feito, confirmar depois', falhou: 'Não resolvido' };
const situacao = p => itemDe(p.chave)?.estado || p.estado;
function linha(p) {
  const s = situacao(p), info = p.quem === 'info';
  return el('button', { type: 'button', 'data-chave': p.chave, 'aria-current': p.chave === sel && 'true', onclick: () => { seguindo = false; escolherProblema(p.chave, true); } },
    info ? null : estado(s === 'resolvido' ? 'ok' : s === 'feito' ? 'desconhecido' : p.gravidade, ''), el('span', null, p.titulo, el('small', null, s === 'feito' && p.quem === 'tecnico' ? 'Feito, falta a sua parte' : FRASE[s] || p.detalhe)));
}
function pintarLista() {
  const foco = document.activeElement?.closest?.('.duplo nav [data-chave]')?.dataset.chave, y = partes.nav.scrollTop, auto = automaticos().length, ps = lista.filter(p => p.quem !== 'info'), info = lista.filter(p => p.quem === 'info');
  partes.todos.replaceChildren(...(auto > 1 ? [botao(`Resolver os ${auto} automáticos`, resolverTodos, 'destaque', { disabled: T.ativa() })] : []));
  partes.nav.replaceChildren(...ps.map(linha), ...(info.length ? [el('h2', null, 'Bom saber'), ...info.map(linha)] : []));
  partes.nav.scrollTop = y;
  if (foco) partes.nav.querySelector(`[data-chave="${CSS.escape(foco)}"]`)?.focus({ preventScroll: true });
}
function escolherProblema(chave, clique) {
  sel = chave; endereco('#/solucionador/' + encodeURIComponent(chave)); // senão a tela volta ao problema do endereço quando é refeita
  for (const b of partes.nav.querySelectorAll('[data-chave]')) if (b.dataset.chave === chave) { b.setAttribute('aria-current', 'true'); if (!clique) b.scrollIntoView({ block: 'nearest' }); } else b.removeAttribute('aria-current');
  pintarDetalhe(); partes.det.scrollTop = 0;
  // Uma coluna só: o detalhe fica abaixo da lista, então leva a pessoa até ele.
  if (clique && partes.det.offsetTop > partes.nav.offsetTop + 40) { const h = partes.det.querySelector('h2'); h.tabIndex = -1; h.style.outline = 'none'; h.focus({ preventScroll: true }); partes.det.scrollIntoView({ block: 'start' }); }
}

/* ---------- Painel da direita ---------- */
const MARCA = { feito: 'ok', falhou: 'atencao', continua: 'atencao', nada: 'desconhecido', simulado: 'desconhecido' };
const passos = i => i.passos?.length ? el('ul', { class: 'etapas' }, i.passos.map(s => el('li', { class: s.estado === 'fazendo' && 'agora' }, MARCA[s.estado] ? estado(MARCA[s.estado], s.texto) : el('span', { class: 'estado' }, s.texto), s.mensagem && el('p', { class: 'pequeno fraco' }, s.mensagem)))) : null;
function andamento(i) {
  const cancelando = T.atual.cancelando === T.atual.id;
  partes.prog = { texto: el('span', { role: 'status' }, i.etapa), pct: el('b', null, i.percentual + '%'), barra: el('i', { style: `transform:scaleX(${i.percentual / 100})` }), caixa: el('div', { class: 'barra viva', role: 'progressbar', 'aria-label': 'Progresso', 'aria-valuemin': 0, 'aria-valuemax': 100, 'aria-valuenow': i.percentual }) };
  partes.prog.caixa.append(partes.prog.barra);
  return [el('h3', null, 'Andamento'), el('div', { class: 'andando' }, partes.prog.texto, partes.prog.pct, partes.prog.caixa), passos(i), el('div', { class: 'acoes fim' }, botao(cancelando ? 'Cancelando…' : 'Cancelar', T.cancelar, 'discreto', { disabled: cancelando }))];
}
function opcoes(p) {
  const trava = a => a.exigeBackup && p.discoEmRisco && !backup[p.chave], livre = p.acoes.filter(a => !trava(a));
  if (!livre.some(a => a.id === opcao[p.chave])) opcao[p.chave] = livre[0]?.id;
  const ocupado = T.ativa() || !livre.length;
  return [
    p.discoEmRisco && el('div', { class: 'aviso' }, estado('atencao', ''), el('div', null, el('p', null, `${p.saudeIncerta ? `Não deu para ler a saúde do disco ${p.discoEmRisco}.` : `O disco ${p.discoEmRisco} está com defeito.`} O reparo pode piorar um disco que está falhando, então faça o backup antes.`),
      el('label', { class: 'escolha solta' }, el('input', { type: 'checkbox', checked: backup[p.chave], onchange: e => { backup[p.chave] = e.target.checked; pintarDetalhe(); partes.det.querySelector('.aviso input')?.focus(); } }), el('span', { class: 'corpo' }, `O backup do disco ${p.discoEmRisco} está feito`)))),
    el('div', { role: 'radiogroup', 'aria-label': 'Soluções para ' + p.titulo }, p.acoes.map((a, i) => el('label', { class: 'escolha' + (trava(a) ? ' travada' : '') }, el('input', { type: 'radio', name: 'solucao', value: a.id, checked: opcao[p.chave] === a.id, disabled: trava(a), onchange: () => { opcao[p.chave] = a.id; } }),
      el('span', { class: 'corpo' }, el('b', null, a.titulo), i === 0 && p.acoes.length > 1 && p.estado === 'aberto' && el('span', { class: 'selo' }, ' Recomendada'), el('p', { class: 'pequeno' }, a.descricao),
        el('p', { class: 'pequeno fraco' }, `Impacto: ${a.impacto}. Duração: ${a.duracao}.${i === 0 && p.tentar > 1 ? ` Se não bastar, o app tenta em seguida: ${p.acoes.slice(1, p.tentar).map(x => minuscula(x.titulo)).join('; ')}.` : ''}`))))),
    el('div', { class: 'acoes fim' }, botao('Tentar esta solução', () => tentar(p, false), 'destaque', { disabled: ocupado }), botao('Simular', () => tentar(p, true), 'discreto', { disabled: ocupado })),
  ];
}
function pintarDetalhe() {
  const p = lista.find(x => x.chave === sel), i = p && itemDe(p.chave), u = p && ultimos[p.chave]; partes.prog = null; if (!p) return partes.det.replaceChildren();
  const cab = [el('h2', { class: 'titulo' }, p.titulo), el('p', { class: 'fraco' }, p.detalhe)];
  if (i && (i.estado === 'fila' || i.estado === 'rodando')) return partes.det.replaceChildren(...[cab, andamento(i)].flat().filter(Boolean));
  const s = i ? { ...i } : p, est = s.estado, msg = s.mensagem || p.mensagem, passo = i || u;
  const resultado = est === 'resolvido' ? [el('h3', null, estado('ok', 'Resolvido')), msg && el('p', null, msg)]
    : est === 'feito' ? [el('h3', null, estado('desconhecido', 'Feito')), msg && el('p', null, msg), el('p', { class: 'fraco' }, passo?.precisaReiniciar ? 'Reinicie o computador e verifique de novo para confirmar.' : p.quem === 'tecnico' ? 'O problema só acaba com o conserto abaixo.' : 'Só dá para confirmar depois, com uma nova verificação.')]
      : est === 'falhou' ? [el('h3', null, estado('atencao', 'Não resolvido')), msg && el('p', null, msg), passo?.faltouPontoRestauracao && el('div', { class: 'acoes fim' }, botao('Tentar sem ponto de restauração…', () => semPonto(p), 'discreto', { disabled: T.ativa() }))]
        : passo?.simulacao ? [aviso('Simulação: nada foi alterado no computador.', true)] : msg ? [aviso(msg, true)] : [];
  const feito = passo && [resultado.length ? null : el('h3', null, 'Última tentativa'), passos(passo)];
  partes.det.replaceChildren(...[cab, resultado, feito,
    est !== 'resolvido' && (p.tecnico || p.acoes.length > 0) && el('h3', null, est === 'aberto' ? 'O que fazer' : p.acoes.length ? 'Outras soluções' : 'O que fazer'), est !== 'resolvido' && p.tecnico && el('p', null, p.tecnico),
    est !== 'resolvido' && p.acoes.length > 0 && opcoes(p)].flat(2).filter(Boolean));
}

/* ---------- Andamento ao vivo ---------- */
T.ouvir(() => {
  if (!partes?.det.isConnected) return;
  const its = rodando() ? T.atual.foto?.itens || [] : [], nova = T.ativa() + '|' + (T.atual.cancelando === T.atual.id) + '|' + its.map(i => i.chave + i.estado + (i.passos || []).map(s => s.estado).join()).join('|');
  if (nova !== assinatura) {
    assinatura = nova; const agora = its.find(i => i.estado === 'rodando'), foco = partes.det.contains(document.activeElement);
    pintarLista(); if (seguindo && agora && agora.chave !== sel) escolherProblema(agora.chave); else pintarDetalhe();
    if (foco) (partes.det.querySelector('.acoes button:not(:disabled)') || partes.det.querySelector('h2'))?.focus({ preventScroll: true });
    return;
  }
  const i = itemDe(sel); if (!i || !partes.prog) return;
  if (partes.prog.texto.textContent !== i.etapa) partes.prog.texto.textContent = i.etapa;
  partes.prog.pct.textContent = i.percentual + '%'; partes.prog.barra.style.transform = `scaleX(${i.percentual / 100})`; partes.prog.caixa.setAttribute('aria-valuenow', i.percentual);
});

/** Corpo da tela. A chave vem do endereço quando a pessoa clicou em "Resolver" noutra tela. */
export function tela(chave) {
  if (chave && tem(chave)) sel = chave;
  sel ??= (itemDeRodando() || abertos()[0] || lista[0])?.chave;
  partes = { nav: el('nav', { 'aria-label': 'Problemas' }), todos: el('div', { class: 'todos' }), det: el('div', { class: 'det' }) };
  assinatura = ''; pintarLista(); pintarDetalhe(); const nav = partes.nav;
  queueMicrotask(() => { const b = nav.querySelector('[aria-current]'); if (b && nav.scrollHeight > nav.clientHeight) nav.scrollTop = Math.max(0, b.offsetTop - nav.offsetTop - 80); });
  return el('div', { class: 'duplo' }, el('div', { class: 'lado' }, partes.todos, partes.nav), partes.det);
}
const itemDeRodando = () => rodando() && T.atual.foto?.itens?.find(i => i.estado === 'rodando');
