"""Offline checks. Uses synthetic threads and temporary files only."""
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import time,tempfile,json,uuid,os
from activity import Activity,_CHUNK,_OVERLAP
def ev(tag):
    return json.dumps({'timestamp':'2000-01-01T00:00:00Z','type':'event_msg','payload':{'type':tag}}).encode()+b'\n'
with tempfile.TemporaryDirectory() as tmp:
    home=Path(tmp)
    (home/'sessions').mkdir()
    tid=str(uuid.uuid4())
    p=home/'sessions'/(tid+'.jsonl')
    def start():
        a=Activity(home)
        a.bind({tid:('notLoaded',str(p))})
        return a
    def append(b):
        with p.open('ab') as f:f.write(b)
    p.write_bytes(ev('task_started'))
    append(b'x'*(18*1024*1024)+b'\n')
    a=start()
    assert a.snapshot()==[tid]
    print("PASS start beyond 18 MiB")
    assert a.snapshot()==[tid]
    append(ev('task_complete'))
    assert a.snapshot()==[]
    append(ev('turn_started'))
    assert a.snapshot()==[tid]
    append(ev('turn_aborted'))
    assert a.snapshot()==[]
    print("PASS incremental completion, restart, interruption")
    p.write_bytes(ev('task_started'))
    assert a.snapshot()==[tid]
    append(ev('task_failed')+b'x'*(9*1024*1024)+b'\n')
    assert not a.snapshot()
    print("PASS truncation and large append after failure")
    for offset in (0,1,30,85,120,383,384,512):
        p.write_bytes(ev('task_started')+b' '*20+b'\n'+ev('task_complete')+b'x'*(_CHUNK-offset))
        assert not start().snapshot()
    print("PASS cross-chunk event boundaries")
    p.write_bytes(b'{"type":"response_item","payload":{"text":"task_started"}}\n')
    a=start();assert not a.snapshot()
    append(ev('task_started')[:50])
    assert not a.snapshot()
    append(ev('task_started')[50:])
    assert a.snapshot()==[tid]
    os.utime(p,(time.time()-3700,)*2)
    assert a.snapshot()==[]
    print("PASS false matches, split append and stale file")

from worker import side_chats,focus_target
import uuid
p,c,d=[str(uuid.uuid4()) for _ in range(3)]
rows={p:{'title':'main'}}
class Mock:
 def __init__(self,items):self.items=items
 def call(self,m,o):
  assert m=='thread/list' and o['useStateDbOnly'] and not o['archived']
  n=int(o['cursor'] or 0)
  return {'data':self.items[n:n+1],'nextCursor':str(n+1) if n+1<len(self.items) else None}
items=[dict(id=c,name='side',attachedToThreadId=p),dict(id=d,name='other',forkedFromId=p)]
assert side_chats(Mock(items),p)==[dict(id=c,name='side')]
assert focus_target(Mock(items),rows,'side')['selectedSide']==c
assert focus_target(Mock(items),rows,'main')['target']==p
assert not focus_target(Mock(items),rows,'')
assert not focus_target(Mock(items),rows,'missing')
items[1].update(name='side')
assert not focus_target(Mock(items),rows,'side')
items[0].update(name='main')
assert not focus_target(Mock(items),rows,'main')
print("PASS 7 indexed search and paginated side checks including ambiguous titles")
from worker import side_anchor
def make(q,stamp,answer=''):
    return dict(id=str(stamp),status="completed",startedAt=stamp,items=[dict(type='userMessage',content=[dict(type='text',text=q)]),dict(type='agentMessage',text=answer)])
def ref(txt):
    return '\n# Selected text:\n\n## Selection 1\n'+txt+'\n\n## My request:\n解释'
class API:
    def __init__(self,b):
        self.b=b
        self.a=[make('问题1',1,'很长很长的内容，较早的一段引用'),make('问题2',3,'目标 **Alpha** 的位置'),make('问题3',9,'目标 Alpha 的位置')]
    def call(self,m,o):
        if m=='thread/read':return {'thread':{'createdAt':4}}
        assert m=='thread/turns/list' and o['itemsView']=='summary'
        data=self.a if o['threadId']==p else self.b
        if o['sortDirection']=='desc':data=data[::-1]
        cursor=int(o['cursor'] or 0)
        return dict(data=data[cursor:cursor+1],nextCursor=str(cursor+1) if cursor+1<len(data) else None)
m=side_anchor(API([make(ref('较早的一段引用'),2),make(ref('目标 Alpha 的位置'),5),make('普通追问',12)]),p,c)
assert m['turn']==2 and m['exact'] and m['anchor']=='目标alpha的位置' and m['beforeAnchor'] and m['afterAnchor']
m=side_anchor(API([]),p,c)
assert m['turn']==2 and not m['exact'] and not m['anchor']
m=side_anchor(API([make(ref('目标 Alpha 的位置'),12)]),p,c)
assert m['turn']==3 and not m['exact'] and not m['anchor']
m=side_anchor(API([make(ref('未找到'),4)]),p,c)
assert m['turn']==2 and not m['exact']
m=side_anchor(API([make(ref('问题2\n\n## Selection 2\n目标 Alpha 的位置'),12)]),p,c)
assert m['turn']==2 and m['exact']
api=API([]);api.a=[]
assert side_anchor(api,p,c)=={}
api=API([make(ref("目标 Alpha 的位置"),5)])
api.a[1]=make("问题2",3,"目标 Alpha 的位置，目标 Alpha 的位置")
m=side_anchor(api,p,c)
assert m["turn"]==2 and m["exact"] and m["repeated"]
print('PASS 7 pair cases: newest selection, future/repeated text, missing, empty, multi-selection, no parent messages')
