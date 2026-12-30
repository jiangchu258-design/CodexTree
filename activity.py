"""Local desktop task activity, read-only. Keep only file offsets and lifecycle flags."""
import re, json, sys, sqlite3
from contextlib import closing
from datetime import datetime
import time
from pathlib import Path

# Match an event envelope anchored to a line, never text embedded in a chat message.
_BOUNDARY=re.compile(rb'\n\{[^\n]{0,180}?"type"\s*:\s*"event_msg"\s*,\s*"payload"\s*:\s*\{\s*"type"\s*:\s*"(task_started|turn_started|task_complete|turn_complete|turn_aborted|task_failed|turn_failed)"')
_CHUNK=256*1024
_OVERLAP=384
_IDLE=3600

class LogChanges:
    """Windows change signal for the whole sessions tree, with periodic reconciliation."""
    def __init__(self,root):
        self.handle=None
        self.next_full=0
        if sys.platform!='win32':return
        import ctypes as c
        from ctypes import wintypes as w
        k=c.WinDLL('kernel32',use_last_error=True)
        first=k.FindFirstChangeNotificationW
        first.restype=w.HANDLE
        first.argtypes=[w.LPCWSTR,w.BOOL,w.DWORD]
        self.wait=k.WaitForSingleObject
        self.wait.argtypes=[w.HANDLE,w.DWORD]
        self.wait.restype=w.DWORD
        self.rearm=k.FindNextChangeNotification
        self.rearm.argtypes=[w.HANDLE]
        self.release=k.FindCloseChangeNotification
        self.release.argtypes=[w.HANDLE]
        handle=first(str(root),True,1|2|8|16)
        if handle and handle!=w.HANDLE(-1).value:self.handle=handle

    def due(self,now,dirty):
        if self.handle is None:return True
        status=self.wait(self.handle,0)
        if status==0:
            if not self.rearm(self.handle):self.close()
        elif status!=258:self.close()
        if dirty or status!=258 or now>=self.next_full:
            self.next_full=now+5
            return True
        return False

    def close(self):
        if self.handle is not None:
            self.release(self.handle)
            self.handle=None

class Activity:
    def __init__(self,home):
        self.root=(Path(home)/'sessions').resolve()
        self.history=Path(home)/'thread_history_1.sqlite'
        self.monitored=set()
        self.updated={}
        self.tail_times={}
        self.ended={}
        self.cache={}
        self.paths={}
        self.direct=set()
        self.details={};self.offsets={};self.flags={}
        self.waiting={};self.started={};self.finished=[]

    def bind(self,threads):
        paths={}
        direct=set()
        self.flags={}
        for tid,(status,path) in threads.items():
            if isinstance(status,dict):
                flags=status.get('activeFlags') or []
                status=status.get('type')
                if 'waitingOnApproval' in flags:self.flags[tid]='approval'
                elif 'waitingOnUserInput' in flags:self.flags[tid]='reply'
            if status=='active':
                direct.add(tid)
            if status in ('notLoaded','active',None) and path:
                try:
                    # The app server also stores extended Windows drive paths.
                    # Normalize the drive prefix before resolving and checking containment.
                    raw=str(path)
                    if raw.startswith('\\\\?\\') and raw[5:7]==':\\':raw=raw[4:]
                    p=Path(raw).resolve()
                    if p.is_relative_to(self.root) and p.suffix=='.jsonl' and tid in p.name:
                        paths[tid]=p
                except (OSError,ValueError,RuntimeError):pass
        self.paths=paths
        self.monitored=set(threads)
        self.ended={k:v for k,v in self.ended.items() if k in threads}
        self.direct=direct
        valid=set(paths.values())
        self.offsets={p:v for p,v in self.offsets.items() if p in valid}
        self.details={t:v for t,v in self.details.items() if t in threads}
        self.cache={p:v for p,v in self.cache.items() if p in valid}
        self.tail_times={p:v for p,v in self.tail_times.items() if p in valid}

    def latest_turns(self,now):
        # Optional local projection: one indexed lookup per tracked conversation.
        # Prior turns may still say inProgress after an interruption. Only trust the last row.
        if not self.monitored:return {}
        recent={}
        try:
            if not self.history.is_file():return {}
            with closing(sqlite3.connect(self.history.as_uri()+'?mode=ro',uri=True,timeout=.05)) as db:
                db.execute('PRAGMA query_only=ON')
                db.execute('BEGIN')
                for tid in self.monitored:
                    row=db.execute('SELECT status,started_at,completed_at FROM thread_turns '
                                   'WHERE thread_id=? ORDER BY rollout_ordinal DESC LIMIT 1',(tid,)).fetchone()
                    if not row:continue
                    state,start,end=row
                    if not isinstance(start,(int,float)) or start>now+60:continue
                    # A long-running turn may have started hours ago. Only extend the freshness
                    # window for that same thread when Codex still reports recent activity.
                    updated=self.updated.get(tid,0)
                    recent_update=isinstance(updated,(int,float)) and now-_IDLE<=updated<=now+60
                    if state=='inProgress' and end is None and (start>=now-_IDLE or recent_update):
                        recent[tid]=(state,int(start))
                    elif state in ('completed','failed','interrupted') and isinstance(end,(int,float)) and now-_IDLE<=end<=now+60:
                        recent[tid]=(state,int(start))
        except (sqlite3.Error,OSError,ValueError,OverflowError):
            return {}
        return recent

    def last_event(self,path,stat):
        # Windows may keep an old LastWriteTime for the lifetime of a writer.
        # Read only the timestamp prefix of recent records, once per changed stale file.
        signature=(stat.st_size,stat.st_mtime_ns)
        prev=self.tail_times.get(path)
        if prev and prev[0]==signature:return prev[1]
        with path.open('rb') as f:
            offset=max(0,stat.st_size-16384)
            f.seek(offset)
            tail=f.read(stat.st_size-offset)
        stamp=0
        for line in reversed(tail.splitlines()[1 if offset else 0:]):
            match=re.match(rb'^\{\s*"timestamp"\s*:\s*"([^"]{10,48})"',line[:90])
            if match:
                try:
                    stamp=datetime.fromisoformat(match[1].decode('ascii').replace('Z','+00:00')).timestamp()
                    break
                except (ValueError,OverflowError,OSError):pass
        self.tail_times[path]=(signature,stamp)
        return stamp

    def busy_for_archive(self):
        # An archive preflight must not ignore a started task just because its
        # log line has not received the final newline or it has been quiet.
        if self.direct or any(state=="inProgress" for state,_ in self.latest_turns(time.time()).values()):return True
        for path in self.paths.values():
            if path.is_file() and self.read_delta(path,path.stat().st_size,0,False):
                return True
        return False

    def finish(self,tid,start,completed,notify):
        # The status index and the event stream can publish the same terminal event in either order.
        if start and self.ended.get(tid)==start:return
        if start:self.ended[tid]=start
        if completed and notify and tid not in self.finished:self.finished.append(tid)

    def snapshot(self):
        previous=self.started
        result=self.direct.copy()
        self.waiting=dict(self.flags)
        self.started={}
        self.finished=[]
        now=time.time()
        turns=self.latest_turns(now)
        for tid,path in self.paths.items():
            try:
                stat=path.stat()
                if stat.st_mtime<now-_IDLE and tid not in turns:
                    if not now-_IDLE<=self.last_event(path,stat)<=now+60:continue
                size=stat.st_size
                old,stamp,active=self.cache.get(path,(0,0,False))
                if (size,stat.st_mtime_ns)!=(old,stamp):
                    if size<=old:old,active=0,False
                    active=self.update(path,tid,size,old,active)
                    self.cache[path]=(size,stat.st_mtime_ns,active)
                if active:
                    start,pending=self.details.get(tid,(0,{}))
                    if start and self.ended.get(tid)==start:continue
                    result.add(tid)
                    if start:self.started[tid]=start
                    if pending and tid not in self.flags:
                        self.waiting[tid]='approval' if 'approval' in pending.values() else 'reply'
            except OSError:continue
        # Recover a live turn when a log is unavailable, truncated or not flushed yet.
        # Never replay completions on startup, or turn an interruption into a success.
        for tid,(state,start) in turns.items():
            if tid in self.direct:continue
            if state=='inProgress':
                if tid not in result and self.ended.get(tid)!=start:
                    result.add(tid)
                    self.started[tid]=start
                continue
            if self.started.get(tid)==start:
                result.discard(tid)
                self.started.pop(tid,None)
            if previous.get(tid)==start:
                self.finish(tid,start,state=='completed',True)
        self.waiting={k:v for k,v in self.waiting.items() if k in result}
        return sorted(result)

    def update(self,path,tid,size,old,active):
        # Cold reads seek back to one boundary. Warm reads process only newly completed lines.
        start,pending=self.details.get(tid,(0,{})) if old else (0,{})
        with path.open('rb') as src:
            if not old:
                end=size
                while end:
                    offset=max(0,end-_CHUNK)
                    src.seek(offset)
                    data=src.read(end-offset)
                    if not offset:data=b'\n'+data
                    last=None
                    for m in _BOUNDARY.finditer(data):last=m
                    if last:
                        if last[1] not in (b'task_started',b'turn_started'):
                            self.details.pop(tid,None);self.offsets[path]=size
                            return False
                        src.seek(offset+last.start()+(1 if offset else 0))
                        break
                    if not offset:
                        self.offsets[path]=size
                        return False
                    end=offset+_OVERLAP
            else:src.seek(min(old,self.offsets.get(path,old)))
            while src.tell()<size:
                pos=src.tell()
                raw=src.readline(min(size-pos,_CHUNK))
                if not raw:break
                if not raw.endswith(b'\n'):
                    first=raw
                    while src.tell()<size and not raw.endswith(b'\n'):
                        raw=src.readline(min(size-src.tell(),_CHUNK))
                    if not raw.endswith(b'\n'):src.seek(pos);break
                    # Skip oversized tool payloads without retaining message contents.
                    boundary=_BOUNDARY.match(b'\n'+first[:384])
                    if not boundary:continue
                    raw=json.dumps({'type':'event_msg','payload':{'type':boundary[1].decode()}}).encode()
                header=raw[:350]
                if b'"event_msg"' in header:
                    if not any(k in header for k in (b'task_',b'turn_',b'approval',b'request_',b'command_end',b'patch_apply_end')):continue
                elif not (b'"response_item"' in header and
                    (b'request_user_input' in raw or b'send_user_message_question_reply' in raw or
                     (pending and b'function_call_output' in header))):continue
                try:obj=json.loads(raw)
                except (ValueError,UnicodeError):continue
                if not isinstance(obj,dict):continue
                x=obj.get('payload')
                if not isinstance(x,dict):continue
                typ=x.get('type')
                if obj.get('type')=='event_msg':
                    if typ in ('task_started','turn_started'):
                        active=True; pending={}
                        self.ended.pop(tid,None)
                        try:start=int(x.get('started_at') or datetime.fromisoformat(obj['timestamp'].replace('Z','+00:00')).timestamp())
                        except (ValueError,TypeError,KeyError,AttributeError,OverflowError,OSError):start=0
                    elif typ in ('task_complete','turn_complete','turn_aborted','task_failed','turn_failed'):
                        self.finish(tid,start,typ in ('task_complete','turn_complete'),bool(old and active))
                        active=False;start=0;pending={}
                    elif active and typ in ('exec_approval_request','apply_patch_approval_request','request_permissions','request_user_input'):
                        key=x.get('call_id') or x.get('id')
                        if isinstance(key,str):pending[key]='reply' if typ=='request_user_input' else 'approval'
                    elif typ in ('approval_response','exec_command_end','patch_apply_end','request_user_input_response'):
                        pending.pop(x.get('call_id') or x.get('id'),None)
                elif active and obj.get('type')=='response_item':
                    key=x.get('call_id')
                    if typ=='function_call' and isinstance(key,str) and x.get('name') in ('request_user_input','request_user_input_async'):
                        pending[key]='async' if x['name'].endswith('_async') else 'reply'
                    elif typ=='function_call_output' and key in pending:
                        if pending[key]!='async' or not re.search(r'"accepted"\s*:\s*true',str(x.get('output',''))):
                            pending.pop(key,None)
                    elif typ=='message' and x.get('role')=='user' and b'send_user_message_question_reply' in raw:
                        for k in list(pending):
                            if k.encode() in raw:pending.pop(k,None)
            self.offsets[path]=src.tell()
        self.details[tid]=(start,pending)
        return active

    @staticmethod
    def read_delta(path,size,old,active):
        # A single tool-heavy turn can span many MiB. On cold start search
        # backward to the last boundary; on append only scan the added bytes.
        floor=max(0,old-_OVERLAP)
        with path.open('rb') as src:
            end=size
            while end>floor:
                start=max(floor,end-_CHUNK)
                src.seek(start)
                data=src.read(end-start)
                if not start:data=b'\n'+data
                last=None
                for match in _BOUNDARY.finditer(data):last=match.group(1)
                if last:return last in (b'task_started',b'turn_started')
                if start==floor:break
                end=start+_OVERLAP
        return active
