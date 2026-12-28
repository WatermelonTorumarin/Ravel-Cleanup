// Telas, navegação e ações. A rota fica no endereço (#/...), então Voltar funciona.
import { $, el, icone, estado, aviso, api, perguntar, quandoPerder, dataHora, num } from './base.js';
import * as T from './tarefa.js';
import * as R from './resultados.js';
import * as S from './sensores.js';
import * as P from './solucionador.js';
import * as B from './testes.js';

const sessao = { status: null, componentes: [], resultados: {}, geral: null, solucao: null, teste: null, reparo: null, dias: 7, fora: false, mensagem: null };
const ir = h => { if (location.hash === h) desenhar(); else location.hash = h; };
const ehInicio = id => /^inicializacao-(des|re)ativar$/.test(id);

/* ---------- Início de tarefas ---------- */
let iniciando = false;
async function rodar(pedido) {
  if (iniciando) return; // clique duplo
  sessao.mensagem = null;
  if (T.ativa()) return avisar('Já existe uma tarefa em andamento. Espere terminar ou cancele antes de começar outra.');
  iniciando = true;
  try { await T.iniciar(pedido); if (pedido.fica) pintarFaixa(); else ir('#/tarefa'); } catch (e) { if (!sessao.fora) avisar(e.message); } finally { iniciando = false; }
}
const avisar = t => { sessao.mensagem = t; pintarFaixa(); };
const verificar = (id, destino) => rodar({ nome: `Verificando ${id === 'logs' ? 'os logs do Windows' : R.nomeDe(id)}`, caminho: `/diagnosticos/${id}${id === 'logs' ? '?dias=' + sessao.dias : ''}`, destino: destino || '#/componente/' + id });
const verificarTudo = () => rodar({ nome: 'Verificando o computador', caminho: '/diagnosticos/geral', destino: '#/' });
P.configurar(rodar, t => { if (!sessao.fora) avisar(t); }, h => { if (naSolucao() && location.hash !== h) { history.replaceState(null, '', h); const topo = pilha.at(-1); if (topo) topo.h = h; } });
const executar = (ids, simular, extra = {}) => rodar({
  nome: simular ? 'Simulando reparos' : ids.length === 1 ? R.catalogo[ids[0]].titulo : 'Executando reparos', caminho: '/reparos/executar', destino: '#/reparo', ids,
  corpo: { ids, confirmados: simular ? [] : ids, simular, aceitarSemPontoRestauracao: false, ...extra },
});

T.configurar({
  perdeu: perder,
  async fim(f, pedido) {
    const r = f.resultado, tipo = f.tipo || '', soltar = () => { if (T.atual.id === f.id) T.atual.id = null; };
    if (f.estado === 'concluida') {
      if (tipo === 'diagnostico-geral') guardarGeral(r);
      else if (tipo === 'solucionador') { sessao.solucao = r; sessao.solucaoQuando = new Date(); guardarGeral(r.diagnostico); }
      else if (tipo.startsWith('diagnostico-')) sessao.resultados[r.resultado.componente] = { r: r.resultado, quando: new Date() };
      else if (tipo === 'testes') sessao.teste = { r, quando: new Date() };
      else if (tipo === 'reparo') { sessao.reparo = { r, pedido }; refletirInicializacao(r, pedido); }
      sessao.mensagem = null;
      if (tipo !== 'reparo') try { await P.carregar(); } catch { /* a perda de conexão já é tratada em api() */ }
      if (tipo === 'solucao') { P.terminou(f, pedido); if (naSolucao()) { soltar(); return desenhar(true); } }
      if (location.hash === '#/tarefa') { soltar(); trocar(pedido?.destino || '#/'); desenhar(true); return; }
      sessao.pronto = pedido; soltar();
    }
    if (location.hash === '#/tarefa' || tipo === 'solucao' && naSolucao()) desenhar(true); else pintarFaixa();
  },
});
function guardarGeral(g) { sessao.geral = { r: g, quando: new Date() }; for (const c of g.componentes || []) sessao.resultados[c.componente] = { r: c, quando: new Date() }; }
/** Reparo de inicialização que deu certo: atualiza a lista já carregada, sem repetir o diagnóstico. */
function refletirInicializacao(r, pedido) {
  const itens = pedido?.corpo?.parametros?.itens, l = sessao.resultados.windows?.r.dados?.inicializacao; if (!itens || !l || r.simulacao) return;
  for (const f of r.reparos) if (f.sucesso && ehInicio(f.id)) for (const i of l) if (itens.includes(i.id)) i.ativo = f.id === 'inicializacao-reativar';
}

const naSolucao = () => /^#\/solucionador(\/|$)/.test(location.hash);

/* ---------- Confirmações ---------- */
/** Mostra descrição e impacto de cada reparo antes de rodar. */
async function confirmarReparos(ids, extra, detalhe) {
  if (ids.length === 1 && R.catalogo[ids[0]].escolha && !extra?.parametros) {
    try { const v = await P.escolher(R.catalogo[ids[0]]); if (v) executar(ids, v.simular, { ...extra, parametros: { itens: v.itens } }); } catch (e) { if (!sessao.fora) avisar(e.message); }
    return;
  }
  const rs = ids.map(i => R.catalogo[i]), avancado = rs.some(r => r.nivel === 'avancado');
  const v = await perguntar(rs.length === 1 ? rs[0].titulo + '?' : `Executar ${rs.length} reparos?`, [
    el('ul', null, rs.map(r => el('li', null, rs.length > 1 && el('h3', null, r.titulo), el('p', null, r.descricao), el('p', { class: 'fraco' }, `Impacto: ${r.impacto}. Duração: ${r.duracao}.`)))),
    detalhe,
    extra?.aceitarSemPontoRestauracao ? aviso('Sem ponto de restauração, não há como desfazer pelo Windows se algo der errado.') : avancado && aviso('Um ponto de restauração é criado antes. Se o Windows não conseguir criar, o reparo avançado não roda.'),
  ], [{ texto: 'Voltar', classe: 'discreto', foco: true }, { texto: 'Simular', classe: 'discreto', valor: 'simular' }, { texto: 'Executar', valor: 'executar' }]);
  if (v) executar(ids, v === 'simular', extra);
}
async function fazerGeral() {
  const auto = Object.values(R.catalogo).filter(r => r.nivel === 'automatico');
  const v = await perguntar('Fazer uma geral neste computador?', [
    el('p', null, 'O programa verifica tudo e já aplica estas correções:'),
    el('ul', null, auto.map(r => el('li', null, el('h3', null, r.titulo), el('p', { class: 'fraco' }, r.descricao)))),
    el('p', null, 'Qualquer outro reparo aparece no fim, para você confirmar.'),
  ], [{ texto: 'Voltar', classe: 'discreto', foco: true }, { texto: 'Simular', classe: 'discreto', valor: 's' }, { texto: 'Fazer uma geral', classe: 'destaque', valor: 'x' }]);
  if (v) rodar({ nome: v === 's' ? 'Simulando a geral' : 'Fazendo uma geral', caminho: `/solucionador?simular=${v === 's'}`, destino: '#/solucao' });
}
async function encerrar() {
  const v = await perguntar('Encerrar o Ravel-Cleanup?', [el('p', null, 'O driver temporário de temperatura é removido em seguida. Espere alguns segundos antes de ejetar o SSD.'), S.arquivoGravando() && aviso('A gravação dos sensores será encerrada.')], [{ texto: 'Voltar', classe: 'discreto', foco: true }, { texto: 'Encerrar', valor: 1 }]);
  if (!v) return;
  try { await api('/app/encerrar', 'POST'); } catch (e) {
    if (e.codigo !== 409) return sessao.fora || avisar(e.message);
    const c = await perguntar('Ainda não dá para encerrar', el('p', null, e.message), [{ texto: 'Voltar', classe: 'discreto', foco: true }, T.ativa() && { texto: 'Cancelar a tarefa', valor: 1 }].filter(Boolean));
    if (c) { T.cancelar(); ir('#/tarefa'); }
    return;
  }
  sessao.fora = true; S.parar(); final('Ravel-Cleanup encerrado', 'Pode fechar esta janela. Espere alguns segundos antes de ejetar o SSD.');
}

/* ---------- Fim de sessão ---------- */
function perder(motivo) {
  if (sessao.fora) return;
  sessao.fora = true; S.parar();
  if (motivo === 'sessao') final('Sessão encerrada', 'Feche esta janela e abra o Ravel-Cleanup de novo.');
  else final('Sem conexão com o Ravel-Cleanup', 'O programa pode ter sido fechado. Se a janela preta ainda estiver aberta, tente de novo; se não, abra o Ravel-Cleanup outra vez.', el('button', { type: 'button', onclick: () => location.reload() }, 'Tentar de novo'));
}
function final(titulo, texto, acao) {
  if ($('dialogo').open) $('dialogo').close();
  $('faixa').replaceChildren(); $('encerrar').hidden = true; document.body.dataset.tela = 'inicio'; document.title = `${titulo} – Ravel-Cleanup`;
  $('conteudo').replaceChildren(el('section', { class: 'tarefa' }, el('h1', { tabindex: -1 }, titulo), el('p', null, texto), acao && el('div', { class: 'acoes fim' }, acao)));
}

/* ---------- Telas ---------- */
const tela = (titulo, acoes, ...corpo) => el('section', { class: 'tela' }, el('div', { class: 'topo' }, el('h1', null, titulo), acoes && el('div', { class: 'acoes' }, acoes)), corpo);
const botao = (texto, f, classe) => el('button', { type: 'button', class: classe, onclick: f }, texto);
/** Copia e confirma no próprio botão. */
function botaoCopiar(montar) {
  const b = botao('Copiar resumo', async () => {
    try { await navigator.clipboard.writeText(montar()); b.textContent = 'Copiado'; } catch { b.textContent = 'Não copiou'; }
    clearTimeout(b.volta); b.volta = setTimeout(() => { b.textContent = 'Copiar resumo'; }, 2000);
  }, 'texto');
  b.setAttribute('aria-live', 'polite');
  return b;
}
const copiarGeral = (r, quando, reparados) => botaoCopiar(() => R.texto(r, sessao.status.maquina, dataHora(quando), reparados));
const link = (href, texto) => el('a', { class: 'botao texto', href }, texto);

function inicio() {
  const s = sessao.status, g = sessao.geral, lidos = Object.values(sessao.resultados), n = P.abertos().length, verificado = lidos.length > 0 || P.total() > 0;
  const nao = lidos.filter(x => !R.semBateria(x.r) && !['ok', 'atencao', 'critico'].includes(x.r.estado)).map(x => R.nomeDe(x.r.componente).replace(/ \(.*/, '').toLowerCase());
  const onde = g ? `Verificação de ${s.maquina} às ${g.quando.toLocaleTimeString('pt-BR', { timeStyle: 'short' })}.` : lidos.length ? `${lidos.length} de ${sessao.componentes.length} componentes de ${s.maquina} verificados.` : `Computador ${s.maquina}`;
  const grande = (texto, desenho, f, classe) => el('button', { type: 'button', class: classe, onclick: f }, texto, icone(desenho));
  const ver = c => grande(g ? 'Verificar de novo' : 'Verificar tudo', 'lupa', verificarTudo, c), faz = () => grande('Fazer uma geral', 'geral', fazerGeral), testar = grande('Testar componentes', 'testar', () => ir('#/testar'));
  return el('section', { class: 'inicio' },
    el('div', null, el('h1', null, !verificado ? 'O que deseja fazer?' : n ? `${n} ${n === 1 ? 'problema encontrado' : 'problemas encontrados'}` : 'Nenhum problema pendente'), el('p', { class: 'fraco' }, onde, nao.length > 0 && ` Não foi possível verificar: ${nao.join(', ')}.`, g && [' ', el('a', { href: sessao.solucao ? '#/solucao' : '#/geral' }, 'Ver resultado completo')])),
    !s.administrador && aviso('Aberto sem permissão de administrador. Temperaturas e reparos não funcionam; feche e abra de novo aceitando o pedido do Windows.'),
    el('div', { class: 'principais' }, n ? [grande('Solucionador de problemas', 'ferramenta', () => ir('#/solucionador'), 'destaque'), ver()] : [ver('destaque'), faz()], testar),
    el('ul', { class: 'componentes' + (Object.keys(sessao.resultados).length ? '' : ' vazio'), 'aria-label': 'Componentes' }, sessao.componentes.map(c => {
      const x = sessao.resultados[c.id]?.r;
      return el('li', null, el('button', { type: 'button', 'data-componente': c.id, 'data-estado': x && (R.semBateria(x) ? 'ok' : x.estado) }, el('span', { class: 'nome' }, icone(c.id in { processador: 1, memoria: 1, armazenamento: 1, video: 1, 'placa-mae': 1, bateria: 1, windows: 1, logs: 1 } ? c.id : 'lupa'), c.nome),
        x ? [R.semBateria(x) ? el('span', { class: 'medidas' }, 'Este computador não tem bateria') : estado(x.estado), R.motivo(x) && el('span', { class: 'medidas motivo' }, R.motivo(x)), el('span', { class: 'medidas' }, R.medidas(x))] : el('span', { class: 'medidas' }, 'Não verificado')));
    })),
    el('nav', { class: 'ferramentas', 'aria-label': 'Ferramentas' }, link('#/sensores', 'Sensores ao vivo'), link('#/reparos', 'Todos os reparos'), link('#/relatorios', 'Relatórios')));
}
function escolhaDias() {
  // Mostra o período do resultado na tela, não o último pedido.
  const lido = sessao.resultados.logs?.r.destaques?.periodoDias ?? sessao.dias;
  const s = el('select', { onchange: () => { if (!T.ativa()) sessao.dias = +s.value; else s.value = lido; verificar('logs'); } }, [1, 7, 15, 30, 90].map(d => el('option', { value: d, selected: d === lido }, d === 1 ? 'Último dia' : `Últimos ${d} dias`)));
  return el('label', { class: 'campo' }, 'Período', s);
}
function componente(id) {
  const x = sessao.resultados[id];
  if (!R.nomes[id]) return tela('Componente desconhecido');
  const acoes = [id === 'logs' && escolhaDias(), id !== 'windows' && id !== 'logs' && !(x && R.semBateria(x.r)) && link('#/testar/' + id, 'Testar'), botao(x ? 'Verificar de novo' : 'Verificar', () => verificar(id), 'discreto')];
  return tela(R.nomeDe(id), acoes, x ? R.componente(x.r) : el('p', null, 'Ainda não verificado nesta sessão.'));
}
const semResultado = (t, texto) => tela(t, null, el('p', null, texto));
function geral() { return sessao.geral ? tela('Resultado da verificação', [copiarGeral(sessao.geral.r, sessao.geral.quando), botao('Verificar de novo', verificarTudo, 'discreto'), P.abertos().length > 0 && el('a', { class: 'botao destaque', href: '#/solucionador' }, 'Solucionador de problemas')], R.geral(sessao.geral.r)) : semResultado('Resultado da verificação', 'Nenhuma verificação completa nesta sessão. Os resultados anteriores estão em Relatórios.'); }
function solucao() {
  if (!sessao.solucao) return semResultado('Resultado da geral', 'Nenhuma geral feita nesta sessão. As anteriores estão em Relatórios.');
  const a = sessao.solucao.reparosAutomaticos || {};
  return tela(a.simulacao ? 'Resultado da simulação' : a.cancelado ? 'Geral cancelada no meio' : 'Resultado da geral', [copiarGeral(sessao.solucao.diagnostico, sessao.solucaoQuando, a), link('#/geral', 'Ver diagnóstico completo')], R.solucao(sessao.solucao));
}
function solucionador(chave) {
  if (P.total()) return tela('Solucionador de problemas', botao('Verificar de novo', verificarTudo, 'discreto'), P.tela(chave));
  const lido = Object.keys(sessao.resultados).length > 0;
  return tela('Solucionador de problemas', null, el('p', null, lido ? 'Nenhum problema na última verificação.' : 'Verifique o computador primeiro. Os problemas encontrados aparecem aqui, com as soluções de cada um.'), el('div', { class: 'acoes fim' }, botao(lido ? 'Verificar de novo' : 'Verificar tudo', verificarTudo)));
}
function reparo() {
  const x = sessao.reparo; if (!x) return semResultado('Resultado do reparo', 'Nenhum reparo feito nesta sessão. Os anteriores estão em Relatórios.');
  const ini = x.pedido?.ids?.some(ehInicio), volta = ini ? link('#/inicializacao', 'Voltar para a inicialização') : sessao.solucao ? link('#/solucao', 'Voltar para o resultado da geral') : link('#/reparos', 'Ver todos os reparos');
  return tela(x.r.simulacao ? 'Resultado da simulação' : x.r.cancelado ? 'Reparo cancelado no meio' : 'Resultado do reparo', volta, R.reparos(x.r, x.pedido));
}
async function testar(so) { return tela('Testar componentes', sessao.teste && link('#/teste', 'Ver último resultado'), await B.escolha(so, rodar, avisar)); }
function teste() {
  const x = sessao.teste; if (!x) return semResultado('Resultado do teste', 'Nenhum teste nesta sessão. Os anteriores estão em Relatórios.');
  return tela('Resultado do teste', [botaoCopiar(() => B.texto(x.r, sessao.status.maquina, dataHora(x.quando))), el('a', { class: 'botao discreto', href: '#/testar' }, 'Testar de novo')], B.resultado(x.r));
}
function inicializacao() {
  const l = sessao.resultados.windows?.r.dados?.inicializacao, ler = () => verificar('windows', '#/inicializacao');
  if (!l) return tela('Programas da inicialização', null, el('p', null, 'A lista vem da verificação do Windows, que só lê e leva menos de um minuto.'), el('div', { class: 'acoes fim' }, botao('Carregar a lista', ler)));
  const grupo = (titulo, itens, id, verbo, vazio) => {
    const f = el('form', null, el('h2', null, `${titulo} (${itens.length})`), itens.length ? [itens.map(i => el('label', { class: 'escolha' }, el('input', { type: 'checkbox', name: 'item', value: i.id }), el('span', { class: 'corpo' }, el('h3', null, i.nome), el('p', { class: 'comando' }, i.comando), el('p', { class: 'comando' }, i.origem === 'usuario' ? 'Só para o usuário logado' : 'Para todos os usuários')))), el('div', { class: 'acoes fim' }, el('button', { type: 'submit' }, verbo + ' marcados…'), botao('Marcar todos', () => { const cs = [...f.querySelectorAll('input')], tudo = cs.some(c => !c.checked); cs.forEach(c => { c.checked = tudo; }); contar(); }, 'texto'))] : el('p', { class: 'fraco' }, vazio));
    const contar = () => {
      const n = f.querySelectorAll('input:checked').length, [b, todos] = f.querySelectorAll('.acoes button'); if (!b) return;
      b.textContent = n ? `${verbo} ${n} ${n === 1 ? 'marcado' : 'marcados'}…` : verbo + ' marcados…'; todos.textContent = n === itens.length ? 'Desmarcar todos' : 'Marcar todos';
    };
    f.addEventListener('change', contar);
    f.addEventListener('submit', e => {
      e.preventDefault(); const ids = new FormData(f).getAll('item'); if (!ids.length) return avisar('Marque ao menos um programa.');
      confirmarReparos([id], { parametros: { itens: ids } }, el('p', null, 'Programas: ' + itens.filter(i => ids.includes(i.id)).map(i => i.nome).join(', ') + '.'));
    });
    return f;
  };
  return tela('Programas da inicialização', botao('Atualizar a lista', ler, 'discreto'), grupo('Abrem com o Windows', l.filter(i => i.ativo), 'inicializacao-desativar', 'Desativar', 'Nenhum programa abre com o Windows.'), grupo('Desativados', l.filter(i => !i.ativo), 'inicializacao-reativar', 'Reativar', 'Nenhum programa desativado.'));
}
function reparos() {
  const G = [['consulta', 'Consultas', 'Só leem ou abrem algo para você.'], ['automatico', 'Seguros', 'Rodam sozinhos em Fazer uma geral.'], ['confirmar', 'Com confirmação', 'Demoram, interrompem algo ou mudam uma configuração.'], ['avancado', 'Avançados', 'Mexem com drivers, rede ou disco. Exigem ponto de restauração.']];
  return tela('Todos os reparos', botao('Fazer uma geral', fazerGeral, 'discreto'), G.map(([n, t, d]) => [el('h2', null, t), el('p', { class: 'fraco' }, d), el('ul', { class: 'linhas' }, Object.values(R.catalogo).filter(r => r.nivel === n).map(r => el('li', null, el('div', null, el('h3', null, r.titulo), el('p', null, r.descricao), el('p', { class: 'fraco pequeno' }, `Impacto: ${r.impacto}. Duração: ${r.duracao}.`)), el('div', { class: 'acoes' }, ehInicio(r.id) ? el('a', { class: 'botao discreto', href: '#/inicializacao' }, 'Escolher programas') : el('button', { type: 'button', class: 'discreto', 'data-reparo': r.id, 'aria-label': 'Executar: ' + r.titulo }, 'Executar…')))))]));
}
const TIPO_REL = { geral: 'Verificação completa', testes: 'Teste de componentes', reparo: 'Reparo', 'reparo-simulado': 'Reparo simulado', solucao: 'Solução de problemas', 'solucao-simulada': 'Solução simulada', sensores: 'Gravação de sensores' };
async function relatorios() {
  const grupos = new Map();
  for (const f of await api('/relatorios')) { const [, base, ext] = f.nome.match(/^(.*)\.(\w+)$/), g = grupos.get(base) || { base, data: f.data, ext: {} }; g.ext[ext] = f; grupos.set(base, g); }
  const nome = b => { const t = b.startsWith('sensores-') ? 'sensores' : b.replace(/^\d{8}-\d{6}-/, ''); return TIPO_REL[t] || R.nomeDe(t); }, arq = f => '/api/relatorios/' + encodeURIComponent(f.nome);
  const linha = g => el('li', { 'data-tipo': nome(g.base) }, el('div', null, el('h3', null, nome(g.base)), el('p', { class: 'fraco' }, dataHora(g.data))), el('div', { class: 'acoes' },
    g.ext.html && el('a', { class: 'botao texto', href: arq(g.ext.html), target: '_blank', rel: 'noopener' }, 'Versão para imprimir'),
    g.ext.json && el('a', { class: 'botao discreto', href: '#/relatorio/' + encodeURIComponent(g.base) }, 'Abrir'),
    g.ext.csv && el('a', { class: 'botao discreto', href: arq(g.ext.csv), download: g.ext.csv.nome }, `Baixar CSV (${num(g.ext.csv.bytes / 1024, 0)}\u00a0KB)`)));
  const todos = [...grupos.values()], tipos = [...new Set(todos.map(g => nome(g.base)))].sort((a, b) => a.localeCompare(b, 'pt-BR')), lista = el('ul', { class: 'linhas' }), PAGINA = 30; let ate = PAGINA;
  const mais = botao('Mostrar mais', () => { ate += PAGINA; listar(); }, 'discreto');
  const s = el('select', { onchange: () => { sessao.tipoRelatorio = s.value; ate = PAGINA; listar(); } }, el('option', { value: '' }, `Todos (${todos.length})`), tipos.map(t => el('option', { value: t, selected: t === sessao.tipoRelatorio }, `${t} (${todos.filter(g => nome(g.base) === t).length})`)));
  const listar = () => { const v = todos.filter(g => !s.value || nome(g.base) === s.value); lista.replaceChildren(...v.slice(0, ate).map(linha)); mais.hidden = v.length <= ate; };
  listar();
  return tela('Relatórios', todos.length > 0 && el('label', { class: 'campo' }, 'Mostrar', s), el('p', { class: 'fraco' }, `Ficam em ${sessao.status.pastaLogs}. Têm número de série e trechos de log: trate como informação interna.`), todos.length ? [lista, el('div', { class: 'acoes fim' }, mais)] : el('p', null, 'Nenhum relatório ainda. Cada verificação, teste ou reparo salva um aqui.'));
}
async function relatorio(base) {
  const j = await api('/relatorios/' + encodeURIComponent(base + '.json')), t = TIPO_REL[j.tipo] || R.nomeDe(j.tipo);
  return tela(t, link('#/relatorios', 'Todos os relatórios'), R.relatorio(j));
}
function tarefa() {
  const f = T.atual.foto;
  if (T.ativa()) return B.rodando() ? B.andamento() : T.tela();
  if (!f || !T.atual.fim || f.estado === 'concluida') return semResultado('Tarefa', 'Nenhuma tarefa em andamento.');
  T.atual.vista = true;
  const p = T.atual.pedido, mexe = p?.caminho === '/testes' ? false : p?.corpo ? !p.corpo.simular : p?.caminho.includes('simular=false') || !p?.caminho && ['reparo', 'solucionador'].includes(f.tipo);
  return el('section', { class: 'tarefa' }, el('h1', null, f.estado === 'cancelada' ? 'Tarefa cancelada' : 'A tarefa parou com erro'), el('p', null, f.estado === 'cancelada' ? 'Parou antes de terminar, sem gerar resultado.' : f.erro),
    mexe && el('p', { class: 'fraco' }, 'Parte dos reparos pode já ter sido feita.'), el('div', { class: 'acoes fim' }, el('a', { class: 'botao discreto', href: '#/' }, 'Voltar ao início'), !mexe && p?.caminho && botao('Tentar de novo', () => rodar(p))));
}

const ROTAS = { '': inicio, solucionador, componente, geral, solucao, reparo, testar, teste, inicializacao, reparos, relatorios, relatorio, tarefa, sensores: () => tela('Sensores ao vivo', null, S.telaSensores(pintarFaixa)), historico: async () => tela('Evolução dos discos', null, await S.telaHistorico()) };
const decodificar = t => { try { return decodeURIComponent(t); } catch { return ''; } };
let versao = 0, peloTeclado = false;
addEventListener('pointerdown', () => { peloTeclado = false; }, true); addEventListener('keydown', () => { peloTeclado = true; }, true);
// Caminho percorrido: diz se a troca é avanço ou volta, e guarda a rolagem para devolver ao voltar.
const pilha = [];
const trocar = h => { history.replaceState(null, '', h); pilha.pop(); };
function andar() {
  const h = location.hash || '#/', topo = pilha.at(-1);
  if (topo?.h === h) return { sentido: 0, y: $('conteudo').scrollTop };
  if (topo) topo.y = $('conteudo').scrollTop;
  if (pilha.at(-2)?.h === h) { pilha.pop(); return { sentido: -1, y: pilha.at(-1).y || 0 }; }
  if (h === '#/') pilha.length = 0;
  pilha.push({ h }); if (pilha.length > 40) pilha.shift();
  return { sentido: h === '#/' ? -1 : 1, y: 0 };
}
/** Tela de onde se veio; sem caminho (janela recarregada), o início. Uma tarefa que já acabou não é tela para voltar. */
function anterior() {
  let i = pilha.length - 2;
  while (i >= 0 && pilha[i].h === '#/tarefa' && !T.ativa()) i--;
  return i < 0 ? '#/' : pilha[i].h;
}
/** Troca de tela curta, na direção do movimento. Sem animação quando veio do teclado. */
function animar(t, sentido) {
  if (!sentido || peloTeclado || !jaAbriu) return;
  const calmo = matchMedia('(prefers-reduced-motion:reduce)').matches;
  t.animate(calmo ? { opacity: [0, 1] } : { opacity: [0, 1], transform: [`translateX(${sentido * 14}px)`, 'none'] }, { duration: 190, easing: 'cubic-bezier(.23,1,.32,1)' });
}
async function desenhar(manterMensagem) {
  if (sessao.fora) return;
  const v = ++versao, [nome, arg] = location.hash.replace(/^#\/?/, '').split('/').map(decodificar), rota = Object.hasOwn(ROTAS, nome) ? nome : '';
  if (rota !== 'sensores') S.sair();
  if (rota !== 'tarefa' && T.atual.fim && T.atual.vista) T.atual.id = null;
  if (manterMensagem !== true) sessao.mensagem = null;
  if (sessao.pronto && location.hash === sessao.pronto.destino) sessao.pronto = null;
  let t;
  try { t = ROTAS[rota](arg); if (t instanceof Promise) { const espera = setTimeout(() => v === versao && $('conteudo').replaceChildren(el('p', { class: 'centro' }, 'Carregando…')), 250); try { t = await t; } finally { clearTimeout(espera); } } }
  catch (e) { if (sessao.fora) return; t = tela('Não foi possível abrir', null, aviso(e.message)); }
  if (v !== versao || sessao.fora) return;
  const { sentido, y } = andar();
  document.body.dataset.tela = rota || 'inicio';
  const c = $('conteudo'); if (!rota && !jaAbriu) t.classList.add('estreia');
  c.replaceChildren(t); c.scrollTop = y; animar(t, sentido);
  const h = t.querySelector('h1'); document.title = rota ? `${h.textContent} – Ravel-Cleanup` : 'Ravel-Cleanup';
  if (jaAbriu) { h.tabIndex = -1; h.style.outline = 'none'; h.focus({ preventScroll: true }); } jaAbriu = true;
  $('voltar').href = anterior(); $('inicio').hidden = anterior() === '#/';
  pintarFaixa();
}
let jaAbriu = false;
const destinoDe = t => t === 'diagnostico-geral' ? '#/geral' : t === 'solucionador' ? '#/solucao' : t === 'solucao' ? '#/solucionador' : t === 'reparo' ? '#/reparo' : t === 'testes' ? '#/teste' : t.startsWith('diagnostico-') ? '#/componente/' + t.slice(12) : '#/';
function pintarFaixa() {
  const naTarefa = location.hash === '#/tarefa' || naSolucao() && P.rodando(), f = T.atual.foto, l = [];
  if (sessao.mensagem) l.push(el('div', null, el('p', null, sessao.mensagem), T.ativa() && !naTarefa && botao('Acompanhar', () => ir('#/tarefa'), 'texto'), botao('Fechar', () => { sessao.mensagem = null; pintarFaixa(); }, 'texto')));
  if (T.ativa() && !naTarefa) l.push(T.faixa(() => ir('#/tarefa')));
  else if (!naTarefa && T.atual.id && T.atual.fim && f.estado !== 'concluida') l.push(el('div', null, el('p', null, `${T.atual.pedido?.nome || 'Tarefa'}: ${f.estado === 'cancelada' ? 'cancelada' : 'parou com erro'}`), botao('Ver', () => ir('#/tarefa'), 'texto'), botao('Fechar', () => { T.atual.id = null; pintarFaixa(); }, 'texto')));
  if (sessao.pronto) l.push(el('div', null, el('p', null, `${sessao.pronto.nome || 'Tarefa'}: terminou`), botao('Ver resultado', () => { const d = sessao.pronto.destino; sessao.pronto = null; ir(d); }, 'texto')));
  if (S.arquivoGravando() && location.hash !== '#/sensores') l.push(el('div', null, el('p', null, `Gravando sensores em ${S.arquivoGravando()}`), link('#/sensores', 'Abrir sensores')));
  $('faixa').replaceChildren(...l);
}

/* ---------- Ligações ---------- */
$('encerrar').addEventListener('click', encerrar);
$('voltar').addEventListener('click', e => {
  e.preventDefault();
  const h = anterior(); while (pilha.length > 1 && pilha.at(-2).h !== h) pilha.splice(-2, 1);
  ir(h);
});
$('conteudo').addEventListener('click', e => {
  const b = e.target.closest('button[data-componente],button[data-reparo],button[data-sem-ponto],button[data-com-backup]'); if (!b) return;
  const { componente: c, reparo: r, semPonto, comBackup } = b.dataset, antes = sessao.reparo?.pedido?.corpo;
  // Cada confirmação leva junto as que já foram dadas neste pedido; sem isso, uma trava desfaz a outra.
  const levar = mais => ({ ...antes?.parametros && { parametros: antes.parametros }, ...antes?.backupFeito && { backupFeito: true }, ...antes?.aceitarSemPontoRestauracao && { aceitarSemPontoRestauracao: true }, ...mais });
  if (c) { if (sessao.resultados[c]) ir('#/componente/' + c); else verificar(c); }
  else if (r) confirmarReparos([r]);
  else if (comBackup) confirmarReparos(comBackup.split(' '), levar({ backupFeito: true }));
  else confirmarReparos(semPonto.split(' '), levar({ aceitarSemPontoRestauracao: true }));
});
document.querySelector('.pular').addEventListener('click', e => { e.preventDefault(); $('painel').focus(); });
addEventListener('hashchange', () => desenhar());
// Esc volta ao início; uma tarefa em andamento continua e aparece na faixa.
addEventListener('keydown', e => { if (e.key === 'Escape' && !e.defaultPrevented && !$('dialogo').open && !e.target.closest?.('select,input') && !/^#?\/?$/.test(location.hash)) ir('#/'); });
quandoPerder(perder);

(async () => {
  try {
    const [s, cs, rs] = await Promise.all([api('/status'), api('/componentes'), api('/reparos')]);
    sessao.status = s; sessao.componentes = cs; for (const c of cs) R.nomes[c.id] = c.nome; for (const r of rs) R.catalogo[r.id] = r;
    if (s.gravandoSensores) S.continuarGravacao(s.gravandoSensores);
    await P.carregar();
    if (await T.retomar(s.tarefaId && { id: s.tarefaId, pedido: { nome: 'Tarefa em andamento', caminho: '', destino: destinoDe(s.tarefaTipo || '') } })) history.replaceState(null, '', P.rodando() ? '#/solucionador' : '#/tarefa');
    desenhar();
  } catch (e) { if (!sessao.fora) { sessao.fora = true; final('O Ravel-Cleanup não respondeu como esperado', e.message, el('button', { type: 'button', onclick: () => location.reload() }, 'Tentar de novo')); } }
})();
