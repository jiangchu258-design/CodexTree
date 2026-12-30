"""Exercise single-thread archive guards without opening real conversations."""
import sys
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import tempfile,json,base64,uuid
from changes import execute,Refused,DesktopArchive,archive_state
def check(test):
    class Mock:
        info={'codexHome':home}
        attempts=0
        def call(self,method,p):
            assert p['threadId']==key
            if method=='thread/read':
                t=dict(id=key,name='Fixture',path=str(log),status=dict(type='active' if test=='running' else 'notLoaded'))
                if self.attempts and test=='changed':t['name']='renamed'
                if self.attempts and test=='archived':t['path']=str(home/'archived_sessions'/log.name)
                return dict(thread=t)
            assert method=='thread/archive'
            self.attempts+=1
            if test=='timeout':raise TimeoutError()
            if test=='unknown':raise RuntimeError('unknown')
            if test=='wrongId':raise RuntimeError('thread '+str(uuid.uuid4())+' already has an active writer')
            if test in ('archived','ambiguousResult'):return {}
            raise RuntimeError('thread '+key+' already has an active writer')
    api=Mock()
    row=dict(archived=False,title='Fixture')
    rows={key:row}
    if test=='duplicate':rows['second']=row
    text='{"type":"event_msg","payload":{"type":"task_started"}}' if test=='partial' else ''
    log.write_text(text)
    req=dict(id=key,action="archive",archiveToken='' if test=='noToken' else 'token',expectedName='Fixture')
    try:
        result=execute(api,base64.b64encode(json.dumps(req).encode()),rows,None)
        assert test=='archived' and result=='已归档'
    except DesktopArchive as ex:
        assert test=='busy' and ex.key==key and ex.token=='token' and ex.title=='Fixture'
    except (TimeoutError,Refused):
        assert test not in ('busy','archived')
    assert api.attempts==(0 if test in ('running','partial') else 1)
    print('PASS',test)
with tempfile.TemporaryDirectory() as tmp:
    home=Path(tmp).resolve()
    key=str(uuid.uuid4());log=home/'sessions'/('rollout-'+key+'.jsonl')
    log.parent.mkdir()
    for case in 'busy running duplicate changed noToken unknown wrongId partial timeout archived ambiguousResult'.split():
        check(case)
