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
                if cancelar and len(ev)==3:ok('ocupado devolve 409',req('/api/testes/memoria','POST')[0]==409);ok('encerrar com tarefa em andamento = 409',req('/api/app/encerrar','POST')[0]==409);req(f'/api/tarefas/{i}/cancelar','POST')
                if nome=='fim':break
    ok(f'progresso nunca recua {u}',pcts==sorted(pcts),f'{len(ev)} eventos, maior silêncio {max([b-a for a,b in zip(ev,ev[1:])] or [0]):.1f}s, total {time.time()-t:.1f}s');return x
try:
    ok('sem sessão = 401',req('/api/status',o=anon)[0]==401);ok('origem estranha = 403',req('/api/status',h={'Origem':'x','Origin':'http://mal.exemplo'})[0]==403)
    ok('host estranho = 403',req('/api/status',h={'Host':'mal.exemplo'})[0]==403);ok('convite errado = 403',req('/entrar?convite=x')[0]==403);ok('convite',req(link[len(base):])[0]==200);ok('convite só vale uma vez',req(link[len(base):],o=anon)[0]==403)
    s,b=req('/api/status');ok('status',s==200,b);ok('página',req('/')[0]==200);ok('CSP na página',"default-src 'self'" in (op.open(base+'/').headers.get('Content-Security-Policy') or ''));ok('componente inexistente = 404',req('/api/diagnosticos/xyz','POST')[0]==404)
    x=rodar('/api/testes/processador?segundos=60',cancelar=True);ok('cancelamento',x['estado']=='cancelada')
    g=rodar('/api/diagnosticos/geral');c=g['resultado'];ok('geral concluído em < 2 min',g['estado']=='concluida' and c['duracaoSegundos']<120,f"{c['duracaoSegundos']}s {c['estado']}: {c['resumo']}")
    for k in c['componentes']:print('    ',k['componente'],k['estado'],k['duracaoSegundos'],k['resumo'],k['destaques'],k['limitacoes'])
    for k in c['componentes']:
        if k['componente']=='armazenamento':print('     letras',[(d['modelo'],d.get('letras'),d['saude']) for d in k['dados']['discos']])
    for u in('processador?segundos=20','memoria'):x=rodar('/api/testes/'+u);ok('teste '+u,x['estado']=='concluida',f"{x['resultado']['resultado']['resumo']} {x['resultado']['resultado']['destaques']}")
    ids=[r['id'] for r in json.loads(req('/api/reparos')[1])];s,b=req('/api/reparos/executar','POST',{'ids':['sfc']});ok('reparo sem confirmação = 400',s==400,b)
    x=rodar('/api/reparos/executar',{'ids':[i for i in ids if 'inicializacao-d' not in i and 'inicializacao-r' not in i or 'rapida' in i],'simular':True});[print('    ',r['id'],r['sucesso'],r['mensagem'][:130]) for r in x['resultado']['reparos']];ok('simulação dos reparos',all(r['sucesso'] for r in x['resultado']['reparos']))
    x=rodar('/api/solucionador?simular=true');ok('solucionador simulado',x['estado']=='concluida',str([q['id'] for q in x['resultado']['sugestoesParaConfirmar']]))
    req('/api/sensores/gravacao/iniciar','POST');n=len(json.loads(req('/api/sensores')[1]));time.sleep(.5);req('/api/sensores');a=json.loads(req('/api/sensores/gravacao/parar','POST')[1])['arquivo'];ok('gravação CSV',n>0 and len(req('/api/relatorios/'+a)[1])>100,f'{n} sensores')
    ok('caminho fora da pasta = 404',req('/api/relatorios/..%5C..%5CRavel-Cleanup.dll')[0]==404);ok('histórico',len(json.loads(req('/api/historico/discos')[1]))>0)
finally:
    req('/api/app/encerrar','POST')
    try:p.wait(15);ok('encerrou',True)
    except subprocess.TimeoutExpired:ok('encerrou',False);p.kill()
print('FALHAS:',falhas);sys.exit(falhas>0)
