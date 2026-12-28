"""Local desktop task activity, read-only. Keep only file offsets and lifecycle flags."""
import re
import time
from pathlib import Path

# Match an event envelope anchored to a line, never text embedded in a chat message.
_BOUNDARY=re.compile(rb'\n\{[^\n]{0,180}?"type"\s*:\s*"event_msg"\s*,\s*"payload"\s*:\s*\{\s*"type"\s*:\s*"(task_started|turn_started|task_complete|turn_complete|turn_aborted|task_failed|turn_failed)"')
_CHUNK=256*1024
_OVERLAP=384
_IDLE=3600

class Activity:
    def __init__(self,home):
        self.root=(Path(home)/'sessions').resolve()
        self.cache={}
        self.paths={}
        self.direct=set()

    def bind(self,threads):
        paths={}
        direct=set()
        for tid,(status,path) in threads.items():
            if status=='active':
                direct.add(tid)
            elif status in ('notLoaded',None) and path:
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
        self.direct=direct
        valid=set(paths.values())
        self.cache={p:v for p,v in self.cache.items() if p in valid}

    def snapshot(self):
        result=self.direct.copy()
        now=time.time()
        for tid,path in self.paths.items():
            try:
                stat=path.stat()
                if stat.st_mtime<now-_IDLE:continue
                size=stat.st_size
                old,stamp,active=self.cache.get(path,(0,0,False))
                if (size,stat.st_mtime_ns)!=(old,stamp):
                    if size<=old:old,active=0,False
                    active=self.read_delta(path,size,old,active)
                    self.cache[path]=(size,stat.st_mtime_ns,active)
                if active:result.add(tid)
            except OSError:continue
        return sorted(result)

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
