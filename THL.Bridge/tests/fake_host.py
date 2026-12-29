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


import types
System = types.ModuleType('System'); Coll = types.ModuleType('System.Collections'); Gen = types.ModuleType('System.Collections.Generic')


class _List:
    def __class_getitem__(cls, _): return lambda: type('L', (list,), {'Add': list.append})()


Gen.List = _List
sys.modules.update({'System': System, 'System.Collections': Coll, 'System.Collections.Generic': Gen})


class View:
    CanBePrinted = True; Id = Id(5)


class Options:
    def SetViewsAndSheets(self, ids): pass


import itertools
shot_no = itertools.count()
Doc.ActiveView = View()
Doc.ExportImage = lambda self, o: open(o.FilePath + ' - F1.png', 'wb').write(b'\x89PNG' + str(next(shot_no)).encode())


class Group:
    def __init__(self, doc, name): pass
    def Start(self): log.append('start')
    def Assimilate(self): log.append('assimilate')
    def RollBack(self): log.append('rollback'); App.DocumentChanged.fire(Changed())


class DB:
    TransactionGroup = Group
    ImageExportOptions = Options
    ElementId = Id
    ExportRange = types.SimpleNamespace(SetOfViews=1)
    ZoomFitType = types.SimpleNamespace(FitToPage=1)
    ImageFileType = types.SimpleNamespace(PNG=1)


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
        elif m == 'query_elements' and p.get('category') == '墙':
            resp = {'ok': True, 'result': {'got': p, 'big': 'x' * 90000}}
        elif m == 'query_elements':
            n = 3 if p.get('category') == '门' else 100
            resp = {'ok': True, 'result': {'totalMatched': n, 'got': p, 'elements': [{'id': i, 'category': 'C', 'family': 'F', 'type': 'T%d' % (i % 2), 'level': 'F1'} for i in range(n)]}}
        elif m == 'export_view_image':
            resp = {'ok': True, 'result': {'imagePath': PNG}}
        elif m == 'create_walls':
            resp = {'ok': True, 'result': {'created': 1}, 'revitWarnings': ['墙重叠']}
        else:
            resp = {'ok': True, 'result': {}}
        if m == 'revit_run_python' and 'drop-me' in p['args']['code']:
            return conn.shutdown(socket.SHUT_RDWR)     # 脚本跑完了但回复丢了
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

# 试运行带改前改后两张图
del log[:]
r, t = call('revit_run_python', code="result = 1", dry_run=True)
assert [c['type'] for c in r['content']] == ['text', 'text', 'image', 'text', 'image'] and r['content'][2]['data'] != r['content'][4]['data'] and 'preview' not in t, r['content']

# 端口回复丢了：从结果文件拿回来
_, t = call('revit_run_python', code="result = 'kept'  # drop-me")
assert t['value'] == 'kept', t

# 给过任务号的任务做完后，跟着下一次回复带回
_, t = call('revit_run_python', code="import time\ntime.sleep(2)\nresult = 'later'", wait_seconds=0)
time.sleep(3)
r, _ = call('revit_list_levels')
assert len(r['content']) == 3 and t['job_id'] in r['content'][1]['text'] and '"later"' in r['content'][2]['text'], r['content']
assert not os.listdir(os.path.join(home, 'Tianheluo', 'bridge-jobs')), os.listdir(os.path.join(home, 'Tianheluo', 'bridge-jobs'))

# 连接器没记着的任务号，也能从结果文件取
open(os.path.join(home, 'Tianheluo', 'bridge-jobs', 's1-9.result'), 'w').write('{"ok": true, "value": 7, "elapsed_ms": 1}')
_, t = call('revit_job_result', job_id='s1-9')
assert t['value'] == 7, t

# 构件多时给汇总，少时照旧给明细
_, t = call('revit_query_elements', category='梁')
assert t['totalMatched'] == 100 and len(t['groups']) == 2 and t['groups'][0]['count'] == 50, t
_, t = call('revit_query_elements', category='门')
assert t['got']['includeGeometry'] is True and len(t['elements']) == 3, t
_, t = call('revit_query_elements', category='梁', detail='full')
assert len(t['elements']) == 100, t

r, t = call('revit_query_elements', category='墙', level_name='F1', limit=50)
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
