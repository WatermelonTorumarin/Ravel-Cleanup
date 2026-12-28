"""Teste de fumaça da API. Só leitura e simulação: não executa nenhum reparo. Uso: python testar_api.py <Ravel-Cleanup.exe|.dll> [dotnet]"""
import os,subprocess,sys,json,re,time,urllib.request,urllib.error,http.cookiejar
sys.stdout.reconfigure(encoding='utf-8')
cmd=([sys.argv[2]] if len(sys.argv)>2 else [])+[os.path.abspath(sys.argv[1]),'--sem-navegador','--mostrar-link']
p=subprocess.Popen(cmd,stdout=subprocess.PIPE,text=True,encoding='utf-8');link=None
for l in p.stdout:
    if 'convite=' in l: link=l.strip();break
base=link.split('/entrar')[0];jar=http.cookiejar.CookieJar();op=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar));anon=urllib.request.build_opener();falhas=0
def ok(n,c,x=''):
    global falhas;falhas+=not c;print('OK  ' if c else 'FALHA',n,x,flush=True)
def req(u,m='GET',d=None,o=op,h={}):
    r=urllib.request.Request(base+u,method=m,data=json.dumps(d).encode() if d is not None else (b'' if m=='POST' else None),headers={'Content-Type':'application/json',**h})
    try:
        with o.open(r,timeout=150) as x:b=x.read().decode();return x.status,b
    except urllib.error.HTTPError as e:return e.code,e.read().decode()
def rodar(u,d=None,cancelar=None):
    s,b=req(u,'POST',d);assert s==202,(u,s,b);i=json.loads(b)['tarefaId'];ev=[];pcts=[];t=time.time()
    with op.open(base+f'/api/tarefas/{i}/eventos',timeout=150) as r:
        nome=None
        for l in r:
            l=l.decode().rstrip()
            if l.startswith('event:'):nome=l[7:]
            elif l.startswith('data:'):
                x=json.loads(l[5:]);pcts.append(x['percentual']);ev.append(time.time())
                if cancelar and len(ev)==3:ok('ocupado devolve 409',req('/api/testes','POST',{'componentes':['memoria']})[0]==409);ok('encerrar com tarefa em andamento = 409',req('/api/app/encerrar','POST')[0]==409);req(f'/api/tarefas/{i}/cancelar','POST')
                if nome=='fim':break
    ok(f'progresso nunca recua {u}',pcts==sorted(pcts),f'{len(ev)} eventos, maior silêncio {max([b-a for a,b in zip(ev,ev[1:])] or [0]):.1f}s, total {time.time()-t:.1f}s');return x
try:
    ok('sem sessão = 401',req('/api/status',o=anon)[0]==401);ok('origem estranha = 403',req('/api/status',h={'Origem':'x','Origin':'http://mal.exemplo'})[0]==403)
    ok('host estranho = 403',req('/api/status',h={'Host':'mal.exemplo'})[0]==403);ok('convite errado = 403',req('/entrar?convite=x')[0]==403);ok('convite',req(link[len(base):])[0]==200);ok('convite só vale uma vez',req(link[len(base):],o=anon)[0]==403)
    s,b=req('/api/status');ok('status',s==200,b);ok('página',req('/')[0]==200);ok('CSP na página',"default-src 'self'" in (op.open(base+'/').headers.get('Content-Security-Policy') or ''));ok('componente inexistente = 404',req('/api/diagnosticos/xyz','POST')[0]==404)
    x=rodar('/api/testes',{'componentes':['video'],'completo':True},cancelar=True);ok('cancelamento',x['estado']=='cancelada')
    g=rodar('/api/diagnosticos/geral');c=g['resultado'];ok('geral concluído em < 2 min',g['estado']=='concluida' and c['duracaoSegundos']<120,f"{c['duracaoSegundos']}s {c['estado']}: {c['resumo']}")
    for k in c['componentes']:print('    ',k['componente'],k['estado'],k['duracaoSegundos'],k['resumo'],k['destaques'],k['limitacoes'])
    for k in c['componentes']:
        if k['componente']=='armazenamento':print('     letras',[(d['modelo'],d.get('letras'),d['saude']) for d in k['dados']['discos']])
    l=json.loads(req('/api/testes')[1]);ok('lista de testes',len(l)==6 and all(p['disponivel'] or p['motivo'] for p in l));x=rodar('/api/testes',{'componentes':[p['id'] for p in l if p['disponivel']]});r=x['resultado'];ok('bateria de testes',x['estado']=='concluida' and len(r['componentes'])==sum(p['disponivel'] for p in l) and r['titulo'],r['titulo'])
    for k in r['componentes']:print('    ',k['id'],k['estado'],k['duracaoSegundos'],k['resumo'],[f"{m['nome']}: {m['valor']}" for m in k['medidas']],k['limitacoes'])
    for k in r['pontos']:print('     >',k['tipo'],k['gravidade'],k['titulo'],k['detalhe'],k['fazer'])
    ok('todo ponto diz o que fazer',all(k['fazer'] or k['temSolucao'] for k in r['pontos']));ok('nenhum processo de vídeo ficou aberto',subprocess.run(['powershell','-NoProfile','-Command',"@(Get-CimInstance Win32_Process -Filter \"Name='Ravel-Cleanup.exe'\"|? CommandLine -like '*--teste-video*').Count"],capture_output=True,text=True).stdout.strip()=='0')
    cat=json.loads(req('/api/reparos')[1]);ids=[r['id'] for r in cat];escolha={r['id'] for r in cat if r['escolha']};s,b=req('/api/reparos/executar','POST',{'ids':['sfc']});ok('reparo sem confirmação = 400',s==400,b)
    x=rodar('/api/reparos/executar',{'ids':[i for i in ids if i not in escolha],'simular':True});[print('    ',r['id'],r['sucesso'],r['mensagem'][:130]) for r in x['resultado']['reparos']];ok('simulação dos reparos',all(r['sucesso'] or r['id']=='grbkp-abrir' and 'nenhum disco' in r['mensagem'] for r in x['resultado']['reparos']))
    ps=json.loads(req('/api/problemas')[1]);ok('problemas com solução',all(p['acoes'] or p['tecnico'] for p in ps),f'{len(ps)}: '+', '.join(p['chave'] for p in ps))
    au=[{'chave':p['chave']} for p in ps if p['automatico']]
    if au:x=rodar('/api/problemas/resolver',{'itens':au,'simular':True});ok('resolver todos simulado',x['estado']=='concluida' and all(i['estado']=='aberto' for i in x['resultado']['problemas']))
    ok('problema desconhecido = 400',req('/api/problemas/resolver','POST',{'itens':[{'chave':'x'}],'simular':True})[0]==400)
    for e in escolha:l=json.loads(req('/api/escolhas/'+e)[1]);ok('escolhas '+e,all(i['id'] and i['nome'] for i in l),str(len(l)))
    x=rodar('/api/solucionador?simular=true');ok('solucionador simulado',x['estado']=='concluida',str([q['id'] for q in x['resultado']['sugestoesParaConfirmar']]))
    req('/api/sensores/gravacao/iniciar','POST');n=len(json.loads(req('/api/sensores')[1]));time.sleep(.5);req('/api/sensores');a=json.loads(req('/api/sensores/gravacao/parar','POST')[1])['arquivo'];ok('gravação CSV',n>0 and len(req('/api/relatorios/'+a)[1])>100,f'{n} sensores')
    ok('caminho fora da pasta = 404',req('/api/relatorios/..%5C..%5CRavel-Cleanup.dll')[0]==404);ok('histórico',len(json.loads(req('/api/historico/discos')[1]))>0)
finally:
    req('/api/app/encerrar','POST')
    try:p.wait(15);ok('encerrou',True)
    except subprocess.TimeoutExpired:ok('encerrou',False);p.kill()
print('FALHAS:',falhas);sys.exit(falhas>0)
