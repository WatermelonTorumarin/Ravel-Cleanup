"""Servidor de prévia: serve wwwroot e imita a API do Ravel-Cleanup, para mexer no visual sem administrador e sem tocar no PC.

Uso:  python testes/previa.py [porta]      (padrão 18990; abra http://127.0.0.1:18990)
Todos os dados são fictícios. Nada é executado nesta máquina.

Situações especiais, na URL da página (valem até o servidor fechar ou outra URL trocar):
  /?previa=ruim      disco falhando, memória alta, discos com campos nulos (padrão)
  /?previa=saudavel  quase tudo bem
  /?previa=nulos     nenhum sensor lido: tudo null e "desconhecido"
  /?previa=erro      toda tarefa termina com estado "erro"
  /?previa=sessao    toda chamada da API responde 401
  /?previa=ocupado   toda tarefa nova responde 409
  /?previa=queda     a conexão do SSE cai no meio e a tarefa some
"""
import copy, fnmatch, json, math, random, re, sys, threading, time, unicodedata, uuid
from datetime import datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, unquote, urlparse

RAIZ = Path(__file__).resolve().parent.parent / "src" / "RavelCleanup" / "wwwroot"
FUSO = timezone(timedelta(hours=-3))
CSP = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'"
TIPOS = {".html": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8", ".js": "text/javascript; charset=utf-8", ".svg": "image/svg+xml", ".png": "image/png", ".ico": "image/x-icon"}
MAQUINA = "TI-EXEMPLO"
modo = "ruim"
trava = threading.Lock()
tarefas, encerrado, gravacao = {}, False, None


def agora(dias=0, h=0): return (datetime.now(FUSO) - timedelta(days=dias, hours=h)).isoformat()


COMPONENTES = [("processador", "Processador", 60), ("memoria", "Memória", 60), ("armazenamento", "Discos (SSD/HD)", 75), ("video", "Vídeo", 60), ("placa-mae", "Placa-mãe", 60), ("bateria", "Bateria", 30), ("windows", "Windows", 80), ("logs", "Logs do Windows", 90)]

REPAROS = [dict(zip(("id", "nivel", "titulo", "descricao", "impacto", "duracao", "escolha", "irreversivel"), r)) for r in [
    ("limpar-temporarios", "automatico", "Limpar arquivos temporários", "Apaga temporários com mais de 3 dias, relatórios de erro antigos e cache de otimização de entrega. Não toca em Lixeira, Downloads ou documentos.", "Nenhum", "até 2 min", False, False),
    ("servicos-essenciais", "automatico", "Iniciar serviços essenciais parados", "Inicia serviços do Windows que deveriam estar rodando.", "Nenhum", "até 30 s", False, False),
    ("dns-limpar", "automatico", "Limpar cache de DNS", "Resolve sites que não abrem por endereço antigo.", "Nenhum", "segundos", False, False),
    ("trim", "automatico", "Otimizar SSD (TRIM)", "Envia TRIM ao disco do Windows, se for SSD.", "Nenhum", "até 2 min", False, False),
    ("horario", "automatico", "Sincronizar o relógio", "Relógio errado causa falhas de login e de certificado.", "Nenhum", "segundos", False, False),
    ("sfc", "confirmar", "Reparar arquivos do sistema (SFC)", "Verifica e restaura arquivos protegidos do Windows.", "Lentidão durante a execução", "5 a 20 min", False, False),
    ("dism", "confirmar", "Reparar a imagem do Windows (DISM)", "Corrige a base usada pelo SFC. Pode baixar arquivos da Microsoft.", "Usa internet; lentidão", "5 a 30 min", False, False),
    ("componentes-limpar", "confirmar", "Remover componentes antigos do Windows", "Libera espaço de atualizações substituídas.", "Lentidão durante a execução", "5 a 20 min", False, False),
    ("windows-update-redefinir", "confirmar", "Redefinir o Windows Update", "Para os serviços, renomeia as pastas de cache e reinicia. O histórico exibido de atualizações recomeça.", "Atualizações em andamento recomeçam", "até 2 min", False, False),
    ("fila-impressao", "confirmar", "Limpar a fila de impressão", "Apaga trabalhos presos e reinicia o spooler.", "Cancela impressões pendentes", "segundos", False, False),
    ("inicializacao-desativar", "confirmar", "Desativar programas na inicialização", "Desliga os itens escolhidos, como no Gerenciador de Tarefas. Reversível.", "Os programas não abrem mais sozinhos", "segundos", True, False),
    ("inicializacao-reativar", "confirmar", "Reativar programas na inicialização", "Desfaz a desativação.", "Nenhum", "segundos", True, False),
    ("plano-energia-equilibrado", "confirmar", "Usar o plano de energia Equilibrado", "Remove limite de desempenho causado por plano de economia.", "Pode gastar mais bateria", "segundos", False, False),
    ("inicializacao-rapida-desligar", "confirmar", "Desativar a Inicialização Rápida", "Faz o Desligar encerrar o Windows por completo.", "O computador liga um pouco mais devagar", "segundos", False, False),
    ("memoria-diagnostico-agendar", "confirmar", "Agendar teste completo de memória", "Diagnóstico de Memória do Windows no próximo reinício.", "Computador indisponível durante o teste", "10 a 40 min no reinício", False, False),
    ("chkdsk-verificar", "confirmar", "Verificar o disco sem reiniciar", "Procura erros no sistema de arquivos com o Windows aberto.", "Lentidão durante a execução", "2 a 20 min", False, False),
    ("windows-reparar", "confirmar", "Reparar o Windows (DISM e depois SFC)", "Corrige a imagem do Windows e depois os arquivos protegidos.", "Lentidão; pode baixar arquivos da Microsoft", "10 a 50 min", False, False),
    ("servicos-recuperar", "confirmar", "Religar o serviço e fazê-lo voltar sozinho se cair", "Age nos serviços que falharam nos últimos 7 dias. Os desativados de propósito ficam como estão.", "Muda a configuração de recuperação do serviço", "segundos", False, False),
    ("programas-fechar", "confirmar", "Fechar programas pesados escolhidos", "Pede para o programa fechar e encerra os que não responderem.", "O que não foi salvo neles se perde", "segundos", True, False),
    ("programas-atualizar", "confirmar", "Atualizar o programa que falhou", "Procura no catálogo do Windows (winget) a versão nova dos programas que mais falharam nos últimos 7 dias.", "Fecha o programa, usa internet e aceita os termos dele", "1 a 10 min", False, False),
    ("memoria-virtual-automatica", "confirmar", "Deixar o Windows ajustar a memória virtual", "Tira o tamanho fixo do arquivo de paginação.", "Vale depois de reiniciar", "segundos", False, False),
    ("processador-limitar", "confirmar", "Baixar a temperatura limitando o processador a 99%", "Desliga o turbo, que é o que mais esquenta.", "Desliga o turbo; dá para desfazer", "segundos", False, False),
    ("disco-energia-desligar", "confirmar", "Desligar a economia de energia do disco", "Impede que o Windows adormeça a conexão SATA ou PCI Express.", "Gasta um pouco mais de bateria; dá para desfazer", "segundos", False, False),
    ("energia-desfazer", "confirmar", "Desfazer os ajustes de energia", "Devolve os valores que o Ravel-Cleanup mudou neste computador.", "Nenhum", "segundos", False, False),
    ("windows-old-apagar", "confirmar", "Apagar a instalação anterior do Windows", "Remove a pasta Windows.old pela Limpeza de Disco.", "Não dá mais para voltar à versão anterior", "até 10 min", False, True),
    ("lixeira-esvaziar", "confirmar", "Esvaziar a Lixeira", "Só a do disco do Windows, da conta em uso.", "Apaga de vez o que está nela", "segundos", False, True),
    ("hibernacao-desligar", "confirmar", "Desligar a hibernação", "Apaga o arquivo hiberfil.sys, que ocupa parte do tamanho da memória.", "Libera alguns GB; a Inicialização Rápida deixa de funcionar", "segundos", False, False),
    ("defender-atualizar", "confirmar", "Atualizar o antivírus do Windows", "Baixa as definições novas. Não age se houver outro antivírus.", "Usa internet", "até 3 min", False, False),
    ("defender-ligar", "confirmar", "Ligar o antivírus do Windows", "Religa a proteção em tempo real.", "Só age se não houver outro antivírus nem bloqueio da empresa", "até 1 min", False, False),
    ("perfil-corrigir", "confirmar", "Corrigir o perfil temporário", "Devolve à conta o perfil que o Windows deixou de lado.", "A pessoa precisa sair e entrar; guarda cópia do registro", "até 1 min", False, False),
    ("reiniciar", "confirmar", "Reiniciar o computador", "Reinicia em 20 segundos.", "Fecha tudo; salve antes", "1 a 5 min", False, True),
    ("reiniciar-bios", "confirmar", "Reiniciar direto na BIOS", "Reinicia em 20 segundos e abre a configuração da placa-mãe.", "Fecha tudo; o ajuste na BIOS é seu", "1 min", False, True),
    ("tela-azul-explicar", "consulta", "Explicar o código da tela azul", "Lê o último código registrado e diz o que ele costuma indicar.", "Nenhum, só lê", "segundos", False, False),
    ("grbkp-abrir", "consulta", "Abrir o GR BKP para fazer o backup", "Abre o GR BKP que estiver num disco conectado.", "Nenhum, só lê os arquivos do disco", "depende do tamanho", False, False),
    ("seguranca-abrir", "consulta", "Abrir a Segurança do Windows", "Abre o painel de antivírus do Windows.", "Nenhum", "segundos", False, False),
    ("fabricante-abrir", "consulta", "Abrir o suporte do fabricante", "Abre o site de drivers da marca. O número de série não é enviado.", "Usa internet", "segundos", False, False),
    ("rede-redefinir", "avancado", "Redefinir a rede (Winsock e TCP/IP)", "Restaura a pilha de rede. IP fixo e ajustes manuais podem se perder: anote antes.", "Pode derrubar a rede e apagar IP fixo", "segundos + reinício", False, False),
    ("chkdsk-agendar", "avancado", "Reparar o disco no próximo reinício", "Marca o volume do Windows para reparo antes de iniciar. Com S.M.A.R.T. ruim, faça backup primeiro.", "Computador indisponível durante o reparo", "5 min a horas no reinício", False, False),
    ("disco-reparar", "avancado", "Reparar outro disco agora (chkdsk /f)", "Repara um disco que não é o do Windows. Com S.M.A.R.T. ruim, faça backup primeiro.", "O disco fica fora do ar durante o reparo", "2 a 60 min", True, True),
    ("video-reinstalar", "avancado", "Reinstalar o driver de vídeo", "Remove a placa de vídeo do Windows e instala de novo o mesmo driver.", "A tela fica preta por alguns segundos", "1 a 3 min", False, False),
    ("dispositivos-redetectar", "avancado", "Redetectar e reiniciar dispositivos com erro", "Reinicia no kernel os dispositivos com código de erro e procura hardware de novo.", "O dispositivo some por alguns segundos", "até 1 min", False, False),
    ("drivers-windows-update", "avancado", "Instalar drivers pelo Windows Update", "Instala drivers da Microsoft para dispositivos com erro e para o vídeo sem driver próprio. Os que funcionam não são trocados.", "Tela pode piscar, rede pode cair; reversível pelo ponto de restauração", "2 a 20 min", False, False),
    ("wmi-reparar", "avancado", "Reparar o repositório WMI", "Corrige o WMI quando inventário e monitoramento falham. Só age se houver inconsistência.", "Nenhum se estiver íntegro", "até 1 min", False, False),
]]
POR_ID = {r["id"]: r for r in REPAROS}
TESTES = {"teste-processador": ("Testar o processador", "Usa todos os núcleos e confere os cálculos. Para sozinho perto do limite de temperatura.", "Uso máximo durante o teste", "25 s"), "teste-memoria": ("Testar a memória (rápido)", "Grava e relê padrões em parte da memória livre.", "Uso alto durante o teste", "até 60 s")}
for _i, (_t, _d, _m, _s) in TESTES.items(): POR_ID[_i] = {"id": _i, "nivel": "consulta", "titulo": _t, "descricao": _d, "impacto": _m, "duracao": _s, "escolha": False, "irreversivel": False}
TABELA = json.loads((RAIZ.parent / "Reparos" / "solucoes.json").read_text(encoding="utf-8"))

INICIO = [dict(zip(("id", "nome", "comando", "origem", "ativo"), (f"{o}|{n}", n, c, o, a))) for o, n, c, a in [
    ("maquina", "SecurityHealth", r"%windir%\system32\SecurityHealthSystray.exe", True), ("maquina", "RtkAudUService", r'"C:\Windows\System32\RtkAudUService64.exe" -background', True),
    ("maquina32", "BrStsMon00", r"C:\Program Files (x86)\Browny02\Brother\BrStMonW.exe /AUTORUN", True), ("maquina32", "Adobe CCXProcess", r"C:\Program Files (x86)\Adobe\CCXProcess.exe", False),
    ("usuario", "OneDrive", r'"C:\Users\exemplo\AppData\Local\Microsoft\OneDrive\OneDrive.exe" /background', True), ("usuario", "Spotify", r"C:\Users\exemplo\AppData\Roaming\Spotify\Spotify.exe --autostart --minimized", True),
    ("usuario", "Steam", r'"C:\Program Files (x86)\Steam\steam.exe" -silent', True), ("usuario", "Discord", r'"C:\Users\exemplo\AppData\Local\Discord\Update.exe" --processStart Discord.exe', True),
    ("usuario", "<img src=x onerror=alert(1)>", r"C:\teste\nome-malicioso-para-conferir-que-a-tela-mostra-como-texto.exe", True), ("usuario", "Teams", r"ms-teamsupdate.exe -UninstallT20", False),
    ("maquina", "GoogleDriveFS", r'"C:\Program Files\Google\Drive File Stream\launch.bat"', True), ("usuario", "EpicGamesLauncher", r'"C:\Program Files (x86)\Epic Games\Launcher\EpicGamesLauncher.exe" -silent', True),
    ("maquina", "AnyDesk", r'"C:\Program Files (x86)\AnyDesk\AnyDesk.exe" --control', True), ("maquina32", "Lightshot", r"C:\Program Files (x86)\Skillbrains\lightshot\Lightshot.exe", True), ("usuario", "Opera Browser Assistant", r"C:\Users\exemplo\AppData\Local\Programs\Opera\assistant\browser_assistant.exe", True)]]


def leitura(i, hw, th, nome, tipo, un, v):
    if modo == "nulos": v = None
    return {"id": i, "hardware": hw, "tipoHardware": th, "nome": nome, "tipo": tipo, "unidade": un, "valor": v, "min": None if v is None else round(v * .82, 3), "max": None if v is None else round(min(v * 1.24, 99) if un == "%" else v * 1.24, 3), "media": None if v is None else round(v * .97, 2)}


def sensores():
    t = time.time(); on = lambda b, a, p: round(b + a * math.sin(t / p) + random.uniform(-a / 5, a / 5), 1); cpu, gpu = "Intel Core i5-10400", "NVIDIA GeForce GTX 1650"
    l = [leitura("/intelcpu/0/load/0", cpu, "Cpu", "CPU Total", "Load", "%", max(0, on(18, 12, 6))), leitura("/intelcpu/0/load/1", cpu, "Cpu", "CPU Core Max", "Load", "%", max(0, on(34, 20, 5)))]
    l += [leitura(f"/intelcpu/0/load/{i+2}", cpu, "Cpu", f"CPU Core #{i//2+1} Thread #{i%2+1}", "Load", "%", max(0, on(15, 13, 4 + i))) for i in range(12)]
    l += [leitura("/intelcpu/0/temperature/0", cpu, "Cpu", "CPU Package", "Temperature", "°C", on(61, 5, 9))]
    l += [leitura(f"/intelcpu/0/temperature/{i+1}", cpu, "Cpu", f"CPU Core #{i+1}", "Temperature", "°C", on(58, 5, 8 + i)) for i in range(6)]
    l += [leitura("/intelcpu/0/power/0", cpu, "Cpu", "CPU Package", "Power", "W", on(22, 9, 7)), leitura("/intelcpu/0/clock/1", cpu, "Cpu", "CPU Core #1", "Clock", "MHz", on(4000, 200, 5)), leitura("/intelcpu/0/voltage/1", cpu, "Cpu", "CPU Core", "Voltage", "V", on(1.1, .1, 5)),
          leitura("/ram/load/0", "Total Memory", "Memory", "Memory", "Load", "%", on(88, 1, 20)), leitura("/ram/data/0", "Total Memory", "Memory", "Memory Used", "Data", "GB", on(14, .3, 20)),
          leitura("/memory/dimm/0/timing/0", "Kingston KHX2666C16D4/8G - DIMM 0", "Memory", "tAA (CAS Latency Time)", "Timing", "ns", 13.75),
          leitura("/lpc/nct6798d/0/fan/0", "Nuvoton NCT6798D", "SuperIO", "CPU Fan", "Fan", "RPM", on(1180, 60, 9)), leitura("/lpc/nct6798d/0/fan/1", "Nuvoton NCT6798D", "SuperIO", "System Fan #1", "Fan", "RPM", 0), leitura("/lpc/nct6798d/0/voltage/8", "Nuvoton NCT6798D", "SuperIO", "CMOS Battery", "Voltage", "V", 3.04), leitura("/lpc/nct6798d/0/temperature/6", "Nuvoton NCT6798D", "SuperIO", "Temperature #6", "Temperature", "°C", None),
          leitura("/gpu-nvidia/0/temperature/0", gpu, "GpuNvidia", "GPU Core", "Temperature", "°C", on(48, 3, 12)), leitura("/gpu-nvidia/0/load/0", gpu, "GpuNvidia", "GPU Core", "Load", "%", max(0, on(6, 5, 7))), leitura("/gpu-nvidia/0/throughput/0", gpu, "GpuNvidia", "GPU PCIe Rx", "Throughput", "B/s", 14680064)]
    return l


def simples(t): return re.sub("[^a-z0-9]+", "-", unicodedata.normalize("NFD", t).encode("ascii", "ignore").decode().lower()).strip("-")
def sem_contagem(t): return re.sub(r" \(\d+x em \d+ dias\)$", "", t)
def achado(i, c, g, t, d, r=None, rep=None, alvo=None): return {"id": i, "componente": c, "gravidade": g, "titulo": t, "detalhe": d, "recomendacao": r, "reparoId": rep, "alvo": alvo, "chave": "evt-" + simples(sem_contagem(t)) if i.startswith("evt-") else i}
def res(c, e, resumo, dest, ach=(), lim=(), dados=None, dur=3.2): return {"componente": c, "estado": e, "resumo": resumo, "destaques": dest, "achados": list(ach), "limitacoes": list(lim), "dados": dados or {}, "duracaoSegundos": dur}
PROCESSOS = [{"nome": n, "instancias": i, "memoriaMB": m, "cpuPct": c} for n, i, m, c in [("chrome", 48, 6120, 3.1), ("MsMpEng", 1, 460, .9), ("svchost", 88, 1410, .5), ("Teams", 9, 980, .4), ("explorer", 1, 210, .1)]]


def disco(n, modelo, serie, saude, vida, temp, letras, gb, **k):
    d = {"numero": n, "modelo": modelo, "serie": serie, "firmware": "FW1.0", "controladora": "Controlador padrão", "barramento": "Nvme" if k.get("nvme") else "Sata", "nvme": False, "ssd": True, "usb": False, "tamanhoGB": gb, "letras": letras, "removivel": False, "discoDoApp": False, "velocidadeLink": None, "rotacaoRpm": None,
         "saude": saude, "motivoSaude": None, "vidaRestantePct": vida, "temperaturaC": temp, "temperaturaAvisoC": None, "temperaturaCriticaC": None, "horasLigado": 11240, "vezesLigado": 1893, "lidoGB": 20110.4, "gravadoGB": 18650.2, "gravadoNandGB": None, "setoresRealocados": 0, "setoresPendentes": 0, "setoresIncorrigiveis": 0, "errosDeMidia": None, "desligamentosInseguros": None, "errosCrcCabo": 0,
         "atributos": [{"id": "05", "nome": "Reallocated Sectors Count", "atual": 100, "pior": 100, "limite": 10, "bruto": 0, "brutoHex": "000000000000"}, {"id": "09", "nome": "Power-On Hours", "atual": 97, "pior": 97, "limite": 0, "bruto": 11240, "brutoHex": "000000002BE8"}, {"id": "C5", "nome": "Current Pending Sector Count", "atual": 98, "pior": 98, "limite": 0, "bruto": k.get("setoresPendentes", 0), "brutoHex": "000000000018"}]}
    d.update(k); return d


def diagnostico(c, dias=7):
    nulo = modo == "nulos"; bom = modo == "saudavel"
    if c == "processador":
        cpu = {"cpuid": {"fabricante": "GenuineIntel", "especificacao": "Intel(R) Core(TM) i5-10400 CPU @ 2.90GHz", "codinomeInferido": "Comet Lake", "instrucoes": ["MMX", "SSE4.2", "AES", "AVX2"], "maquinaVirtualOuHypervisor": False}, "microcodigo": "0xF0", "windows": {"nome": "Intel(R) Core(TM) i5-10400 CPU @ 2.90GHz", "nucleos": 6, "threads": 12, "clockBaseMhz": 2901, "virtualizacaoNaBios": True}, "processosMaisPesados": PROCESSOS, "sensores": [s for s in sensores() if s["tipoHardware"] == "Cpu"]}
        if nulo: return res(c, "desconhecido", "Não foi possível confirmar o estado: Temperatura não lida (driver: nao-suportado-em-32-bits).", {"nome": "Intel(R) Core(TM) i5-10400 CPU @ 2.90GHz", "temperaturaC": None, "temperaturaMaximaC": None, "usoPct": 14.2, "clockMhz": None, "consumoW": None}, lim=["Temperatura não lida (driver: nao-suportado-em-32-bits)."], dados=cpu)
        return res(c, "ok", "Funcionando normalmente: 61 °C e 12% de uso.", {"nome": "Intel(R) Core(TM) i5-10400 CPU @ 2.90GHz", "temperaturaC": 61, "temperaturaMaximaC": 100, "usoPct": 12.4, "clockMhz": 4002, "consumoW": 21.7}, dados=cpu)
    if c == "memoria":
        u = 47 if bom else 88
        a = [] if bom else [achado("mem-alta", c, "atencao", "Uso de memória alto", "88% em uso.", "Ver os programas mais pesados; avaliar mais memória."), achado("mem-um-modulo", c, "ok", "Apenas um módulo de memória", "Dois módulos iguais permitiriam canal duplo.")]
        return res(c, "ok" if bom else "atencao", f"Uso normal: {u}% de 15,9 GB." if bom else "Uso de memória alto.", {"totalGB": 15.9, "usoPct": u, "livreGB": 8.4 if bom else 1.9, "modulos": 1, "tipo": "DDR4", "velocidadeMTs": 2666}, a, ["A leitura não testa defeitos físicos; use o teste de memória."],
                   {"modulos": [{"slot": "ChannelA-DIMM1", "banco": "BANK 0", "capacidadeGB": 16, "tipo": "DDR4", "fabricante": "Kingston", "modelo": "KHX2666C16D4/16G", "serie": "FICTICIO1", "velocidadeNominalMTs": 2666, "velocidadeConfiguradaMTs": 2666, "tensaoV": 1.2, "ranks": 2, "ecc": False}], "slots": {"total": 4, "ocupados": 1, "capacidadeMaximaGB": 64}, "uso": {"usoPct": u, "totalGB": 15.9, "livreGB": 1.9, "commitPct": 71.2, "commitLimiteGB": 24.1}, "processosMaisPesados": PROCESSOS})
    if c == "armazenamento":
        ds = [disco(0, "KINGSTON SA400S37240G", "FIC-0001", "Saudável", 86, 38, ["C:"], 240.1)]
        a, e, r = [], "ok", "1 de 1 discos com S.M.A.R.T. saudável."
        lim = []
        if nulo: return res(c, "desconhecido", "Não foi possível confirmar o estado: KINGSTON SA400S37240G: S.M.A.R.T. não lido (ponte USB ou controladora sem suporte).", {"discos": 1, "temperaturaMaisAltaC": None, "menorVidaRestantePct": None}, lim=["KINGSTON SA400S37240G: S.M.A.R.T. não lido (ponte USB ou controladora sem suporte)."], dados={"volumes": [], "discos": [disco(0, "KINGSTON SA400S37240G", None, "Desconhecida", None, None, ["C:"], 240.1, horasLigado=None, gravadoGB=None, atributos=[])]})
        if not bom:
            ds += [disco(1, "WDC WD10EZEX-08WN4A0", "FIC-0002", "Alerta", None, 41, ["D:"], 1000.2, ssd=False, setoresPendentes=24, setoresIncorrigiveis=3, rotacaoRpm=7200), {"numero": 2, "modelo": "SanDisk Ultra USB 3.0", "serie": None, "tamanhoGB": 61.5, "saude": "Desconhecida"}]
            a = [achado("disco1-setores", c, "critico", "Setores ilegíveis no disco", "WDC WD10EZEX-08WN4A0 (D:): 24 pendentes, 3 incorrigíveis.", "Fazer backup e trocar o disco: é causa comum de travamentos."), achado("disco1-alerta", c, "atencao", "Disco em alerta", "WDC WD10EZEX-08WN4A0 (D:): desgaste ou setores com problema.", "Conferir o backup e planejar a troca."), achado("espaco-baixo", c, "atencao", "Pouco espaço no disco C:", "Restam 21,4 GB (9%).", "Limpar temporários e componentes antigos.", "limpar-temporarios"), achado("volume-sujo-D", c, "atencao", "Volume D: marcado com erros", "O Windows pediu verificação do sistema de arquivos.", "Verificar o disco e reparar se houver erros.", None, "D:")]
            e, r, lim = "critico", "Setores ilegíveis no disco.", ["SanDisk Ultra USB 3.0: detectado só pelo Windows, sem S.M.A.R.T."]
        return res(c, e, r, {"discos": len(ds), "temperaturaMaisAltaC": 38 if bom else 41, "menorVidaRestantePct": 86}, a, lim, {"volumes": [{"letra": "C:", "nome": "Windows", "sistema": "NTFS", "tamanhoGB": 239.4, "livreGB": 120.2 if bom else 21.4, "livrePct": 50.2 if bom else 8.9, "sujo": False}] + ([] if bom else [{"letra": "D:", "nome": "Dados", "sistema": "NTFS", "tamanhoGB": 1000.1, "livreGB": 610.7, "livrePct": 61.1, "sujo": True}]), "discos": ds}, 6.1)
    if c == "video":
        dados = {"placas": [{"nome": "Intel(R) UHD Graphics 630", "fabricante": "Intel Corporation", "chip": "Intel(R) UHD Graphics Family", "memoriaMB": 1024, "driver": "31.0.101.2125", "dataDriver": "2023-06-02", "resolucao": "1920x1080 @ 60 Hz", "codigoErro": 0}], "sensores": []}
        if nulo or not bom: return res(c, "ok", "Vídeo sem erros informados pelo Windows.", {"nome": "Intel(R) UHD Graphics 630", "temperaturaC": None, "usoPct": None}, lim=["Temperatura de vídeo não informada (comum em vídeo integrado)."], dados=dados)
        return res(c, "ok", "Vídeo sem erros informados pelo Windows.", {"nome": "NVIDIA GeForce GTX 1650", "temperaturaC": 48, "usoPct": 6}, dados=dados)
    if c == "placa-mae":
        lim = [] if bom else ["Tensões e ventoinhas não disponíveis nesta placa (driver: ja-existia-na-maquina)."]
        return res(c, "ok", "Placa-mãe identificada, sem alertas.", {"modelo": "Dell Inc. OptiPlex 3080", "bios": "2.14.0", "serie": "FIC1234"}, [achado("bios-antiga", c, "ok", "BIOS antiga", "Versão de 03/2021.", "Conferir no site do fabricante. O Ravel-Cleanup não atualiza BIOS.")], lim, {"sistema": {"fabricante": "Dell Inc.", "modelo": "OptiPlex 3080", "familia": "OptiPlex", "sku": "09E5", "serie": "FIC1234", "uuid": None}, "bios": {"fabricante": "Dell Inc.", "versao": "2.14.0", "data": "2021-03-18", "smbios": "3.2"}, "slots": [{"nome": "PCIe x16", "emUso": False}]})
    if c == "bateria":
        if nulo: return res(c, "desconhecido", "Não foi possível confirmar o estado: Capacidade de projeto: Não há suporte.", {"presente": True, "cargaPct": 71, "saudePct": None, "ciclos": None}, lim=["Capacidade de projeto: Não há suporte"], dados={"bateria": {"nome": "DELL FICTICIA", "cargaPct": 71, "projetoMWh": None, "atualMWh": None, "ciclos": None, "saudePct": None}})
        return res(c, "ok", "Este computador não tem bateria.", {"presente": False}, dur=0)
    if c == "windows":
        a = [] if bom else [achado("sem-reiniciar", c, "atencao", "Muito tempo sem reiniciar", "Ligado há 23 dias.", "Reiniciar (Desligar não basta com a Inicialização Rápida ativa)."), achado("dispositivos-erro", c, "atencao", "1 dispositivo com erro de driver", "Controlador PCI de comunicação simples (código 28)", "Redetectar os dispositivos ou buscar o driver.", "drivers-windows-update"), achado("muita-inicializacao", c, "atencao", "Muitos programas iniciando com o Windows", "13 ativos.", "Escolher quais desativar.", "inicializacao-desativar")]
        return res(c, "ok" if bom else "atencao", "Windows sem pendências detectadas." if bom else "Muito tempo sem reiniciar; 1 dispositivo com erro de driver; Muitos programas iniciando com o Windows.", {"programasNaInicializacao": sum(i["ativo"] for i in INICIO), "versao": "Microsoft Windows 11 Pro", "ligadoHaDias": 1.2 if bom else 23.4, "reinicioPendente": False, "planoEnergia": "Equilibrado"}, a, [], {"sistema": {"nome": "Microsoft Windows 11 Pro", "versao": "24H2", "build": "26100.2605", "arquitetura": "64 bits", "instaladoEm": agora(400), "ligadoDesde": agora(23)}, "reinicioPendente": [], "dispositivosComErro": [] if bom else [{"nome": "Controlador PCI de comunicação simples", "id": "PCI\\VEN_8086&DEV_FICT", "codigo": 28}], "servicosEssenciaisParados": [], "inicializacao": copy.deepcopy(INICIO), "antivirus": [{"nome": "Windows Defender", "ativo": True, "atualizado": True}], "atualizacoes": [{"id": "KB5048667", "data": "12/11/2026"}], "planoEnergia": "Equilibrado"}, 7.9)
    ev = [("energia-41", "energia", "atencao", "Desligamento inesperado", "System", "Microsoft-Windows-Kernel-Power", 41, 2, "O sistema foi reiniciado sem um desligamento correto primeiro.", "Conferir tomada, nobreak e fonte. Se o PC travou antes de desligar, rodar os testes de processador e memória.", None), ("windows-20", "windows", "atencao", "Falha ao instalar atualização", "System", "Microsoft-Windows-WindowsUpdateClient", 20, 4, "Falha na Instalação: o Windows não pôde instalar a seguinte atualização com o erro 0x80073D02: 9N0DX20HK701-Microsoft.WindowsTerminal.", "Redefinir os componentes do Windows Update se persistir.", "windows-update-redefinir")]
    if not bom: ev.insert(0, ("windows-1001", "windows", "critico", "Tela azul registrada", "System", "Microsoft-Windows-WER-SystemErrorReporting", 1001, 1, "O computador foi reinicializado após uma verificação de erros. A verificação de erros foi: 0x0000001a (0x0000000000041792, 0xffff8a0000000000).", "Conferir o código no exemplo; os suspeitos usuais são driver, memória e disco.", "memoria-diagnostico-agendar"))
    else: ev = []
    return res("logs", "ok" if bom else "critico", f"Nenhuma anormalidade relevante nos últimos {dias} dias." if bom else f"Tela azul registrada (1x em {dias} dias).", {"periodoDias": dias, "telasAzuis": 0 if bom else 1, "desligamentosInesperados": 0 if bom else 2, "errosDeHardware": 0, "ocorrenciasRelevantes": sum(x[7] for x in ev)},
               [achado("evt-" + x[0], "logs", x[2], f"{x[3]} ({x[7]}x em {dias} dias)", f"Último em 19/12/2026 16:30. {x[8]}", x[9], x[10]) for x in ev], [],
               {"outrosErros": [{"log": "Application", "origem": "Brother BrLog", "codigo": 1001, "quantidade": 3974, "ultimo": agora(3), "exemplo": "STI BrtSTI: [2026/12/21 08:43:06.181]: [00002820]: FindPushAwareAppName:: Invalid Arg"}, {"log": "System", "origem": "Microsoft-Windows-DNS-Client", "codigo": 1012, "quantidade": 8, "ultimo": agora(1), "exemplo": "Ocorreu um erro ao tentar ler o arquivo de hosts locais."}], "minidumps": [] if bom else [{"nome": "121926-9812-01.dmp", "data": agora(5), "kb": 2140}], "periodoDias": dias,
                "eventos": [dict(zip(("categoria", "componente", "gravidade", "titulo", "log", "origem", "codigo", "quantidade", "exemplo", "recomendacao", "reparoId"), x), primeiro=agora(6), ultimo=agora(1)) for x in ev]}, 4.4)


def geral(dias=7):
    rs = [diagnostico(c[0], dias) for c in COMPONENTES]; ordem = ["desconhecido", "ok", "atencao", "critico"]
    ach = sorted((a for r in rs for a in r["achados"]), key=lambda a: -ordem.index(a["gravidade"])); cr, at = (sum(a["gravidade"] == g for a in ach) for g in ("critico", "atencao")); nao = [r["componente"] for r in rs if r["estado"] == "desconhecido"]
    pior = max((r["estado"] for r in rs), key=ordem.index)
    txt = ("Nenhum problema encontrado" if cr + at == 0 else " e ".join(x for x in (cr and f"{cr} problema{'s' * (cr > 1)} crítico{'s' * (cr > 1)}", at and f"{at} ponto{'s' * (at > 1)} de atenção") if x)) + (f". Não confirmado: {', '.join(nao)}." if nao else ".")
    return {"estado": "desconhecido" if pior == "ok" and nao else pior, "resumo": txt, "achados": ach, "componentes": rs, "duracaoSegundos": 24.6, "relatorio": novo_relatorio("geral")}


def guardar_geral(g):
    for r in g["componentes"]: guardar(r)
    return g
RELATORIOS = {}
def novo_relatorio(tipo, corpo=None, quando=None):
    q = quando or datetime.now(FUSO); n = f"{q:%Y%m%d-%H%M%S}-{tipo}"
    RELATORIOS[n + ".json"] = (q, corpo); RELATORIOS[n + ".html"] = (q, None); return n


def reparar(q, t=None):
    feitos, sem_ponto = [], modo != "saudavel"; ids = list(dict.fromkeys(q["ids"])); sim = q.get("simular", False); ponto, cancelado = None, False
    lista = sorted((POR_ID[i] for i in ids), key=lambda r: ["consulta", "automatico", "confirmar", "avancado"].index(r["nivel"]))
    if not sim and any(r["nivel"] in ("confirmar", "avancado") for r in lista): ponto = "O Windows recusou o ponto de restauração (código 1058); a Proteção do Sistema pode estar desligada." if sem_ponto else "Ponto de restauração criado."
    for n, r in enumerate(lista):
        ok, msg, rein, dados = True, "Concluído.", False, None; seg = 2.5 if sim else 5
        if t and r["id"] in ("sfc", "dism", "chkdsk-verificar"): seg = 9
        if r["id"] == "chkdsk-agendar" and modo == "ruim" and not sim and not q.get("backupFeito"): ok, msg, seg = False, "Não executado: o disco C: está com defeito. Faça o backup antes; o reparo pode piorar um disco que está falhando.", 0
        elif r["nivel"] == "avancado" and not sim and sem_ponto and not q.get("aceitarSemPontoRestauracao"): ok, msg, seg = False, "Não executado: sem ponto de restauração. " + ponto, 0
        elif r["id"].startswith("inicializacao-") and r["id"] != "inicializacao-rapida-desligar":
            itens = (q.get("parametros") or {}).get("itens") or []
            if not itens: ok, msg = False, "Informe em parametros.itens os ids vindos do diagnóstico windows."
            else:
                msg = f"{'Simulação: mudaria' if sim else 'Alterados'} {len(itens)} item(ns)."
                if not sim:
                    for i in INICIO:
                        if i["id"] in itens: i["ativo"] = r["id"].endswith("reativar")
        elif sim: msg = f"Simulação: executaria {r['id']}"
        elif r["id"] == "limpar-temporarios": msg, dados = "Liberados 1.284 MB em 3127 arquivos (41 em uso, mantidos).", [{"pasta": r"C:\Windows\Temp", "mb": 812}, {"pasta": r"C:\Users\exemplo\AppData\Local\Temp", "mb": 472}]
        elif r["id"] == "horario": ok, msg = False, "w32tm.exe terminou com código 1. O computador não sincronizou porque nenhum dado de hora estava disponível."
        elif r["id"] in ("chkdsk-agendar", "memoria-diagnostico-agendar", "rede-redefinir"): msg, rein = "Agendado para o próximo reinício.", True
        elif r["id"] == "sfc": msg, dados = "SFC concluído. Veja o resultado na saída.", {"codigo": 0, "saida": "A Proteção de Recursos do Windows encontrou arquivos corrompidos e os reparou com êxito."}
        if t and seg:
            for k in range(int(seg * 4)):
                if t["cancelar"].is_set(): cancelado = True; break
                time.sleep(.25); frac = (k + 1) / (seg * 4)
                if not r["id"].startswith("chkdsk"): t["percentual"] = max(t["percentual"], t["de"] + (99 - t["de"]) * (n + frac) / len(lista))
                t["etapa"] = r["titulo"] + (f": sfc.exe: {frac*100:.0f}%" if r["id"] == "sfc" else ""); t["linhas"].append(f"{r['id']}: linha de saída {k + 1}")
        if cancelado: feitos.append({"id": r["id"], "titulo": r["titulo"], "sucesso": False, "mensagem": "Cancelado.", "precisaReiniciar": False, "dados": None, "segundos": 1.2}); break
        feitos.append({"id": r["id"], "titulo": r["titulo"], "sucesso": ok, "mensagem": msg, "precisaReiniciar": rein, "dados": dados, "segundos": seg, "faltouPontoRestauracao": msg.startswith("Não executado: sem ponto"), "faltouBackup": "C:" if msg.startswith("Não executado: o disco") else None})
    return {"simulacao": sim, "cancelado": cancelado, "pontoDeRestauracao": ponto, "precisaReiniciar": any(f["precisaReiniciar"] for f in feitos), "reparos": feitos, "relatorio": novo_relatorio("reparo-simulado" if sim else "reparo")}


lidos, estados = {}, {}
def guardar(r):
    """Como o backend: a leitura nova de um componente troca os problemas dele."""
    for a in lidos.get(r["componente"], []): estados.pop(a["chave"], None)
    lidos[r["componente"]] = r["achados"]; return r
def problemas():
    l = []
    for a in (a for x in lidos.values() for a in x):
        s = next((s for s in TABELA if fnmatch.fnmatchcase(a["chave"], s["caso"])), None) or {"quem": "tecnico", "tentar": [], "opcoes": [], "tecnico": a["recomendacao"]}
        ids = [i for i in s["tentar"] + s["opcoes"] if a["alvo"] != "D:" or i != "chkdsk-agendar"]; usa = [i in ("chkdsk-verificar", "chkdsk-agendar", "disco-reparar") for i in ids]; risco = "D:" if any(usa) and a["alvo"] == "D:" else None
        ac = [{**{k: POR_ID[i][k] for k in ("id", "titulo", "descricao", "impacto", "duracao", "nivel", "irreversivel")}, "escolha": POR_ID[i]["escolha"] and i != "disco-reparar", "exigeBackup": u} for i, u in zip(ids, usa)]
        e, m = estados.get(a["chave"], ("aberto", None)); t = sem_contagem(a["titulo"]); n = sum(i in s["tentar"] for i in ids)
        l.append({"chave": a["chave"], "componente": a["componente"], "gravidade": a["gravidade"], "titulo": t, "detalhe": (a["titulo"][len(t) + 2:-1] + ". " if t != a["titulo"] else "") + a["detalhe"], "quem": s["quem"], "tecnico": s["tecnico"], "acoes": ac, "tentar": n, "automatico": s["quem"] == "app" and n > 0 and not risco, "discoEmRisco": risco, "estado": e, "mensagem": m})
    return sorted(l, key=lambda p: (p["quem"] == "info", p["gravidade"] != "critico"))
# O que cada solução responde na prévia; o resto resolve na primeira.
NAO_BASTOU, SO_DEPOIS = {"dispositivos-redetectar"}, {"windows-update-redefinir", "inicializacao-rapida-desligar"}
def resolver(q, t):
    ps = {p["chave"]: p for p in problemas()}; sim = q.get("simular", False); its = [{"chave": i["chave"], "titulo": ps[i["chave"]]["titulo"], "estado": "fila", "etapa": "Na fila", "percentual": 0, "mensagem": None, "precisaReiniciar": False, "faltouPontoRestauracao": False, "passos": []} for i in q["itens"]]; t["itens"] = its; ponto = None; cancelado = False
    for n, (i, ped) in enumerate(zip(its, q["itens"])):
        p = ps[i["chave"]]; ids = [a["id"] for a in p["acoes"]]; cadeia = ids[:p["tentar"]] if not ped.get("acao") or p["tentar"] and ped["acao"] == ids[0] else [ped["acao"]]; i["estado"] = "rodando"; total = len(cadeia) * 2 + 1; feitos = 0; fim = ult = None
        def passo(texto, seg, estado, msg):
            nonlocal feitos, cancelado
            i["passos"].append({"texto": texto, "estado": "fazendo", "mensagem": None}); i["etapa"] = texto
            for k in range(int(seg * 5)):
                if t["cancelar"].is_set(): i["passos"][-1].update(estado="falhou", mensagem="Cancelado."); cancelado = True; return False
                time.sleep(.2); i["percentual"] = min(99, round(100 * (feitos + (k + 1) / (seg * 5)) / total)); t["percentual"] = max(t["percentual"], (n * 100 + i["percentual"]) / len(its)); t["etapa"] = f"{i['titulo']}: {texto}"
            i["passos"][-1].update(estado=estado, mensagem=msg); feitos += 1; return True
        if t["cancelar"].is_set(): i.update(estado="aberto", etapa=""); cancelado = True; continue
        if not sim and not ponto and any(POR_ID[a]["nivel"] in ("confirmar", "avancado") for a in cadeia): passo("Criando ponto de restauração", 1.2, "feito", "Ponto de restauração criado."); ponto = "Ponto de restauração criado."
        for k, a in enumerate(cadeia):
            if cancelado: break
            r = POR_ID[a]; ult = "Simulação: executaria " + r["titulo"] if sim else "O Windows aceitou o pedido." if a in NAO_BASTOU else "Concluído."
            if not passo(("Não bastou. " if k else "") + r["titulo"], .6 if sim else 2.4, "simulado" if sim else "feito", ult) or sim: continue
            if r["nivel"] == "consulta": fim = "aberto"; break
            if a in SO_DEPOIS or i["chave"].startswith("evt-") or a.startswith("reiniciar"): fim = "feito"; break
            if not passo("Conferindo se resolveu", 1.2, "continua" if a in NAO_BASTOU else "feito", "O problema continua." if a in NAO_BASTOU else "O problema não aparece mais."): break
            if a not in NAO_BASTOU: fim = "feito" if p["quem"] == "tecnico" else "resolvido"; break
        i.update(percentual=100, etapa="", estado="aberto" if sim or cancelado and not fim else fim or "falhou", mensagem="Simulação: nada foi alterado." if sim else "Cancelado. O que já tinha sido feito continua valendo." if cancelado and not fim else ult)
        if not sim: estados[i["chave"]] = (i["estado"], i["mensagem"])
    return {"simulacao": sim, "cancelado": cancelado, "pontoDeRestauracao": ponto, "precisaReiniciar": False, "problemas": its, "relatorio": novo_relatorio("solucao-simulada" if sim else "solucao")}


def teste_memoria(): return res("teste-memoria", "ok", "Nenhum erro em 2048 MB testados.", {"testadoMB": 2048, "passadas": 5, "erros": 0, "segundos": 6.2}, lim=["Testou só 2048 MB da memória livre. Para testar tudo, agende o Diagnóstico de Memória do Windows."])


def teste_cpu():
    r = json.loads('{"componente":"teste-processador","estado":"critico","resumo":"Superaquecimento sob carga.","destaques":{"pontosUmNucleo":1487,"pontosTodosNucleos":18978,"ganhoMultinucleo":12.8,"temperaturaInicialC":73,"temperaturaMaximaC":100,"errosDeCalculo":0,"quedaDeDesempenhoPct":6.7,"interrompidoPorTemperatura":true},"achados":[],"limitacoes":["Pontuação própria do Ravel-Cleanup; não é comparável à do CPU-Z."],"dados":{},"duracaoSegundos":0}')
    r["achados"] = [achado("teste-cpu-quente", "teste-processador", "critico", "Superaquecimento sob carga", "Chegou a 100 °C em 15 s; o teste foi interrompido por segurança.", "Limpar o cooler e trocar a pasta térmica.")]
    r["dados"]["amostras"] = [{"segundo": round(1.3 * (i + 1), 1), "temperaturaC": t, "desempenhoPct": 158, "blocosPorSegundo": 19000 - i * 80} for i, t in enumerate([81, 84, 86, 88, 92, 90, 91, 91, 93, 94, 100])]; return r


# ---------- Testar componentes ----------
def pecas():
    sem = "Este computador não tem bateria" if modo in ("ruim", "erro", "queda", "ocupado") else None
    return [{"id": i, "nome": n, "faz": f, "rapidoSegundos": r, "completoSegundos": c, "disponivel": not (i == "bateria" and sem), "motivo": sem if i == "bateria" else None} for i, n, f, r, c in (
        ("processador", "Processador", "Todos os núcleos no máximo, com contas conferidas e temperatura vigiada", 40, 135), ("memoria", "Memória", "Grava e relê padrões para achar defeito; mede a velocidade", 30, 200),
        ("armazenamento", "Discos (SSD/HD)", "Saúde, leitura do disco inteiro por amostra, velocidade e dados conferidos", 40, 220), ("video", "Vídeo", "Contas e memória da placa conferidas, com a placa trabalhando", 22, 66),
        ("placa-mae", "Placa-mãe", "Tensões da fonte, ventoinhas e dispositivos, em repouso e com carga", 16, 16), ("bateria", "Bateria", "Capacidade, carga e consumo", 18, 43))]
def med(nome, valor, ref=None, ruim=False, barra=None, marca=None, grupo=None): return {"nome": nome, "valor": valor, "referencia": ref, "ruim": ruim, "barra": barra, "marca": marca, "grupo": grupo}
SSD, HD = "KINGSTON SA400S37240G (C:)", "ST1000DM010-2EP102 (D:)"
def peca(i):
    """Resultado de cada peça e o que ela acusou: (chave, tipo, gravidade, título, detalhe, o que fazer)."""
    ruim, nulo = modo not in ("saudavel", "nulos"), modo == "nulos"; P, lim, est = [], [], None
    if i == "processador":
        q = 98 if ruim else None if nulo else 74; m = [med("Cálculos errados", "0", "2.418.000 conferidos"), *([med("Temperatura máxima", f"{q} °C", "limite de 100 °C", ruim, q, 90)] if q else []), med("Velocidade sob carga", "4,58 GHz", "158% da velocidade base"), med("Queda durante o teste", "24%" if ruim else "3%", "até 20% é normal", ruim), med("Núcleos", "8", "10,4x mais rápido usando todos")]
        if ruim: P = [("teste-cpu-quente", "problema", "critico", "Superaquecimento sob carga", "Chegou a 98 °C em 9 s; o teste foi interrompido por segurança.", "Limpar o cooler e trocar a pasta térmica.")]
        if nulo: lim = ["Sem temperatura: o teste não pôde vigiar superaquecimento, só cálculos e desempenho."]
        r = "Contas certas e temperatura normal sob carga."
    elif i == "memoria":
        m = [med("Posições com erro", "0", "4 GB testados de 15,9 GB"), med("Velocidade de leitura", "18,9 GB/s" if ruim else "32,1 GB/s", "máximo de um módulo: 21,3 GB/s" if ruim else "um canal só daria até 21,3 GB/s", ruim, 44 if ruim else 75, 50), med("Tempo de resposta", "83 ns"), med("Capacidade", "16 GB instalados", "15,9 GB úteis para o Windows")]
        if ruim: P = [("gargalo-ram-canal", "gargalo", "atencao", "Memória em um canal só", "Um módulo de 16 GB. Com dois módulos iguais, a memória responde quase duas vezes mais rápido.", "Instalar um segundo módulo igual ao atual.")]
        r = "Nenhum erro em 4 GB, na velocidade esperada."
    elif i == "armazenamento":
        m = [med("Saúde", "Saudável, 96% de vida", None, False, 96, 10, SSD), med("Pontos com erro", "0", "400 lidos no disco inteiro", grupo=SSD), med("Leitura", "508 MB/s", "esperado: acima de 250", False, 51, 25, SSD), med("Gravação", "442 MB/s", None, False, 44, None, SSD), med("Tempo de resposta", "0,12 ms", "esperado: abaixo de 2 ms", grupo=SSD), med("Dados conferidos", "Tudo igual", "gravou, releu e comparou", grupo=SSD)]
        if ruim:
            m += [med("Saúde", "Ruim", None, True, grupo=HD), med("Pontos com erro", "3", "400 lidos no disco inteiro", True, grupo=HD), med("Leitura", "88 MB/s", "esperado: acima de 60", False, 37, 25, HD)]; lim = ["ST1000DM010-2EP102 (D:): teste de gravação não feito (disco com defeito)."]
            P = [("disco1-leitura", "problema", "critico", "Disco com partes que não abrem", "D: não leu 3 de 400 pontos.", "Copiar os arquivos importantes agora e trocar o disco.")]
        r = "Leitura, gravação e velocidade dentro do esperado."
    elif i == "video":
        m = [med("Contas erradas", "0", "431 bilhões de contas por segundo"), med("Memória de vídeo com erro", "0", "1 GB testado; usa a memória do computador"), med("Velocidade da memória", "19 GB/s")]; r = "Nenhum erro nas contas nem na memória de vídeo."
        if nulo: m, est, lim, r = [], "desconhecido", ["Nenhuma placa de vídeo com aceleração foi encontrada; confira o driver."], "Não foi possível testar a placa de vídeo."
    elif i == "placa-mae":
        m = [] if nulo else [med("12 V", "11,92 a 12,1 V", "normal: 11,4 a 12,6 V", False, 52, None), med("Ventoinhas", "3 girando", "de 980 a 1.850 RPM")]; m += [med("Dispositivos com erro", "0")]; r = "Tensões, ventoinhas e dispositivos normais." if not nulo else "Nenhum dispositivo com erro. Esta placa não informa tensões."
        if nulo: lim = ["Tensões e ventoinhas: esta placa não informa."]
    else:
        m = [med("Capacidade", "88% da original", "troca recomendada abaixo de 40%", False, 88, 40), med("Ciclos de carga", "212"), med("Consumo com o processador no máximo", "31,4 W"), med("Duração estimada", "4,1 h", "no consumo do início do teste")]; r = "Capacidade boa e carga normal."
    if P: est = P[0][2]; r = "; ".join(x[3] for x in P) + "."
    return {"id": i, "estado": est or "ok", "resumo": r, "medidas": m, "limitacoes": lim, "duracaoSegundos": 12.4, "destaques": {}, "dados": {"amostras": [{"segundo": 1.2, "temperaturaC": 81}, {"segundo": 2.4, "temperaturaC": 92}]} if i == "processador" else {}}, P
def resultado_teste(ids, completo, parou=()):
    cs, pts = [], []
    for i in ids:
        c, P = peca(i); cs.append(c); guardar({"componente": "teste-" + i, "achados": [achado(k, "teste-" + i, g, t, d, f) for k, _, g, t, d, f in P]})
        pts += [{"chave": k, "componente": i, "tipo": tp, "gravidade": g, "titulo": t, "detalhe": d, "fazer": f, "temSolucao": False} for k, tp, g, t, d, f in P]
    pts.sort(key=lambda x: x["gravidade"] != "critico"); np, nao, nomes = sum(x["tipo"] == "problema" for x in pts), [], {x["id"]: x["nome"] for x in pecas()}; ng = len(pts) - np; nao = [nomes[c["id"]] for c in cs if c["estado"] == "desconhecido"]
    tit = " e ".join(x for x in (f"{np} problema{'s' * (np > 1)}" * (np > 0), f"{ng} gargalo{'s' * (ng > 1)}" * (ng > 0)) if x) or ("Não deu para confirmar" if len(nao) == len(cs) else "Nada de errado no que deu para testar" if nao or parou else "Está tudo funcionando bem")
    return {"estado": "critico" if any(x["gravidade"] == "critico" for x in pts) else "atencao" if pts else "desconhecido" if nao or parou else "ok", "titulo": tit, "naoConfirmados": nao, "completo": completo, "cancelado": bool(parou), "naoTestados": [nomes[i] for i in parou], "pontos": pts, "componentes": cs, "duracaoSegundos": 28.4 * len(cs), "relatorio": "previa-testes"}
ROTEIRO = {
    "processador": [(None, None, "Medindo um núcleo", {}), (None, None, "Todos os núcleos no máximo", {"Temperatura": "84 °C", "Velocidade": "4,58 GHz", "Erros de cálculo": "0"}), (None, None, "Todos os núcleos no máximo", {"Temperatura": "93 °C", "Velocidade": "4,41 GHz", "Erros de cálculo": "0"})],
    "memoria": [(None, None, "Reservando 4 GB", {}), (None, None, "Gravando padrões", {"Velocidade": "32,1 GB/s", "Erros": "0"}), (None, None, "Relendo e comparando", {"Velocidade": "32,1 GB/s", "Erros": "0"})],
    "armazenamento": [("ssd", SSD, "Lendo o disco inteiro por amostra", {"Pontos lidos": "275"}), ("ssd", SSD, "Gravando", {"Gravação": "442 MB/s"}), ("hd", HD, "Lendo o disco inteiro por amostra", {"Pontos lidos": "150"}), ("hd", HD, "Medindo o tempo de resposta", {"Leitura": "88 MB/s", "Resposta": "14 ms"})],
    "video": [(None, "Intel(R) UHD Graphics 630", "Fazendo contas com resposta conhecida", {"Erros": "0"}), (None, "Intel(R) UHD Graphics 630", "Gravando a memória de vídeo", {"Contas": "431 bi/s", "Memória": "19 GB/s", "Erros": "0"})],
    "placa-mae": [(None, None, "Lendo tensões em repouso", {"12 V": "12,1 V", "Ventoinha": "980 RPM", "Processador": "48 °C"}), (None, None, "Lendo tensões com o processador trabalhando", {"12 V": "11,92 V", "Ventoinha": "1.850 RPM", "Processador": "77 °C"})],
    "bateria": [(None, None, "Medindo o consumo na bateria", {"Carga": "64%", "Consumo": "31,4 W"})],
}
PASSO = .9  # segundos por cena; os prints do manual usam mais
def testar(ids, completo, t):
    nomes = {x["id"]: x["nome"] for x in pecas()}; t["itens"] = [{"id": i, "nome": nomes[i], "estado": "fila", "percentual": 0, "etapa": "", "vivo": [], "cena": None, "quem": None} for i in ids]; feitos = []
    for n, x in enumerate(t["itens"]):
        x["estado"] = "rodando"; rot = ROTEIRO[x["id"]]
        for k, (cena, quem, etapa, vivo) in enumerate(rot):
            x.update(cena=cena, quem=quem, etapa=etapa, vivo=[{"nome": a, "valor": b} for a, b in vivo.items()])
            for s in range(3):
                x["percentual"] = round(100 * (k + s / 3) / len(rot)); t["percentual"] = (n + x["percentual"] / 100) * 100 / len(ids); t["etapa"] = f"{x['nome']}: {etapa}"
                if t["cancelar"].wait(PASSO / 3):
                    if not feitos: raise Cancelada()
                    return resultado_teste(feitos, completo, ids[n:])
        x.update(estado=peca(x["id"])[0]["estado"], percentual=100, etapa=""); feitos.append(x["id"])
    return resultado_teste(ids, completo)
class Cancelada(Exception): pass


def iniciar(tipo, seg, corpo, etapas, interno=False):
    with trava:
        if modo == "ocupado" or any(t["fim"] is None for t in tarefas.values()): return None
        t = {"id": uuid.uuid4().hex, "tipo": tipo, "estado": "executando", "percentual": 0.0, "etapa": "Iniciando", "inicio": time.time(), "fim": None, "linhas": [], "itens": None, "erro": None, "resultado": None, "cancelar": threading.Event(), "de": 0}
        tarefas[t["id"]] = t

    def rodar():
        n = int(seg * 5)
        for k in range(n):
            if t["cancelar"].is_set(): t.update(estado="cancelada", fim=time.time()); return
            time.sleep(.2); alvo = 60 if interno else 3 if tipo in ("reparo", "solucao", "testes") else 99; t["percentual"] = max(t["percentual"], alvo * (k + 1) / n); t["etapa"] = etapas[min(len(etapas) - 1, k * len(etapas) // n)]
            if modo == "erro" and k > n / 2: t.update(estado="erro", erro="Acesso negado ao dispositivo (0x80070005).", fim=time.time()); return
            if modo == "queda" and k > n / 2: tarefas.pop(t["id"], None); t["sumiu"] = True; return
        t["de"] = 60 if interno else 3
        try: r = corpo(t)
        except Cancelada: t.update(estado="cancelada", fim=time.time()); return
        except Exception as e: t.update(estado="erro", erro=str(e), fim=time.time()); raise
        t.update(estado="concluida", percentual=100, etapa="Concluído", resultado=r, fim=time.time())
    threading.Thread(target=rodar, daemon=True).start(); return t


def passos(t):
    """Andamento por componente, como no backend: cada um termina num momento diferente."""
    if t["tipo"] not in ("diagnostico-geral", "solucionador"): return []
    teto = 60 if t["tipo"] == "solucionador" else 99; r = []
    for i, c in enumerate(COMPONENTES):
        x = min(100, t["percentual"] / teto * 100 / (.45 + .07 * i)); r.append({"id": c[0], "percentual": round(x), "estado": diagnostico(c[0])["estado"] if x >= 100 else None})
    return r
def foto(t, com): return {"id": t["id"], "tipo": t["tipo"], "estado": t["estado"], "percentual": round(t["percentual"], 1), "etapa": t["etapa"], "decorridoSegundos": round((t["fim"] or time.time()) - t["inicio"], 1), "ultimasLinhas": t["linhas"][-5:], "passos": passos(t), "itens": copy.deepcopy(t["itens"]), "erro": t["erro"], "resultado": t["resultado"] if com else None}


class H(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    def log_message(self, *a): pass
    def cab(self, cod, tipo, n=None):
        self.send_response(cod); self.send_header("Content-Type", tipo); self.send_header("Content-Security-Policy", CSP); self.send_header("X-Frame-Options", "DENY"); self.send_header("X-Content-Type-Options", "nosniff"); self.send_header("Cache-Control", "no-store")
        if n is None: self.send_header("Connection", "close"); self.close_connection = True
        else: self.send_header("Content-Length", str(n))
        self.end_headers()
    def js(self, o, cod=200): b = json.dumps(o, ensure_ascii=False).encode(); self.cab(cod, "application/json; charset=utf-8", len(b)); self.wfile.write(b)
    def ev(self, nome, o): self.wfile.write(f"event: {nome}\ndata: {json.dumps(o, ensure_ascii=False)}\n\n".encode()); self.wfile.flush()
    def tarefa(self, *a, **k):
        t = iniciar(*a, **k); self.js({"tarefaId": t["id"]}, 202) if t else self.js({"erro": "Já existe uma tarefa em andamento."}, 409)

    def do_GET(self):
        global modo
        u = urlparse(self.path); p, q = unquote(u.path), parse_qs(u.query)
        if not p.startswith("/api/"):
            if "previa" in q and q["previa"][0] != modo: modo = q["previa"][0]; lidos.clear(); estados.clear()  # recarregar a página não perde os problemas
            f = (RAIZ / ("index.html" if p == "/" else p.lstrip("/"))).resolve()
            if not f.is_relative_to(RAIZ) or not f.is_file(): return self.js({}, 404)
            b = f.read_bytes(); self.cab(200, TIPOS.get(f.suffix, "application/octet-stream"), len(b)); return self.wfile.write(b)
        if modo == "sessao": return self.js({"erro": "Sessão inválida. Abra o Ravel-Cleanup de novo."}, 401)
        p = p[4:]
        if p == "/status": return self.js({"versao": "0.5.1", "maquina": MAQUINA, "administrador": modo != "nulos", "arquitetura": "x64", "driver": "nao-iniciado", "temperaturaDisponivel": modo != "nulos", "pastaLogs": r"E:\Ravel-Cleanup\logs\TI-EXEMPLO", "ocupado": any(t["fim"] is None for t in tarefas.values()), "tarefaId": next((t["id"] for t in tarefas.values() if t["fim"] is None), None), "tarefaTipo": next((t["tipo"] for t in tarefas.values() if t["fim"] is None), None), "gravandoSensores": gravacao})
        if p == "/testes": return self.js(pecas())
        if p == "/componentes": return self.js([{"id": a, "nome": b, "limiteSegundos": c} for a, b, c in COMPONENTES])
        if p == "/reparos": return self.js(REPAROS)
        if p == "/problemas": return self.js(problemas())
        if p.startswith("/escolhas/"):
            i = p[10:]
            if i == "programas-fechar": return self.js([{"id": n, "nome": x, "detalhe": d} for n, x, d in [("chrome", "Google Chrome", "6.120 MB de memória, 3,1% do processador"), ("Teams", "Microsoft Teams", "980 MB de memória, 0,4% do processador"), ("Spotify", "Spotify", "410 MB de memória, 0,2% do processador")]])
            if i.startswith("inicializacao-"): return self.js([{"id": x["id"], "nome": x["nome"], "detalhe": "Só para o usuário logado" if x["origem"] == "usuario" else "Para todos os usuários"} for x in INICIO if x["ativo"] == i.endswith("desativar")])
            return self.js([{"id": "D:", "nome": "D: Dados", "detalhe": "1.000 GB"}] if modo != "saudavel" else [])
        if p == "/sensores": return self.js(sensores())
        if p == "/sensores/eventos":
            self.cab(200, "text/event-stream; charset=utf-8")
            try:
                while True: self.ev("sensores", sensores()); time.sleep(max(.5, int(q.get("intervaloMs", ["1000"])[0]) / 1000))
            except OSError: return
        if p == "/historico/discos":
            if modo in ("nulos",): return self.js([])
            def pt(s, m, d, vida, temp, pend, grav): return {"quando": agora(d), "serie": s, "modelo": m, "vidaPct": vida, "tempC": temp, "horas": 11240 - d * 9, "gravadoGB": grav, "realocados": 0, "pendentes": pend, "incorrigiveis": 0, "errosMidia": None, "errosCrc": 0}
            return self.js([{"serie": "FIC-0001", "modelo": "KINGSTON SA400S37240G", "pontos": [pt("FIC-0001", "KINGSTON SA400S37240G", d, v, t, 0, g) for d, v, t, g in [(182, 93, 36, 15110.2), (150, 92, 39, 15890), (121, 91, 35, 16420.7), (88, 90, 41, 16980.1), (57, 88, 38, 17630.9), (30, 87, None, 18110.4), (0, 86, 38, 18650.2)]]}, {"serie": "FIC-0002", "modelo": "WDC WD10EZEX-08WN4A0", "pontos": [pt("FIC-0002", "WDC WD10EZEX-08WN4A0", d, None, t, n, None) for d, t, n in [(88, 37, 0), (30, 40, 8), (0, 41, 24)]]}])
        if p == "/relatorios": return self.js([{"nome": n, "data": v[0].isoformat(), "bytes": 48211 if n.endswith("json") else 61020} for n, v in sorted(RELATORIOS.items(), key=lambda x: x[1][0], reverse=True)])
        if p.startswith("/relatorios/"):
            n = p[12:]
            if n not in RELATORIOS: return self.js({}, 404)
            if n.endswith(".json"):
                tipo = n[16:-5]; corpo = geral() if tipo == "geral" else teste_cpu() if tipo == "teste-processador" else teste_memoria() if tipo == "teste-memoria" else resultado_teste([x["id"] for x in pecas() if x["disponivel"]], False) if tipo == "testes" else {"simulacao": True, "cancelado": False, "pontoDeRestauracao": None, "precisaReiniciar": False, "problemas": [{"chave": "x", "titulo": "Pouco espaço no disco do Windows", "estado": "aberto", "passos": [{"texto": "Limpar arquivos temporários", "estado": "simulado", "mensagem": "Simulação"}]}]} if tipo.startswith("solucao") else reparar({"ids": ["dns-limpar"], "simular": True}) if tipo.startswith("reparo") else diagnostico(tipo)
                return self.js({"maquina": MAQUINA, "tipo": tipo, "quando": RELATORIOS[n][0].isoformat(), "resultado": corpo})
            b = ("dataHora;hardware;sensor;tipo;valor;unidade\r\n" if n.endswith(".csv") else "<!doctype html><meta charset=utf-8><title>Relatório</title><h1>Relatório fictício</h1>").encode(); self.cab(200, "text/csv; charset=utf-8" if n.endswith(".csv") else "text/html; charset=utf-8", len(b)); return self.wfile.write(b)
        if p.startswith("/tarefas/"):
            partes = p.split("/"); t = tarefas.get(partes[2])
            if not t: return self.js({}, 404)
            if len(partes) == 3: return self.js(foto(t, True))
            self.cab(200, "text/event-stream; charset=utf-8")
            try:
                while True:
                    if t.get("sumiu"): return
                    fim = t["fim"] is not None; self.ev("fim" if fim else "progresso", foto(t, fim))
                    if fim: return
                    time.sleep(.3)
            except OSError: return
        self.js({}, 404)

    def do_POST(self):
        global gravacao, encerrado
        n = int(self.headers.get("Content-Length") or 0); corpo = json.loads(self.rfile.read(n) or b"{}"); u = urlparse(self.path); q = parse_qs(u.query); p = u.path[4:]; dias = int(q.get("dias", ["7"])[0])
        if modo == "sessao": return self.js({"erro": "Sessão inválida. Abra o Ravel-Cleanup de novo."}, 401)
        nomes = {c[0]: c[1] for c in COMPONENTES}
        if p == "/diagnosticos/geral": return self.tarefa("diagnostico-geral", 6, lambda t: guardar_geral(geral(dias)), [f"{x}: lendo" for x in nomes.values()])
        if p.startswith("/diagnosticos/"):
            c = p[14:]
            if c not in nomes: return self.js({"erro": "Componente desconhecido."}, 404)
            return self.tarefa("diagnostico-" + c, 2.4, lambda t: {"resultado": guardar(diagnostico(c, dias)), "relatorio": novo_relatorio(c)}, ["Lendo os dados", "Medindo o uso", "Avaliando"])
        if p == "/testes":
            ids = [x["id"] for x in pecas() if x["id"] in (corpo.get("componentes") or [])]
            if not ids or len(ids) != len(set(corpo["componentes"])): return self.js({"erro": "Escolha ao menos um componente."}, 400)
            return self.tarefa("testes", .2, lambda t: testar(ids, corpo.get("completo", False), t), ["Preparando"])
        if p == "/solucionador":
            sim = q.get("simular", ["false"])[0] == "true"
            if not sim and modo == "nulos": return self.js({"erro": "O solucionador exige execução como administrador."}, 400)
            def corpo_sol(t):
                d = guardar_geral(geral(dias)); rep = reparar({"ids": [r["id"] for r in REPAROS if r["nivel"] == "automatico"], "simular": sim}, t); mot = {}
                for a in d["achados"]:
                    if a["reparoId"] and POR_ID[a["reparoId"]]["nivel"] != "automatico": mot.setdefault(a["reparoId"], []).append(a["titulo"])
                return {"diagnostico": d, "reparosAutomaticos": rep, "sugestoesParaConfirmar": [{**POR_ID[i], "motivos": m} for i, m in mot.items()], "exigemAcaoManual": [a for a in d["achados"] if not a["reparoId"] and a["gravidade"] in ("atencao", "critico")]}
            return self.tarefa("solucionador", 5, corpo_sol, [f"{x}: lendo" for x in nomes.values()], interno=True)
        if p == "/problemas/resolver":
            ks = {x["chave"] for x in problemas()}; its = corpo.get("itens") or []
            if not its or any(i["chave"] not in ks for i in its): return self.js({"erro": "Problema desconhecido. Verifique o computador de novo."}, 400)
            return self.tarefa("solucao", .2, lambda t: resolver(corpo, t), ["Preparando"])
        if p == "/reparos/executar":
            for i in corpo.get("ids") or []:
                if i not in POR_ID: return self.js({"erro": f"Reparo desconhecido: {i}"}, 400)
                if not corpo.get("simular") and POR_ID[i]["nivel"] in ("confirmar", "avancado") and i not in (corpo.get("confirmados") or []): return self.js({"erro": f"O reparo {i} exige confirmação: inclua-o em confirmados."}, 400)
            if not corpo.get("ids"): return self.js({"erro": "Informe ao menos um reparo em ids."}, 400)
            return self.tarefa("reparo", .6, lambda t: reparar(corpo, t), ["Criando ponto de restauração"])
        if p.startswith("/tarefas/") and p.endswith("/cancelar"):
            t = tarefas.get(p.split("/")[2])
            if not t: return self.js({}, 404)
            t["cancelar"].set(); return self.js({}, 202)
        if p == "/sensores/gravacao/iniciar": gravacao = gravacao or f"sensores-{datetime.now():%Y%m%d-%H%M%S}.csv"; return self.js({"arquivo": gravacao})
        if p == "/sensores/gravacao/parar":
            a, gravacao = gravacao, None
            if a: RELATORIOS[a] = (datetime.now(FUSO), None)
            return self.js({"arquivo": a})
        if p == "/app/encerrar":
            if any(t["fim"] is None for t in tarefas.values()): return self.js({"erro": "Há uma tarefa em andamento. Espere terminar ou cancele antes de encerrar."}, 409)
            return self.js({}, 202)
        self.js({}, 404)


for tipo, d in (("geral", 1), ("testes", 1.05), ("teste-processador", 1.1), ("logs", 6), ("armazenamento", 30)): novo_relatorio(tipo, quando=datetime.now(FUSO) - timedelta(days=d))
if __name__ == "__main__":
    porta = int(sys.argv[1]) if len(sys.argv) > 1 else 18990
    print(f"Prévia em http://127.0.0.1:{porta} (dados fictícios; Ctrl+C para sair)", flush=True)
    ThreadingHTTPServer(("127.0.0.1", porta), H).serve_forever()
