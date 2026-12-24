# API do Ravel-Cleanup

Backend local em `http://127.0.0.1:<porta aleatória>`. O frontend é estático e fica em `src/RavelCleanup/wwwroot/` (HTML, CSS e JS separados). Use sempre caminhos relativos (`/api/...`).

## Sessão
Ao abrir, o programa abre uma janela do Edge (ou o navegador padrão) em `/entrar?convite=...` (uso único), que grava um cookie. O frontend não precisa fazer nada. `401` = sessão perdida: peça para abrir o Ravel-Cleanup de novo. Recursos externos (CDN, fontes) não devem ser usados: a máquina pode estar sem internet. A política de conteúdo (CSP) enviada pelo backend também bloqueia `<script>` embutido e `onclick=` no HTML: todo JavaScript fica em arquivo.

Enums vêm em camelCase. `estado` e `gravidade`: `ok`, `atencao`, `critico`, `desconhecido`.
**`desconhecido` não é "ok"**: mostre como "não verificado", com o texto de `limitacoes`.
Achado com gravidade `ok` é só informação.

## Tarefas (diagnósticos, testes e reparos)
Toda ação demorada responde `202 {"tarefaId"}`. Só roda uma por vez; com outra em andamento, `409`.

| Método | Caminho | Observação |
|---|---|---|
| POST | `/api/diagnosticos/{id}?dias=7` | `processador`, `memoria`, `armazenamento`, `video`, `placa-mae`, `bateria`, `windows`, `logs` ou `geral`. `dias` (1 a 90) vale para logs |
| POST | `/api/testes/processador?segundos=25` | 10 a 60 s; para sozinho perto do limite de temperatura |
| POST | `/api/testes/memoria` | poucos segundos, até 60 s |
| POST | `/api/solucionador?simular=true&dias=7` | "faz uma geral" |
| POST | `/api/reparos/executar` | corpo abaixo |
| GET | `/api/tarefas/{id}` | foto atual |
| POST | `/api/tarefas/{id}/cancelar` | |
| GET | `/api/tarefas/{id}/eventos` | SSE para a animação |

### Animação de carregamento
```js
const es = new EventSource(`/api/tarefas/${id}/eventos`);
es.addEventListener('progresso', e => { const t = JSON.parse(e.data); /* t.percentual, t.etapa, t.decorridoSegundos */ });
es.addEventListener('fim', e => { const t = JSON.parse(e.data); es.close(); /* t.estado, t.resultado, t.erro */ });
```
Chega um evento ao menos a cada segundo, e o percentual nunca recua. SFC e DISM mandam o percentual real; em outros reparos longos (CHKDSK) ele pode parar: mostre também `decorridoSegundos` e `ultimasLinhas`. `estado` da tarefa: `executando`, `concluida`, `erro`, `cancelada`.

### Resultado de um componente
`resultado = { resultado: {...}, relatorio: "nome-sem-extensão" }`
```json
{ "componente": "processador", "estado": "ok", "resumo": "Funcionando normalmente: 60 °C e 12% de uso.",
  "destaques": { "temperaturaC": 60, "usoPct": 12 },
  "achados": [{ "id": "", "componente": "", "gravidade": "atencao", "titulo": "", "detalhe": "", "recomendacao": "", "reparoId": null }],
  "limitacoes": [], "dados": {}, "duracaoSegundos": 4.7 }
```
`destaques` serve para cartões; `dados` é a visão completa. Valores podem ser `null`: mostre "não disponível", nunca 0.

`geral`: `{ estado, resumo, achados, componentes: [resultados], duracaoSegundos, relatorio }`.
`solucionador`: `{ diagnostico, reparosAutomaticos, sugestoesParaConfirmar, exigemAcaoManual }`.

## Reparos
`GET /api/reparos` → `id, nivel, titulo, descricao, impacto, duracao`. Níveis: `automatico`, `confirmar`, `avancado`.
```json
{ "ids": ["sfc", "dns-limpar"], "confirmados": ["sfc"], "simular": false,
  "aceitarSemPontoRestauracao": false, "parametros": { "itens": ["usuario|Spotify"] } }
```
- Tudo que não é `automatico` precisa estar em `confirmados`, senão `400`. Mostre `descricao` e `impacto` antes de o técnico confirmar.
- `avancado` exige ponto de restauração. Se falhar, o reparo não roda; só reenvie com `aceitarSemPontoRestauracao: true` se o técnico aceitar.
- `parametros.itens` só vale para `inicializacao-desativar` e `inicializacao-reativar`; os ids vêm de `dados.inicializacao` do diagnóstico `windows`. O reparo `inicializacao-desativar` sugerido pelo solucionador precisa dessa escolha.
- Cancelar no meio pode terminar com `estado: "concluida"` e `cancelado: true` no resultado: parte dos reparos já rodou.
- Resposta: `{ simulacao, cancelado, pontoDeRestauracao, precisaReiniciar, reparos: [{ id, sucesso, mensagem, faltouPontoRestauracao, ... }], relatorio }`. O programa nunca reinicia o PC sozinho: avise quando `precisaReiniciar`.

## Demais
| Método | Caminho | |
|---|---|---|
| GET | `/api/status` | máquina, administrador, driver, ocupado, `tarefaId` e `tarefaTipo` em andamento |
| GET | `/api/componentes` | id, nome, limite de tempo |
| GET | `/api/sensores` | todos os sensores, com mín/máx/média |
| GET | `/api/sensores/eventos?intervaloMs=1000` | SSE `sensores` (500 a 10000 ms) |
| POST | `/api/sensores/gravacao/iniciar` e `/parar` | CSV na pasta de logs; grava uma vez por segundo até parar, mesmo sem tela aberta |
| GET | `/api/historico/discos` | evolução por número de série |
| GET | `/api/relatorios`, `/api/relatorios/{arquivo}` | json, html, csv |
| POST | `/api/app/encerrar` | fecha e remove o driver; `409` se houver tarefa em andamento |
