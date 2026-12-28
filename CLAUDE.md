# Ravel-Cleanup: instruções para o frontend

Backend e frontend estão prontos (0.5.2). O frontend fica em `src/RavelCleanup/wwwroot/` (HTML/CSS/JS estático, tudo local, sem CDN). Leia `docs/API.md` antes.

Pedido do usuário:
- Botões por componente (processador, memória, SSD...) que resumem o estado: temperatura, uso e se está funcionando como deveria.
- Botão que "faz uma geral" (`/api/solucionador`), mostrando as sugestões para confirmar.
- Solucionador de problemas em dois painéis (modelo B, escolhido em 28/12/2026): `js/solucionador.js`, `Nucleo/Solucionador.cs`, `Reparos/solucoes.json`.
- Testar componentes: escolha, uma cena animada por peça e resultado direto (`js/testes.js`, `js/cenas.js`, `Nucleo/Bancada.cs`, `Coleta/Teste*.cs`). As cenas seguem a etapa e os números reais do teste.
- Botões principais do início sem texto embaixo. Ícone de atenção: a linha de pulso do logo que vira o triângulo.
- Animação de carregamento em toda tarefa, ligada ao progresso real do SSE.
- Consulta aos logs do PC e aos relatórios salvos.

Regras:
- `desconhecido` nunca aparece como saudável. `null` é "não disponível".
- Reparo que não é `automatico` só roda depois de o técnico ver descrição e impacto e confirmar.
- Não rode reparos reais na máquina de desenvolvimento: use `simular: true`.
- Disco com defeito: reparo de disco só depois de o técnico confirmar o backup. Nada reinicia, fecha programa ou apaga de vez sem clique. Antivírus da empresa e regras da rede não são contornados.
- Problema só vira "Resolvido" depois de o app ler de novo e não achar; evento de log vira "Feito".
- Achado novo precisa de uma linha em `solucoes.json`; `testes/motor` acusa se faltar.
- Teste nunca grava em disco com defeito, só apaga o arquivo que ele criou e para o processador perto do limite de temperatura.
- Interface em português do Brasil.

Ver as mudanças:
- Enviar ao SSD: `enviar_ssd.ps1`. Nunca copie a pasta inteira: o usuário quer o SSD só com o necessário e o programa em primeiro.
- `publicar.ps1` recompila para `app/`. Para mexer só em HTML/CSS/JS, copie `src/RavelCleanup/wwwroot/` para `app/x64/wwwroot/` e recarregue a janela.
- Abra por `Ravel-Cleanup.exe`: a página depende da sessão criada pelo backend e não funciona como arquivo solto.
- Testes: `testar_api.py`, `testar_limites.py` e `testar_interface.py` em `testes/` (ver README.md). `testes/previa.py` mostra as telas com dados fictícios.

Situação em 28/12/2026 (0.5.2):
- A interface cobre tudo que a API oferece. Visual: degradê verde no estilo do GR BKP, pedido pelo usuário; não trocar.
- Mudou uma tela: rode `docs/manual/tirar_prints.py` e `gerar_manual.py`.
- Logo escolhido pelo usuário: `icone/variacoes/6-pulso-bloco.svg` (RAVEL + pulso + CLEANUP em lima).
- Dos reparos, só `dns-limpar` foi executado de verdade; os outros, inclusive os do solucionador, só em simulação.
- Bateria e placa de vídeo dedicada nunca foram testadas de verdade: a máquina de desenvolvimento não tem.
- Não testado: AMD, notebook, Windows 10, Windows de 32 bits real e o antivírus da empresa.
