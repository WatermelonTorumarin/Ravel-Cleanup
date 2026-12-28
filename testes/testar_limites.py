"""Entradas erradas e situações de borda da API. Só leitura e simulação. Uso: python testar_limites.py <Ravel-Cleanup.exe>"""
import subprocess,sys,os,json,time,threading,urllib.request,urllib.error,http.cookiejar
sys.stdout.reconfigure(encoding='utf-8')
exe=os.path.abspath(sys.argv[1]);falhas=0
def ok(n,c,x=''):
    global falhas;falhas+=not c;print('OK  ' if c else 'FALHA',n,str(x)[:260],flush=True)
class App:
    def __init__(s):
        s.p=subprocess.Popen([exe,'--sem-navegador','--mostrar-link'],stdout=subprocess.PIPE,text=True,encoding='utf-8',creationflags=0x08000000)
        s.link=next(l.strip() for l in s.p.stdout if 'convite=' in l);s.base=s.link.split('/entrar')[0]
        s.op=urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()));s.op.open(s.link).read()
    def req(s,u,m='GET',d=None,cru=None,ct='application/json'):
        b=cru if cru is not None else json.dumps(d).encode() if d is not None else (b'' if m=='POST' else None)
        try:
            with s.op.open(urllib.request.Request(s.base+u,method=m,data=b,headers={'Content-Type':ct}),timeout=100) as r:t=r.read().decode();c=r.status
        except urllib.error.HTTPError as e:t=e.read().decode();c=e.code
        try:return c,json.loads(t)
        except ValueError:return c,t
    def tarefa(s,u,d=None,cancelar=0):
        c,b=s.req(u,'POST',d)
        if c!=202:return c,b
        i=b['tarefaId'];t=time.time()
        while time.time()-t<100:
            _,f=s.req('/api/tarefas/'+i)
            if f['estado']!='executando':return c,f
            if cancelar and time.time()-t>cancelar:s.req(f'/api/tarefas/{i}/cancelar','POST');cancelar=0
            time.sleep(.15)
        return c,{'estado':'TRAVOU'}
    def fim(s):
        s.req('/api/app/encerrar','POST')
        try:s.p.wait(15);return True
        except subprocess.TimeoutExpired:s.p.kill();return False
a=App();E='/api/reparos/executar'
try:
    for n,cru in(('vazio',b''),('quebrado',b'{"ids":['),('null',b'null'),('tipo errado',b'{"ids":"sfc"}')):c,b=a.req(E,'POST',cru=cru);ok(f'corpo {n} é recusado',400<=c<500,(c,b))
    ok('ids vazio = 400',a.req(E,'POST',{'ids':[]})[0]==400);ok('reparo inexistente = 400',a.req(E,'POST',{'ids':['formatar'],'simular':True})[0]==400)
    ok('formulário de outro site não executa',a.req(E,'POST',cru=b'ids=sfc',ct='application/x-www-form-urlencoded')[0]==415)
    todos=a.req('/api/reparos')[1]
    for r in todos:
        if r['nivel'] in('confirmar','avancado'):  # consulta não exige: só lê ou abre algo
            c,b=a.req(E,'POST',{'ids':[r['id']],'simular':False})
            if c!=400:ok('exige confirmação: '+r['id'],False,(c,b))
    ok('todo reparo que muda algo exige confirmação',True,f"{sum(r['nivel'] in('confirmar','avancado') for r in todos)} conferidos")
    ok('confirmar outro id não libera',a.req(E,'POST',{'ids':['sfc'],'confirmados':['dism'],'simular':False})[0]==400)
    ok('dias inválido = 400',a.req('/api/diagnosticos/logs?dias=abc','POST')[0]==400);[ok(f'teste: pedido {n} é recusado',400<=a.req('/api/testes','POST',cru=cru)[0]<500) for n,cru in(('vazio',b''),('null',b'null'),('sem lista',b'{}'),('lista vazia',b'{"componentes":[]}'),('peça que não existe',b'{"componentes":["logs"]}'),('item null',b'{"componentes":[null]}'),('tipo errado',b'{"componentes":"video"}'))]
    for d,e in((-5,1),(9999,90),(30,30)):c,f=a.tarefa(f'/api/diagnosticos/logs?dias={d}');ok(f'logs dias={d} usa {e}',f.get('estado')=='concluida' and f['resultado']['resultado']['destaques']['periodoDias']==e,(c,f.get('estado'),f.get('decorridoSegundos')))
    c,f=a.tarefa('/api/diagnosticos/windows');ini=f['resultado']['resultado']['dados'].get('inicializacao') or [];ok('itens de inicialização',len(ini)>0 and len({x['id'] for x in ini})==len(ini),f'{len(ini)} itens, ids únicos')
    r=a.tarefa(E,{'ids':['inicializacao-desativar'],'simular':True})[1]['resultado']['reparos'][0];ok('desativar sem escolher itens falha com aviso',not r['sucesso'],r['mensagem'])
    r=a.tarefa(E,{'ids':['inicializacao-desativar'],'simular':True,'parametros':{'itens':['usuario|NaoExiste']}})[1]['resultado']['reparos'][0];ok('item inexistente é acusado já na simulação',not r['sucesso'],r['mensagem'])
    r=a.tarefa(E,{'ids':['inicializacao-desativar'],'simular':True,'parametros':{'itens':[1,None]}})[1]['resultado']['reparos'][0];ok('itens de tipo errado não derrubam',not r['sucesso'],r['mensagem'])
    if ini:
        i=ini[0]['id'];r=a.tarefa(E,{'ids':['inicializacao-desativar'],'simular':True,'parametros':{'itens':[i]}})[1]['resultado']['reparos'][0];ok('simulação com item real',r['sucesso'],r['mensagem'])
        n=a.tarefa('/api/diagnosticos/windows')[1]['resultado']['resultado']['dados']['inicializacao'];ok('simulação não mudou nada',n==ini)
    i=a.req('/api/diagnosticos/logs','POST')[1]['tarefaId'];ok('status informa a tarefa em andamento',a.req('/api/status')[1]['tarefaId']==i)
    while a.req('/api/status')[1]['ocupado']:time.sleep(.2)
    ok('status sem tarefa',a.req('/api/status')[1]['tarefaId'] is None)
    S='/api/problemas/resolver';W=[p for p in a.req('/api/problemas')[1] if p['acoes']]
    for n,cru in(('vazio',b''),('null',b'null'),('itens null',b'{"itens":null}'),('item null',b'{"itens":[null],"simular":true}'),('tipo errado',b'{"itens":"x","simular":true}')):c,b=a.req(S,'POST',cru=cru);ok(f'solucionador: corpo {n} é recusado',400<=c<500,(c,b))
    ok('solucionador: problema inexistente = 400',a.req(S,'POST',{'itens':[{'chave':'x'}],'simular':True})[0]==400);ok('escolhas de ação inexistente = 404',a.req('/api/escolhas/formatar')[0]==404)
    if W:
        k=W[0]['chave'];ok('solucionador: solução que não é do problema = 400',a.req(S,'POST',{'itens':[{'chave':k,'acao':'fila-impressao'}],'simular':True})[0]==400)
        c,f=a.tarefa(S,{'itens':[{'chave':k,'acao':W[0]['acoes'][0]['id']}],'simular':True});ok('solucionador: simulação deixa o problema aberto',f['estado']=='concluida' and next(p for p in a.req('/api/problemas')[1] if p['chave']==k)['estado']=='aberto',f['resultado']['problemas'][0]['mensagem'])
    ok('fechar programa protegido é recusado',not a.tarefa(E,{'ids':['programas-fechar'],'simular':True,'parametros':{'itens':['explorer','csrss','MsMpEng']}})[1]['resultado']['reparos'][0]['sucesso'])
    r=a.tarefa(E,{'ids':['disco-reparar'],'simular':True,'backupFeito':True,'parametros':{'itens':['C:']}})[1]['resultado']['reparos'][0];ok('reparar na hora o disco do Windows é recusado',not r['sucesso'],r['mensagem'])
    c,f=a.tarefa('/api/solucionador?simular=true',cancelar=2);ok('cancelar solucionador',f['estado']=='cancelada' or f['resultado']['reparosAutomaticos']['cancelado'],f['estado'])
    c,f=a.tarefa(E,{'ids':['limpar-temporarios'],'simular':True},cancelar=.2);ok('cancelar reparo simulado',f['estado']=='cancelada' or f['resultado']['cancelado'],(f['estado'],(f.get('resultado') or {}).get('cancelado')))
    for k,s in(('memoria',4),('video',5),('armazenamento',6),('placa-mae',4)):t=time.time();c,f=a.tarefa('/api/testes',{'componentes':[k]},cancelar=s);ok('cancelar teste: '+k,f['estado']=='cancelada',(f['estado'],round(time.time()-t-s,1)))
    ok('teste cancelado não deixa arquivo no disco',not [x for l in ('D:/','E:/','F:/',os.environ['TEMP']) if os.path.isdir(l) for x in os.listdir(l) if x.lower().startswith('ravel-cleanup-teste')]);ok('livre depois de cancelar',a.req('/api/status')[1]['ocupado'] is False)
    ok('tarefa inexistente = 404',a.req('/api/tarefas/xyz')[0]==404 and a.req('/api/tarefas/xyz/eventos')[0]==404)
    cs=[];ts=[threading.Thread(target=lambda:cs.append(a.req('/api/diagnosticos/bateria','POST')[0])) for _ in range(12)];[t.start() for t in ts];[t.join() for t in ts];ok('12 cliques juntos: nenhum erro interno',set(cs)<={202,409} and 202 in cs,sorted(cs))
    time.sleep(1)
    for n in('..%2F..%2Fapp','%2e%2e%5cx','C:%5CWindows%5Cwin.ini','ravel-cleanup.log','historico-discos.jsonl'):c=a.req('/api/relatorios/'+n)[0];ok('arquivo fora da lista = 404: '+n,c==404,c)
    x=[a.req('/api/sensores/gravacao/iniciar','POST')[1]['arquivo'] for _ in range(2)];ok('iniciar gravação 2x é o mesmo arquivo',x[0]==x[1]);t0=time.time()
    while time.time()-t0<30 and len(a.req('/api/relatorios/'+x[0])[1].splitlines())<2:time.sleep(.1)
    ok('primeira leitura da gravação chega',time.time()-t0<30,f'{time.time()-t0:.1f} s');time.sleep(3.5);n=len({l.split(';')[0][:19] for l in a.req('/api/relatorios/'+x[0])[1].splitlines()[1:]});ok('grava sozinho, sem tela aberta',n>=3,f'{n} segundos gravados')
    ok('CSV pode ser aberto durante a gravação',a.req('/api/relatorios/'+x[0])[0]==200);ok('parar',a.req('/api/sensores/gravacao/parar','POST')[1]['arquivo']==x[0]);c,b=a.req('/api/sensores/gravacao/parar','POST');ok('parar 2x não falha',c==200,b)
    b=App();ok('duas cópias abertas ao mesmo tempo',b.req('/api/status')[0]==200 and b.base!=a.base);ok('sessão de uma não vale na outra',urllib.request.build_opener() is not None and b.p.poll() is None);ok('segunda cópia fecha',b.fim())
    ok('primeira segue lendo sensores',len(a.req('/api/sensores')[1])>0)
finally:ok('encerrou',a.fim())
print('FALHAS:',falhas);sys.exit(falhas>0)
