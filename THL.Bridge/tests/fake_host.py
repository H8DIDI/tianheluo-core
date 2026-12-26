# -*- coding: utf-8 -*-
"""端到端测试：假的 AI 端口（照 McpBridgeServer 的协议），脚本在 CPython 里对着假 Revit 对象执行；用 stdio 驱动连接器。
用法：python3 tests/fake_host.py target/release/thl-bridge
"""
import io, json, os, socket, subprocess, sys, tempfile, threading, time, contextlib

TOKEN = 'tok'
log = []


class Id:
    def __init__(self, v): self.Value = v


class Event:
    def __init__(self): self.h = []
    def __iadd__(self, f): self.h.append(f); return self
    def __isub__(self, f): self.h.remove(f); return self
    def fire(self, *a):
        for f in list(self.h): f(None, *a)


class App:
    DocumentChanged = Event(); FailuresProcessing = Event()


class UIApp:
    DialogBoxShowing = Event()


class Doc:
    IsModifiable = False; IsReadOnly = False


class Changed:
    def GetTransactionNames(self): return ['建墙']
    def GetAddedElementIds(self): return [Id(11)]
    def GetModifiedElementIds(self): return []
    def GetDeletedElementIds(self): return []


class Group:
    def __init__(self, doc, name): pass
    def Start(self): log.append('start')
    def Assimilate(self): log.append('assimilate')
    def RollBack(self): log.append('rollback'); App.DocumentChanged.fire(Changed())


class DB:
    TransactionGroup = Group


def run_python(p):
    scope = {'params': p['args'], 'doc': Doc(), 'uidoc': None, 'uiapp': UIApp(), 'app': App(), 'DB': DB, 'UI': None, 'result': None}
    scope['params']['args'].setdefault('_', 0)
    out = io.StringIO()
    with contextlib.redirect_stdout(out):
        exec(compile(p['code'], '<thl>', 'exec'), scope)
    return {'result': json.loads(json.dumps(scope['result'], default=str)), 'stdout': out.getvalue(), 'stderr': ''}


def serve(conn):
    f = conn.makefile('rw', encoding='utf-8', newline='\n')
    for line in f:
        r = json.loads(line)
        m, p = r['method'], r['params']
        if r['token'] != TOKEN:
            resp = {'ok': False, 'error': {'code': -32004, 'message': 'token'}}
        elif m == 'ping':
            resp = {'ok': True, 'result': {'revitYear': '2025', 'docTitle': '测试', 'port': PORT, 'pid': os.getpid(), 'permission': 'Full'}}
        elif m == 'revit_run_python':
            resp = {'ok': True, 'result': run_python(p)}
        elif m == 'query_elements':
            resp = {'ok': True, 'result': {'got': p, 'big': 'x' * 90000}}
        elif m == 'export_view_image':
            resp = {'ok': True, 'result': {'imagePath': PNG}}
        elif m == 'create_walls':
            resp = {'ok': True, 'result': {'created': 1}, 'revitWarnings': ['墙重叠']}
        else:
            resp = {'ok': True, 'result': {}}
        resp['id'] = r['id']
        f.write(json.dumps(resp, ensure_ascii=False) + '\n'); f.flush()


home = tempfile.mkdtemp()
os.makedirs(os.path.join(home, 'Tianheluo'))
PNG = os.path.join(home, 'v.png'); open(PNG, 'wb').write(b'\x89PNG1234')
s = socket.socket(); s.bind(('127.0.0.1', 0)); s.listen(); PORT = s.getsockname()[1]
json.dump({'1': {'pid': os.getpid(), 'port': PORT, 'token': TOKEN}}, open(os.path.join(home, 'Tianheluo', 'mcp-instances.json'), 'w'))


def accept():
    while True:
        c, _ = s.accept()
        threading.Thread(target=serve, args=(c,), daemon=True).start()


threading.Thread(target=accept, daemon=True).start()
br = subprocess.Popen([sys.argv[1]], stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding='utf-8', env=dict(os.environ, THL_APPDATA=home))
n = 0


def rpc(method, params=None):
    global n
    n += 1
    br.stdin.write(json.dumps({'jsonrpc': '2.0', 'id': n, 'method': method, 'params': params or {}}, ensure_ascii=False) + '\n'); br.stdin.flush()
    return json.loads(br.stdout.readline())['result']


def call(name, **a):
    r = rpc('tools/call', {'name': name, 'arguments': a})
    t = r['content'][0]['text']
    try:
        t = json.loads(t)
    except ValueError:
        pass
    return r, t


assert rpc('initialize', {'protocolVersion': '2025-06-18'})['serverInfo']['name'] == 'thl-revit'
names = [t['name'] for t in rpc('tools/list')['tools']]
assert len(names) == len(set(names)) == 53, len(names)

_, t = call('revit_status')
assert t['connected'] and t['instances'][0]['main_thread_free'], t

r, t = call('revit_run_python', code="print('hi')\nresult = params['a'] + 1", args={'a': 1})
assert not r['isError'] and t['value'] == 2 and t['stdout'] == 'hi\n' and log == ['start', 'assimilate'], (t, log)

del log[:]
r, t = call('revit_run_python', code="x = 1\nraise ValueError('坏了')")
assert r['isError'] and t['line'] == 2 and '坏了' in t['error'] and t['rolled_back'] and log == ['start', 'rollback'], (t, log)
assert not t['changes'], t           # 回滚本身不能记成改动
assert not App.DocumentChanged.h and not UIApp.DialogBoxShowing.h and not App.FailuresProcessing.h

del log[:]
_, t = call('revit_run_python', code="result = 1", dry_run=True)
assert t['rolled_back'] and log == ['start', 'rollback'], (t, log)

# 长任务：先拿任务号，再取结果
_, t = call('revit_run_python', code="import time\ntime.sleep(2.5)\nresult = 'done'", wait_seconds=1)
assert t['job_id'] and t['status'] == '正在执行', t
r, _ = call('revit_job_cancel', job_id=t['job_id'])
assert r['isError']
_, t2 = call('revit_job_result', job_id=t['job_id'], wait_seconds=10)
assert t2['value'] == 'done', t2
assert not os.listdir(os.path.join(home, 'Tianheluo', 'bridge-jobs'))

r, t = call('revit_query_elements', category='墙', level_name='F1')
assert '已截断' in t, t[-200:]
oid = t.split('output_id="')[1].split('"')[0]
_, rest = call('revit_read_output', output_id=oid, offset=40000)
assert isinstance(rest, str) and rest.startswith('x')

r, t = call('revit_export_view_image')
assert r['content'][1]['type'] == 'image' and r['content'][1]['data'] == 'iVBORzEyMzQ=', r['content']
_, t = call('revit_create_walls', walls=[{}])
assert t['revitWarnings'] == ['墙重叠'], t
_, t = call('revit_list_levels')
assert t == {}, t
br.stdin.close()
br.wait(timeout=10)
print('OK')
