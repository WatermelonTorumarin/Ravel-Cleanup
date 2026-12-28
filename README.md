# Ravel-Cleanup

Versão 0.5.2. Diagnóstico portátil para o TI: reúne funções do CPU-Z, Core Temp e CrystalDiskInfo, lê os logs do Windows e aplica reparos.

## Usar
Passo a passo com prints: `Ravel-Manual.pdf`.

1. No SSD externo ficam só `Ravel-Cleanup.exe`, `Ravel-Manual.pdf` e as pastas ocultas `app`, `licencas` e `logs`. O projeto fica apenas na Área de Trabalho.
2. Abra `Ravel-Cleanup.exe` na raiz da pasta e aceite o pedido de administrador. O app abre em janela própria do Edge.
3. Ao terminar, use "Encerrar" no app ou feche a janela preta (fechar só a janela do app não encerra o programa). O driver temporário sai em seguida; espere alguns segundos antes de ejetar o SSD.

Relatórios ficam em `logs\<NOME-DO-PC>\`. Eles têm número de série e trechos de log: trate como informação interna.

## Desenvolver
- Trabalhe na cópia da Área de Trabalho e, depois de publicar, atualize a do SSD (com o app fechado):
  `powershell -ExecutionPolicy Bypass -File enviar_ssd.ps1` (manda só o programa, o manual e as licenças; mantém os relatórios). No SSD, `app`, `licencas` e `logs` ficam ocultas para o programa aparecer em primeiro. O ícone da pasta vem de `pasta.ico` e `desktop.ini`, também ocultos, com caminho relativo para valer em qualquer letra de unidade.
- Backend: C#/.NET 10 em `src\RavelCleanup`. API em `docs\API.md`. Análise em `docs\ANALISE.md`.
- Solução de cada problema: `src\RavelCleanup\Reparos\solucoes.json` (80 linhas). `caso` é a chave do achado (`*` vale qualquer trecho), `tentar` roda sozinho na ordem e `opcoes` só com escolha do técnico.
- SDK nesta máquina: `%USERPROFILE%\.dotnet-sdk\dotnet.exe` (não está no PATH).
- Ícone: `icone\gerar_icone.py`. Logo e variações: `icone\variacoes\` (em uso: `6-pulso-bloco.svg`). Executável da raiz: `lancador\Lancador.cs`.
- Publicar: `powershell -ExecutionPolicy Bypass -File publicar.ps1`
- Testar (só leitura e simulação; precisa de terminal como administrador): `python testes\testar_api.py app\x64\Ravel-Cleanup.exe`
- Testar a sequência do solucionador com reparos de mentira: `%USERPROFILE%\.dotnet-sdk\dotnet.exe run --project testes\motor`
- Testar entradas erradas e situações de borda: `python testes\testar_limites.py app\x64\Ravel-Cleanup.exe`
- Testar a interface no Edge (Playwright): `python testes\testar_interface.py --exe app\x64\Ravel-Cleanup.exe --parte 1` e `--parte 2`; com `--previa` usa dados fictícios (também aceita `--parte`). Reparos reais são bloqueados.
- Ver as telas com defeitos fictícios, sem o backend: `python testes\previa.py` e abrir `http://127.0.0.1:18990/?previa=ruim`
- Manual: se uma tela mudou, rodar `python docs\manual\tirar_prints.py`; editar `docs\manual\manual.html` e rodar `python docs\manual\gerar_manual.py`.
- Linha de comando: `Ravel-Cleanup.exe --cli geral|<componente>|sensores|testar <componentes> [--completo]|solucionador|reparo <ids>`. Reparos são simulados, a menos que haja `--executar`.

## Driver
A temperatura exige o PawnIO (assinado, código aberto). Se a máquina não o tiver, o Ravel-Cleanup instala, e um segundo processo remove depois que o programa fecha. Se o PC for desligado no meio, a remoção acontece no próximo uso do Ravel-Cleanup nele. Windows de 32 bits não tem esse driver: lá não há temperatura de CPU.
