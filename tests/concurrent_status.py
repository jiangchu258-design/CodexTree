import json,tempfile,sys,time,queue,threading,sqlite3,uuid
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import worker
from activity import Activity
from unittest.mock import patch
from types import SimpleNamespace

def test(home):
    now=int(time.time())
    one,two=[str(uuid.uuid4()) for _ in range(2)]
    (home/'sessions').mkdir()
    db=sqlite3.connect(home/'thread_history_1.sqlite',check_same_thread=False)
    db.execute("create table thread_turns(thread_id,rollout_ordinal,status,started_at,completed_at)")
    def turn(t,seq,start,end=None):
        db.execute("insert into thread_turns values(?,?,?,?,?)",
                   (t,seq,'inProgress' if end is None else 'completed',start,end))
        db.commit()
    turn(one,1,now-5100)
    turn(two,1,now-60)
    a=Activity(home)
    activity={t:('notLoaded',None) for t in (one,two)}
    a.bind(activity)
    assert a.snapshot()==[two]
    a.updated={one:now-3,two:now-1}
    assert set(a.snapshot())==set(activity)
    print('PASS fresh progress of 85-minute task plus newer task, without a fresh mtime')
    def catalog(api,cache,archives,native_cache,inputs,unread,**kw):
        inputs.update(activity)
        return {t:dict(id=t,title='test',project='project:unassigned',native='demo',updated=now,archived=False) for t in activity},0
    q=queue.Queue()
    def pulse():
        for _ in range(30):
            item=q.get(timeout=8)
            if 'error' in item:raise ValueError(item['error'])
            if 'running' in item:return set(item['running']),item.get('finished')
        raise ValueError('no pulse')
    def commands():
        assert pulse()==(set(activity),[])
        yield 'badge-on'
        assert pulse()==(set(activity),[])
        turn(one,2,now-5100,now)
        yield 'badge-off'
        assert pulse()==({two},[one])
        yield 'badge-on'
        assert pulse()==({two},[])
        turn(two,2,now-60,now)
        yield 'badge-off'
        assert pulse()==(set(),[two])
        commands.ok=True
    commands.ok=False
    rpc=SimpleNamespace(info=dict(codexHome=str(home)),close=lambda:None)
    with patch.object(worker,'RPC',return_value=rpc),patch.object(worker,'catalog',catalog),\
         patch.object(worker,'send',side_effect=lambda **kw:q.put(kw)),patch.object(worker,'native_projects',return_value=None),\
         patch.object(worker,'side_snapshot',return_value=None),patch.object(sys,'stdin',commands()),patch.object(sys,'argv',['worker.py','fixture']):
        worker.main()
    assert commands.ok
    print("PASS compact/full worker 2 -> 2 -> 1 -> 1 -> 0 correct IDs, no duplicate alerts")
    db.close()
with tempfile.TemporaryDirectory(dir='.') as tmp:
    test(Path(tmp).resolve())
