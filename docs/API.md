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
| POST | `/api/testes` | corpo em "Testar componentes" |
| POST | `/api/solucionador?simular=true&dias=7` | "faz uma geral" |
| POST | `/api/reparos/executar` | corpo abaixo |
| POST | `/api/problemas/resolver` | solucionador de problemas; corpo abaixo |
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

## Testar componentes
`GET /api/testes` → `[{ id, nome, faz, rapidoSegundos, completoSegundos, disponivel, motivo }]`. Ids: `processador`, `memoria`, `armazenamento`, `video`, `placa-mae`, `bateria`.
```json
{ "componentes": ["processador", "memoria"], "completo": false }
```
Durante a tarefa, `itens` traz um por peça: `{ id, nome, estado, percentual, etapa, vivo: [{ nome, valor }], cena, quem }`. `estado`: `fila`, `rodando`, `pulado` ou o estado final. `cena` é `hd` ou `ssd` nos discos; `quem` é o disco ou a placa da vez.

Resultado: `{ estado, titulo, naoConfirmados, completo, cancelado, naoTestados, pontos, componentes, duracaoSegundos, relatorio }`.
- `pontos`: `{ chave, componente, tipo: "problema" | "gargalo", gravidade, titulo, detalhe, fazer, temSolucao }`. Com `temSolucao`, a chave abre no solucionador. `fazer` é `null` quando o app resolve.
- `componentes`: `{ id, estado, resumo, medidas, limitacoes, duracaoSegundos, dados }`. `medidas`: `{ nome, valor, referencia, ruim, barra, marca, grupo }`; `barra` e `marca` vão de 0 a 100 e `marca` é a linha do esperado.
- Cancelar depois da primeira peça termina com `estado: "concluida"` e `cancelado: true`.

| Peça | O que o teste faz |
|---|---|
| Processador | Contas de resposta conhecida em todos os núcleos; para 3 °C antes do limite |
| Memória | Endereços, inversões, valores aleatórios e cópia em blocos na memória livre; velocidade e canais |
| Discos | Amostra do disco inteiro, arquivo temporário gravado e relido, 4K aleatório. Não grava em disco com defeito ou cheio |
| Vídeo | Contas e memória da placa por Direct3D 11, em processo separado: se o driver travar, o app continua |
| Placa-mãe | 12, 5 e 3,3 V dentro de 5%, ventoinhas e dispositivos com erro, em repouso e com carga |
| Bateria | Capacidade, consumo sob carga e carga na tomada |

## Reparos
`GET /api/reparos` → `id, nivel, titulo, descricao, impacto, duracao, escolha, irreversivel`. Níveis: `consulta` (só lê ou abre algo), `automatico`, `confirmar`, `avancado`.
```json
{ "ids": ["sfc", "dns-limpar"], "confirmados": ["sfc"], "simular": false,
  "aceitarSemPontoRestauracao": false, "parametros": { "itens": ["usuario|Spotify"] } }
```
- Tudo que é `confirmar` ou `avancado` precisa estar em `confirmados`, senão `400`. Mostre `descricao` e `impacto` antes de o técnico confirmar.
- `avancado` exige ponto de restauração. Se falhar, o reparo não roda; só reenvie com `aceitarSemPontoRestauracao: true` se o técnico aceitar.
- Reparo com `escolha: true` precisa de `parametros.itens`. As opções vêm de `GET /api/escolhas/{id do reparo}` → `id, nome, detalhe`.
- `faltouBackup` no resultado: o disco está com defeito e o reparo não rodou. Reenvie com `backupFeito: true` só se o técnico confirmar o backup.
- Cancelar no meio pode terminar com `estado: "concluida"` e `cancelado: true` no resultado: parte dos reparos já rodou.
- Resposta: `{ simulacao, cancelado, pontoDeRestauracao, precisaReiniciar, reparos: [{ id, sucesso, mensagem, faltouPontoRestauracao, ... }], relatorio }`. O programa só reinicia o PC nos reparos `reiniciar` e `reiniciar-bios`: avise quando `precisaReiniciar`.

## Solucionador de problemas
`GET /api/problemas` lista os problemas da última leitura de cada componente:
`chave, componente, gravidade, titulo, detalhe, quem, tecnico, acoes, tentar, automatico, discoEmRisco, saudeIncerta, estado, mensagem`.
- `quem`: `app` (resolve), `tecnico` (falta conserto físico, descrito em `tecnico`) ou `info`.
- As primeiras `tentar` ações rodam em sequência; as outras só com escolha. `automatico` pode entrar em "Resolver os automáticos".
- `estado`: `aberto`, `resolvido` (lido de novo e sumiu), `feito` (só dá para confirmar depois) ou `falhou`.
- `discoEmRisco`: letra do disco com defeito, ou do disco cuja saúde não pôde ser lida (`saudeIncerta: true`). Ação com `exigeBackup` só roda com `backupFeito: true`.

`POST /api/problemas/resolver`:
```json
{ "itens": [{ "chave": "espaco-baixo", "acao": null }], "simular": true, "backupFeito": false, "aceitarSemPontoRestauracao": false, "parametros": { "itens": [] } }
```
Sem `acao` (ou com a primeira), tenta a sequência. Vários itens de uma vez só valem para os `automatico`. A tarefa manda em `itens` o andamento de cada problema: `chave, titulo, estado, etapa, percentual, mensagem, passos: [{ texto, estado, mensagem }]`. O resultado traz o mesmo em `problemas`.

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
