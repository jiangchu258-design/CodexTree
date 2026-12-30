"""Adapted from CodexTree-Windows. Local stdio only."""
import json, os, queue, subprocess, sys, threading, time, uuid
from pathlib import Path

class RPC:
    def __init__(self, cmd):
        self.proc=subprocess.Popen(cmd,cwd=Path.home(),stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,bufsize=-1,creationflags=subprocess.CREATE_NO_WINDOW)
        self.q=queue.Queue()
        self.seq=0
        threading.Thread(target=self.pump,daemon=True).start()
        try:
            self.info=self.call('initialize',{'clientInfo':{'name':'codextree','title':'CodexTree','version':'0.4.0'},'capabilities':{'experimentalApi':True}})
            self.write({'method':'initialized'})
        except Exception:
            self.close()
            raise
    def close(self):
        if self.proc.poll() is None:
            self.proc.stdin.close()
            try: self.proc.wait(timeout=2)
            except subprocess.TimeoutExpired: self.proc.terminate()
    def pump(self):
        try:
            for line in self.proc.stdout:
                try: obj=json.loads(line)
                except ValueError: continue
                if not isinstance(obj,dict): continue
                if 'id' in obj: self.q.put(obj)
        finally: self.q.put(None)
    def write(self,obj):
        self.proc.stdin.write((json.dumps(obj,ensure_ascii=False)+'\n').encode())
        self.proc.stdin.flush()
    def receive(self,end):
        try: obj=self.q.get(timeout=max(0,end-time.monotonic()))
        except queue.Empty: raise TimeoutError('Codex 响应超时，请在本地会话列表核对结果后再试。')
        if obj is None: raise RuntimeError('Codex 进程已关闭，请检查 CLI 版本和配置，再重新连接。')
        if 'method' in obj and 'id' in obj:
            self.write({'id':obj['id'],'error':{'code':-32601,'message':'CodexTree does not grant approvals or handle tool requests.'}})
        return obj
    def call(self,method,params):
        if method not in ('initialize','thread/list','thread/read','thread/turns/list','project/list','project/read','project/update','thread/metadata/update','thread/archive','thread/unarchive','thread/name/set','thread/readState/update'): raise ValueError(method)
        self.seq+=1
        self.write({'id':self.seq,'method':method,'params':params})
        end=time.monotonic()+20
        while True:
            m=self.receive(end)
            if 'method' in m or m.get('id')!=self.seq: continue
            if m.get('error'): raise RuntimeError(m['error'].get('message','Codex 请求失败'))
            return m['result']
    def turns(self,tid):
        out=[]
        cursor=None
        while True:
            page=self.call('thread/turns/list',{'threadId':tid,'sortDirection':'asc','itemsView':'full','limit':20,'cursor':cursor})
            out.extend(compact(t) for t in page['data'])
            cursor=page.get('nextCursor')
            if not cursor: return out
def compact(t):
    q,a=[],[]
    for i in t.get('items',[]):
        if i.get('type')=='userMessage':
            q.extend(c['text'] for c in i.get('content',[]) if c.get('type')=='text')
        if i.get('type')=='agentMessage' and i.get('text'): a.append(i['text'])
    return {'id':t['id'],'q':'\n'.join(q) or '附件或非文本输入','a':'\n\n'.join(a),'status':t['status']}


def compare(a,b):
    common=0
    for x,y in zip(a,b):
        if not x.get('id') or x['id']!=y.get('id'): break
        common+=1
    return common

def open_native(tid):
    if str(uuid.UUID(tid))!=tid.lower(): raise ValueError('无法确认本地会话 ID。')
    if os.name!='nt': raise RuntimeError('此处只支持在 Windows 调用 Codex，其他系统请使用下方会话链接。')
    os.startfile('codex://threads/'+tid)
    return {'ok':True}
