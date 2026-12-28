// Peças comuns: criação de elementos, formatação, estados e chamadas à API.
// Tudo que vem da API entra como texto (createTextNode): nomes de programas e logs não são confiáveis.

export const $ = id => document.getElementById(id);

export function el(tag, props, ...filhos) {
  const n = document.createElement(tag);
  for (const [k, v] of Object.entries(props || {})) {
    if (v == null || v === false) continue;
    if (k.startsWith('on')) n.addEventListener(k.slice(2), v);
    else if (k === 'class') n.className = v;
    else n.setAttribute(k, v === true ? '' : v);
  }
  n.append(...filhos.flat(Infinity).filter(f => f != null && f !== false));
  return n;
}
export function svg(tag, props, ...filhos) {
  const n = document.createElementNS('http://www.w3.org/2000/svg', tag);
  for (const [k, v] of Object.entries(props || {})) n.setAttribute(k, v);
  n.append(...filhos);
  return n;
}

const DESENHOS = {
  processador: ['M7 7h10v10H7z', 'M10 3v4M14 3v4M10 17v4M14 17v4M3 10h4M3 14h4M17 10h4M17 14h4'],
  memoria: ['M3 7h18v9H3z', 'M7 10v3M12 10v3M17 10v3M6 16v3M10 16v3M14 16v3M18 16v3'],
  armazenamento: ['M4 5h16v14H4z', 'M4 14h16M8 16.500h.01M12 16.500h4'],
  video: ['M3 5h18v11H3z', 'M9 20h6M12 16v4'],
  'placa-mae': ['M4 4h16v16H4z', 'M8 8h5v5H8zM16 8v5M8 16h8'],
  bateria: ['M3 8h15v8H3z', 'M21 11v2M6 11v2M9.500 11v2'],
  windows: ['M4 5l7-1v7H4zM13 3.700l7-1V11h-7zM4 13h7v7l-7-1zM13 13h7v8.300l-7-1z'],
  logs: ['M6 3h9l4 4v14H6z', 'M9 11h7M9 14.500h7M9 18h4'],
  geral: ['M20.500 3.500l-8.300 8.300', 'M8.800 9.700l5.500 5.500c-1.800 3.300-5.300 5.300-10.800 5.300.2-5.500 2-9 5.300-10.800z', 'M7.500 20c.9-1 1.500-2 1.900-3.300M4 16.500c1-.9 2-1.500 3.300-1.900'],
  lupa: ['M10.500 4a6.500 6.500 0 1 0 0 13 6.500 6.500 0 0 0 0-13z', 'M15.500 15.500L20 20'],
  testar: ['M4.500 17.500a9 9 0 1 1 15 0', 'M12 13l4-5', 'M12 13h.01', 'M8 20.500h8'],
  voltar: ['M15 5l-7 7 7 7'],
  ferramenta: ['M14.500 6.500a4 4 0 0 1 5-3.800l-2.500 2.500 1.800 1.800 2.500-2.500a4 4 0 0 1-5.300 4.900L7 18.500A2.100 2.100 0 0 1 4 15.500l9.100-9z'],
};
export function icone(nome) {
  return svg('svg', { class: 'i', viewBox: '0 0 24 24', 'aria-hidden': 'true' }, ...DESENHOS[nome].map(d => svg('path', { d })));
}

export const ESTADOS = { ok: 'Funcionando bem', atencao: 'Atenção', critico: 'Problema crítico', desconhecido: 'Não foi possível verificar' };
export function iconeEstado(e) {
  const s = svg('svg', { class: 'i', viewBox: '0 0 24 24', 'aria-hidden': 'true' });
  if (e === 'ok') s.append(svg('circle', { cx: 12, cy: 12, r: 9 }), svg('path', { d: 'M8 12.300l2.800 2.800L16 9.500' }));
  // A linha de pulso do logo, que sobe e vira o triângulo de aviso.
  else if (e === 'atencao') s.append(svg('path', { class: 'f', d: 'M1.500 19.800h3.300L11.100 4.600a1 1 0 0 1 1.800 0l6.300 15.200h3.300' }), svg('path', { class: 'm', d: 'M12 11.200v3.300M12 18.400v.01' }));
  else if (e === 'critico') s.append(svg('path', { class: 'f', d: 'M8 3h8l5 5v8l-5 5H8l-5-5V8z' }), svg('path', { class: 'm', d: 'M9 9l6 6M15 9l-6 6' }));
  else s.append(svg('circle', { cx: 12, cy: 12, r: 9 }), svg('path', { d: 'M9.700 9.700a2.300 2.300 0 1 1 3.300 2.100c-.7.35-1 .8-1 1.500M12 16.300v.01' }));
  return s;
}
/** Estado com ícone e texto. Valor fora da lista conta como desconhecido, nunca como saudável. */
export function estado(e, texto) {
  const c = ESTADOS[e] ? e : 'desconhecido';
  return el('span', { class: 'estado ' + c }, iconeEstado(c), el('span', null, texto ?? ESTADOS[c]));
}
export const aviso = (texto, neutro, ...mais) => el('div', { class: 'aviso' + (neutro ? ' neutro' : '') }, iconeEstado(neutro ? 'desconhecido' : 'atencao'), el('div', null, el('p', null, texto), mais));

/* ---------- Formatação ---------- */
const NOMES = {
  usoPct: 'Uso', temperaturaC: 'Temperatura', temperaturaMaximaC: 'Limite de temperatura', clockMhz: 'Clock', consumoW: 'Consumo', nome: 'Nome', totalGB: 'Memória total', livreGB: 'Livre', livrePct: 'Livre (%)', modulos: 'Módulos', tipo: 'Tipo', velocidadeMTs: 'Velocidade',
  discos: 'Discos', temperaturaMaisAltaC: 'Disco mais quente', menorVidaRestantePct: 'Menor vida restante', modelo: 'Modelo', bios: 'BIOS', serie: 'Número de série', presente: 'Bateria presente', cargaPct: 'Carga', saudePct: 'Capacidade original', ciclos: 'Ciclos',
  programasNaInicializacao: 'Iniciam com o Windows', versao: 'Versão', ligadoHaDias: 'Ligado há', reinicioPendente: 'Reinício pendente', planoEnergia: 'Plano de energia', periodoDias: 'Período', telasAzuis: 'Telas azuis', desligamentosInesperados: 'Desligamentos inesperados', errosDeHardware: 'Erros de hardware', ocorrenciasRelevantes: 'Ocorrências relevantes',
  pontosUmNucleo: 'Pontos, um núcleo', pontosTodosNucleos: 'Pontos, todos os núcleos', ganhoMultinucleo: 'Ganho com todos os núcleos', temperaturaInicialC: 'Temperatura inicial', errosDeCalculo: 'Erros de cálculo', quedaDeDesempenhoPct: 'Queda de desempenho', interrompidoPorTemperatura: 'Parou por temperatura', testadoMB: 'Memória testada', passadas: 'Passadas', erros: 'Erros', segundos: 'Tempo de teste',
  cpuid: 'Identificação do processador', microcodigo: 'Microcódigo', windows: 'Informado pelo Windows', processosMaisPesados: 'Programas mais pesados', sensores: 'Sensores', slots: 'Slots', uso: 'Uso', arquivoDePaginacao: 'Arquivo de paginação', volumes: 'Volumes', sistema: 'Sistema', placa: 'Placa', placas: 'Placas de vídeo', dispositivosPci: 'Dispositivos PCI', dispositivosUsb: 'Dispositivos USB', bateria: 'Bateria',
  dispositivosComErro: 'Dispositivos com erro', servicosEssenciaisParados: 'Serviços essenciais parados', inicializacao: 'Programas na inicialização', antivirus: 'Antivírus', atualizacoes: 'Atualizações instaladas', outrosErros: 'Outros erros registrados', minidumps: 'Despejos de tela azul', eventos: 'Eventos relevantes', amostras: 'Medições durante o teste',
  numero: 'Número', saude: 'Saúde', motivoSaude: 'Motivo da saúde', familia: 'Família', instrucoes: 'Instruções', cachesPorNucleo: 'Caches por núcleo', maquinaVirtualOuHypervisor: 'Máquina virtual ou hypervisor', especificacao: 'Especificação', nucleos: 'Núcleos', virtualizacaoNaBios: 'Virtualização na BIOS', instancias: 'Instâncias', sujo: 'Marcado com erros', memoriaMB: 'Memória', cpuPct: 'Processador', codigo: 'Código', codigoErro: 'Código de erro', ultimo: 'Último', primeiro: 'Primeiro', gravidade: 'Gravidade', titulo: 'Título', recomendacao: 'Recomendação', reparoId: 'Reparo', resolucao: 'Resolução', memoria: 'Memória', nivel: 'Nível', media: 'Média', max: 'Máximo', min: 'Mínimo', tensaoV: 'Tensão', atributos: 'Atributos S.M.A.R.T.', bruto: 'Valor bruto', brutoHex: 'Valor bruto (hex)', limite: 'Limite', periodo: 'Período', removivel: 'Removível', discoDoApp: 'Disco do Ravel-Cleanup', lidoGB: 'Lido', gravadoGB: 'Gravado', gravadoNandGB: 'Gravado na NAND', setoresIncorrigiveis: 'Setores incorrigíveis', errosDeMidia: 'Erros de mídia', errosCrcCabo: 'Erros de cabo (CRC)', rotacaoRpm: 'Rotação', temperaturaAvisoC: 'Aviso de temperatura', temperaturaCriticaC: 'Temperatura crítica', kb: 'Tamanho (KB)', mb: 'Tamanho (MB)', dataDriver: 'Data do driver', sku: 'SKU', uuid: 'UUID', smbios: 'SMBIOS', id: 'Identificador', ecc: 'ECC', nvme: 'NVMe', ssd: 'SSD', usb: 'USB', usoMB: 'Uso', picoMB: 'Pico',
};
const UNIDADES = [[/Pct$/, '%'], [/GB$/, 'GB'], [/MB$/, 'MB'], [/KB$/, 'KB'], [/MTs$/, 'MT/s'], [/Mhz$/, 'MHz'], [/MWh$/, 'mWh'], [/Rpm$/, 'RPM'], [/[a-z]C$/, '°C'], [/[a-z]W$/, 'W'], [/[a-z]V$/, 'V'], [/Dias$/, 'dias'], [/^segundos$|^segundo$|Segundos$/, 's']];
export function rotulo(k) {
  if (NOMES[k]) return NOMES[k];
  return k.replace(/(Pct|GB|MB|KB|MTs|Mhz|MWh|Rpm)$/, '').replace(/([a-z])[CWV]$/, '$1').replace(/([a-z0-9])([A-Z])/g, '$1 $2').toLowerCase().replace(/^./, c => c.toUpperCase());
}
export const num = (v, casas = 1) => v.toLocaleString('pt-BR', { maximumFractionDigits: casas });
export const dataHora = v => new Date(v).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' });
export const NULO = 'não disponível';
/** O backend pode serializar NaN e Infinity como texto; para a tela, é valor que não existe. */
export const vazio = v => v == null || v === '' || v === 'NaN' || v === 'Infinity' || v === '-Infinity';
export function valor(v, chave = '') {
  if (vazio(v)) return NULO;
  if (v === true) return 'sim';
  if (v === false) return 'não';
  if (typeof v === 'number') {
    if (/^codigo/.test(chave)) return String(v);
    const u = UNIDADES.find(([r]) => r.test(chave))?.[1];
    if (u === 'dias' && v >= 0 && v < 1) return v < 1 / 24 ? 'menos de 1 hora' : `${num(v * 24, 0)}\u00a0h`;
    if (u === 'dias') return `${num(v)} ${v === 1 ? 'dia' : 'dias'}`;
    return num(v, u === 'V' ? 2 : 1) + (u ? (u === '%' ? '%' : '\u00a0' + u) : '');
  }
  const s = String(v);
  if (/^\d{4}-\d\d-\d\dT/.test(s)) return dataHora(s);
  if (/^\d{4}-\d\d-\d\d$/.test(s)) return s.split('-').reverse().join('/');
  return s;
}
export function tempo(s) {
  s = Math.round(s);
  return s < 60 ? `${s} s` : s < 3600 ? `${Math.floor(s / 60)} min ${String(s % 60).padStart(2, '0')} s` : `${Math.floor(s / 3600)} h ${String(Math.floor(s % 3600 / 60)).padStart(2, '0')} min`;
}

/* ---------- API ---------- */
export class ErroApi extends Error {
  constructor(mensagem, codigo) { super(mensagem); this.codigo = codigo; }
}
let aoPerder = () => {};
export const quandoPerder = f => { aoPerder = f; };
export async function api(caminho, metodo = 'GET', corpo) {
  let r;
  try {
    r = await fetch('/api' + caminho, { method: metodo, headers: corpo ? { 'Content-Type': 'application/json' } : {}, body: corpo ? JSON.stringify(corpo) : undefined });
  } catch {
    aoPerder('conexao');
    throw new ErroApi('Sem resposta do Ravel-Cleanup.', 0);
  }
  const d = await r.json().catch(() => null);
  if (r.status === 401) aoPerder('sessao');
  if (!r.ok) throw new ErroApi(d?.erro || `O Ravel-Cleanup respondeu com o código ${r.status}.`, r.status);
  return d;
}

/* ---------- Confirmação ---------- */
/** Abre a caixa de confirmação. botoes: [{texto, classe, valor}]. Resolve com o valor, ou null se fechar. */
export function perguntar(titulo, miolo, botoes) {
  const d = $('dialogo'), antes = document.activeElement;
  return new Promise(ok => {
    let resposta = null;
    d.replaceChildren(el('h2', { id: 'dialogo-titulo' }, titulo), el('div', { class: 'miolo' }, miolo),
      el('div', { class: 'acoes' }, botoes.map(b => el('button', { type: 'button', class: b.classe, autofocus: b.foco, onclick: () => { resposta = b.valor ?? null; d.close(); } }, b.texto))));
    d.addEventListener('close', () => { antes?.focus?.(); ok(resposta); }, { once: true });
    // Clique fora fecha, mas só se começou fora: arrastar para selecionar texto e o segundo clique de um clique duplo não contam.
    const aberta = Date.now(), fora = e => { const r = d.getBoundingClientRect(); return e.target === d && (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom); };
    let comecouFora = false; d.onpointerdown = e => { comecouFora = fora(e) && Date.now() - aberta > 400; }; d.onclick = e => { if (comecouFora && fora(e)) d.close(); comecouFora = false; };
    d.showModal();
  });
}
