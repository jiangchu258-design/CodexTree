"""CodexTree local worker. Only stdout and stdin are connected to our desktop UI."""
from rpc import RPC, compare, open_native, compact
from activity import Activity, LogChanges
from project_archive import archive_batch
from changes import execute, Refused, DesktopArchive, archive_state, apply_names, project_labels
import base64, json, queue, sqlite3, sys, threading, time, uuid, re, unicodedata
from contextlib import closing
from pathlib import Path

def send(**data):
    print(json.dumps(data,ensure_ascii=True,separators=(',',':')),flush=True)

def identity(value):
    try: return str(uuid.UUID(value)) if isinstance(value,str) else ''
    except ValueError: return ''

def native_projects(home):
    """Read only project metadata from one consistent desktop settings snapshot."""
    file=(Path(home)/'.codex-global-state.sqlite').resolve()
    keys=('local-projects','project-order','thread-project-assignments',
          'projectless-thread-ids','app-server-project-id-by-legacy-project-id-by-host')
    with closing(sqlite3.connect(file.as_uri()+'?mode=ro',uri=True,timeout=0.5)) as db:
        db.execute('PRAGMA query_only=ON')
        data={k:json.loads(v) for k,v in db.execute(
            "SELECT key,value FROM settings WHERE scope='global' AND key IN (?,?,?,?,?)",keys)}
    projects=data['local-projects']
    order=dict.fromkeys(data.get('project-order',[])+list(projects))
    groups=[dict(id='project:'+pid,name=projects[pid].get('name') or '未命名项目')
            for pid in order if pid in projects]
    assignments={tid:p['projectId'] for tid,p in data['thread-project-assignments'].items()
                 if p.get('projectKind')=='local' and p.get('projectId') in projects}
    aliases={pid:pid for pid in projects}
    for host,mapping in data.get(keys[4],{}).items():
        if host.startswith('local:') and isinstance(mapping,dict):
            aliases.update({native:pid for pid,native in mapping.items()
                            if pid in projects and isinstance(native,str)})
    return groups,assignments,set(data.get('projectless-thread-ids',[])),aliases

def group_rows(rows,snapshot):
    groups,assignments,unassigned,aliases=snapshot
    loose=False
    for tid,row in rows.items():
        native=row.pop('native',None)
        pid=aliases.get(native) or assignments.get(tid)
        if (tid in unassigned and not native) or not pid:
            row['project']='project:unassigned'
            if not row['title']:row['name']=row['name'][:60]
            loose=True
        else:
            row['project']='project:'+pid
    return groups+([dict(id='project:unassigned',name='未归属项目')] if loose else [])

def catalog(api, cache, archives=False,native_cache=None,activity=None,unread=None,badge_only=False,revisions=None,fast=False):
    rows={}
    failures=0
    for archived in ([False,True] if archives else [False]):
        cursor=None
        seen=set()
        while True:
            page=api.call('thread/list',dict(limit=100,sortKey='updated_at',
                          modelProviders=[],archived=archived,cursor=cursor,**({'useStateDbOnly':True} if fast else {})))
            # The receipt belongs to this list page, not to each thread payload.
            receipts=page.get('readStates') or {}
            for t in page['data']:
                tid=identity(t['id'])
                if not tid or tid in rows or t.get('ephemeral'): continue
                if unread is not None and not archived:
                    receipt=receipts.get(t['id'])
                    if revisions is not None and isinstance(receipt,dict) and receipt.get('revision'):
                        revisions[tid]=receipt['revision']
                    if isinstance(receipt,dict) and receipt.get('firstUnread') is not None:
                        unread.add(tid)
                if badge_only:continue
                if activity is not None and not archived:
                    activity[tid]=(t.get('status') or {},t.get('path'))
                parent=identity(t.get('forkedFromId'))
                if not parent and tid not in cache:
                    try:
                        meta=api.call('thread/read',{'threadId':tid,'includeTurns':False})['thread']
                        parent=identity(meta.get('forkedFromId'))
                        if native_cache is not None:native_cache[tid]=meta.get('projectId')
                        if parent or time.time()-t.get('createdAt',0)>60: cache[tid]=parent
                    except RuntimeError:
                        failures+=1
                parent=parent or cache.get(tid,'')
                title=(t.get('name') or '').strip()
                name=title or ' '.join((t.get('preview') or '').split())[:1024] or '未命名会话'
                rows[tid]=dict(id=tid,native=t.get('projectId'),name=name,title=title,parent=parent,
                               updated=t.get('updatedAt') or 0,archived=archived)
            cursor=page.get('nextCursor')
            if not cursor: break
            if cursor in seen: raise RuntimeError('pagination')
            seen.add(cursor)
    # Include readable ancestors outside the visible set, e.g. an archived root.
    pending={r['parent'] for r in rows.values() if r['parent']}
    while pending:
        tid=pending.pop()
        if tid in rows: continue
        try: t=api.call('thread/read',dict(threadId=tid,includeTurns=False))['thread']
        except RuntimeError:
            failures+=1
            continue
        parent=identity(t.get('forkedFromId'))
        title=(t.get('name') or '').strip()
        rows[tid]=dict(id=tid,native=t.get('projectId'),name=title or '历史父会话',title=title,
                       parent=parent,updated=t.get('updatedAt') or 0,archived=True)
        if parent: pending.add(parent)
    return rows,failures

def indexed_threads(api, **filters):
    cursor=None
    seen=set()
    while True:
        page=api.call('thread/list',dict(limit=100,sortKey='updated_at',modelProviders=[],
                      archived=False,useStateDbOnly=True,cursor=cursor,**filters))
        for item in page['data']:
            if not item.get('ephemeral') and identity(item.get('id')):
                yield item
        cursor=page.get('nextCursor')
        if not cursor:return
        if cursor in seen:raise RuntimeError('pagination')
        seen.add(cursor)

def side_snapshot(home,rows,activity,titles=None):
    # Count, parent links, paths and unread flags share a read-only snapshot.
    # No message text, previews or receipt payloads are selected.
    try:
        path=(Path(home)/'state_5.sqlite').resolve()
        with closing(sqlite3.connect(path.as_uri()+'?mode=ro',uri=True,timeout=0.15)) as db:
            db.execute('PRAGMA query_only=ON')
            fields="SELECT t.id,t.attached_thread_parent_id,t.rollout_path,"+("coalesce(nullif(t.name,''),t.title)," if titles is not None else "")
            where=" WHERE t.attached_thread_parent_id IS NOT NULL AND t.archived=0"
            try:
                items=db.execute(fields+"r.first_unread_turn IS NOT NULL FROM threads t "
                                 "LEFT JOIN thread_read_receipts r ON r.thread_id=t.id"+where).fetchall()
            except sqlite3.OperationalError:
                # Older versions may lack receipts. Keep counts and activity usable.
                items=db.execute(fields+"0 FROM threads t"+where).fetchall()
    except (sqlite3.Error,OSError,ValueError):
        return None
    parents={}
    unread=[]
    for row in rows.values():row['sideCount']=0
    for record in items:
        child,parent,filename,pending=record[0],record[1],record[2],record[-1]
        tid=identity(child)
        if not tid or parent not in rows or tid==parent:continue
        rows[parent]['sideCount']+=1
        parents[tid]=parent
        if titles is not None:titles[tid]=(record[3] or '侧边聊天')[:256]
        activity[tid]=('notLoaded',filename)
        if pending:unread.append(tid)
    return parents,sorted(unread)

def side_chats(api,parent):
    # The attached relationship is distinct from forks and local canvas edges.
    result={}
    for t in indexed_threads(api,attachedToThreadId=parent):
        tid=identity(t['id'])
        if tid!=parent and identity(t.get('attachedToThreadId'))==parent:
            result[tid]=dict(id=tid,name=(t.get('name') or '').strip() or
                             ' '.join((t.get('preview') or '').split())[:120] or '未命名侧边聊天')
    return list(result.values())

def focus_target(api,rows,title):
    if not title:return {}
    hits={tid:'' for tid,r in rows.items() if r['title']==title}
    if len(hits)>1:return {}
    for t in indexed_threads(api,includeAttachedThreads=True,searchTerm=title):
        if (t.get('name') or '').strip()!=title:continue
        hits[identity(t['id'])]=identity(t.get('attachedToThreadId'))
        if len(hits)>1:return {}
    if not hits:return {}
    tid,parent=next(iter(hits.items()))
    if not parent:return dict(target=tid) if tid in rows else {}
    if parent not in rows:return {}
    sides=side_chats(api,parent)
    if any(s['id']==tid for s in sides):
        return dict(target=parent,selectedSide=tid,sides=sides)
    return {}

def summary_turns(api,tid,direction):
    cursor=None
    seen=set()
    while True:
        page=api.call('thread/turns/list',dict(threadId=tid,sortDirection=direction,
                      itemsView='summary',deferImages=True,limit=50,cursor=cursor))
        yield from page['data']
        cursor=page.get('nextCursor')
        if not cursor:return
        if cursor in seen:raise RuntimeError('pagination')
        seen.add(cursor)

def normalized(text):
    return ''.join(c for c in unicodedata.normalize('NFKC',text).lower() if c.isalnum())

def latest_selection(api,tid):
    for turn in summary_turns(api,tid,'desc'):
        for item in reversed(turn['items']):
            if item['type']!='userMessage':continue
            text='\n'.join(c.get('text','') for c in item['content']).replace('\r\n','\n')
            head,sep,_=text.partition('\n## My request:')
            if not sep:continue
            _,sep,block=('\n'+head).partition('\n# Selected text:\n')
            if not sep:continue
            parts=re.split(r'(?m)^## Selection \d+[ \t]*\n',block)[1:]
            refs=[s for s in map(normalized,parts) if s]
            if refs:return refs,turn.get('startedAt')
    return [],None

def side_anchor(api,parent,tid):
    refs,when=latest_selection(api,tid)
    if not when:
        when=api.call('thread/read',dict(threadId=tid,includeTurns=False))['thread'].get('createdAt')
    matches=[]
    edges={}
    repeated=set()
    number=0
    for turn in summary_turns(api,parent,'asc'):
        user=any(item['type']=='userMessage' for item in turn['items'])
        if not user:continue
        number+=1
        msg=compact(turn)
        text=normalized(msg['q']+'\n'+msg['a'])
        edges[number]=(text[:20],text[-20:])
        if when and (turn.get('startedAt') or 0)>when+1:continue
        hits=[r for r in refs if r in text]
        if hits and text.count(hits[-1])>1:repeated.add(number)
        matches.append((len(hits),number,hits[-1][:100] if hits else ''))
    if not matches:return {}
    score,pos,quote=max(matches)
    unique=bool(score) and sum(s==score for s,_,_ in matches)==1
    if not unique:quote=""
    return dict(turn=pos,anchor=quote,exact=unique,repeated=unique and pos in repeated,
                beforeAnchor=edges.get(pos-1,('',''))[1],afterAnchor=edges.get(pos+1,('',''))[0])

def branchpoint(api,row):
    a=api.turns(row['parent'])
    b=api.turns(row['id'])
    k=compare(a,b)
    if not k: return dict(turn=0,q='',a='')
    t=a[k-1]
    def snippet(s):
        return s if len(s)<=5000 else s[:5000]+'…（节选）'
    return dict(turn=k,q=snippet(t['q']),a=snippet(t['a'] or '无文本回复'))

def read_page(api,rows,request):
    tid=request['id']
    if tid not in rows or rows[tid]['project']=='project:unassigned':
        raise Refused('该会话当前不可用')
    page=api.call('thread/turns/list',dict(threadId=tid,sortDirection='asc',
                  itemsView='full',limit=10,cursor=request.get('cursor')))
    parts=[]
    for raw in page['data']:
        t=compact(raw)
        parts.append("我\n"+t['q']+"\n\nCodex\n"+(t['a'] or '暂无文本回复'))
    return dict(text='\n\n────────────\n\n'.join(parts) or '暂无可读问答',next=page.get('nextCursor'))

def main():
    incoming=queue.Queue()
    def read():
        try:
            for line in sys.stdin: incoming.put(line.strip())
        finally: incoming.put('stop')
    threading.Thread(target=read,daemon=True).start()
    api=None
    rows={}
    cache={}
    badge_only=sys.argv[3:4]==["badge"]
    archives=len(sys.argv)>2 and sys.argv[2]=="1"
    due=0
    last=None
    snapshot=None
    names={}
    native_cache={}
    old_projects=None
    tracker=signal=None
    dirty=True
    last_active=None
    last_unread=last_sides=last_revisions=None
    check_at=0
    try:
        while True:
            now=time.monotonic()
            if tracker and now>=check_at:
                if signal.due(now,dirty):
                    dirty=False
                    active=tracker.snapshot()
                    state=(active,tracker.waiting,tracker.started)
                    if state!=last_active or tracker.finished:
                        send(running=active,waiting=tracker.waiting,started=tracker.started,finished=tracker.finished)
                        last_active=state
                check_at=now+(3 if badge_only else 2)
            try: cmd=incoming.get(timeout=max(0,(min(due,check_at) if tracker else due)-time.monotonic()))
            except queue.Empty:
                if time.monotonic()<due:continue
                cmd='poll'
            if cmd=='stop': return
            if cmd in ('badge-on','badge-off'):
                badge_only=cmd=='badge-on'
                # A view switch needs a complete state even if Windows sent no file notification.
                # Keep the incremental cursor, so switching cannot replay completion alerts.
                dirty=True
                last_active=None
                check_at=0
                if badge_only:continue
                cmd='projects'
            if cmd.startswith('focus '):
                token,_,encoded=cmd[6:].partition(' ')
                try:
                    title=base64.b64decode(encoded,validate=True).decode('utf-8').strip()
                    send(focusToken=token,**focus_target(api,rows,title))
                except Exception:send(focusToken=token)
                continue
            if cmd.startswith('sides '):
                parent,_,token=cmd[6:].partition(' ')
                try:
                    if parent not in rows:raise ValueError()
                    send(sideToken=token,sides=side_chats(api,parent))
                except Exception:send(sideToken=token,error='暂时无法读取侧边聊天，请重试')
                continue
            if cmd.startswith('open-side '):
                parent,_,args=cmd[10:].partition(' ')
                tid,_,token=args.partition(' ')
                try:
                    children=side_chats(api,parent) if parent in rows and identity(tid) else []
                    child=next((s for s in children if s['id']==tid),None)
                    if not child:
                        send(openToken=token,error='侧边聊天已变化，请重新单击主会话')
                        continue
                    if sum(s['name']==child['name'] for s in children)!=1 or not rows[parent]['title']:
                        send(openToken=token,error='无法唯一识别侧边聊天或主会话，请先改名')
                        continue
                    try:position=side_anchor(api,parent,tid)
                    except (RuntimeError,ValueError,KeyError,TypeError):position={}
                    send(pairToken=token,parentId=parent,mainTitle=rows[parent]['title'],
                         sideTitle=child['name'],**position)
                except Exception:send(openToken=token,error='无法打开侧边聊天，请重试')
                continue
            if cmd.startswith('open '):
                tid,_,token=cmd[5:].partition(' ')
                if tid not in rows:
                    send(openToken=token or None,error='会话列表已变化，请刷新后重试')
                    continue
                try:
                    open_native(tid)
                except (OSError,ValueError,RuntimeError):
                    send(openToken=token or None,error='无法调用 codex:// 协议')
                else:
                    if token:send(openToken=token,target=tid,mainTitle=rows[tid]['title'])
                continue
            if cmd.startswith('content '):
                token=''
                try:
                    req=json.loads(base64.b64decode(cmd[8:],validate=True).decode('utf-8'))
                    token=req['token']
                    send(point=token,**read_page(api,rows,req))
                except Exception:send(point=token,error='读取失败，请刷新后重试')
                continue
            if cmd.startswith('point '):
                tid=cmd[6:]
                try:
                    if tid in rows and rows[tid]['parent']:
                        send(point=tid,**branchpoint(api,rows[tid]))
                except Exception: send(point=tid,error='无法读取该分支的共同历史')
                continue
            if cmd.startswith('project-archive '):
                token=''
                try:
                    req=json.loads(base64.b64decode(cmd.split(' ',1)[1],validate=True).decode('utf-8'))
                    token=req['token']
                    if api is None:raise Refused('尚未连接到 Codex，未执行归档')
                    result=archive_batch(api,req,rows,lambda:native_projects(api.info['codexHome']))
                    send(batch=token,notice=result)
                except Refused as e:send(batch=token,notice=str(e),failed=True)
                except Exception:send(batch=token,notice='无法核实项目或归档结果，工作树保留项目。请刷新核对。',failed=True)
                cmd='refresh'
            if cmd.startswith('verify-archive '):
                tid=identity(cmd[15:])
                verified=False
                try:
                    if tid and api is not None:
                        for delay in (0,.25,.5,1):
                            if delay:time.sleep(delay)
                            if archive_state(api,tid) is True:
                                verified=True
                                break
                except (RuntimeError,TimeoutError,KeyError,OSError):pass
                send(notice='已确认 Codex 归档' if verified else '尚未确认归档，请在 Codex 中核对。未重复提交。',failed=not verified)
                cmd='refresh'
            if cmd.startswith('change '):
                try:
                    if api is None:raise Refused('连接中，请稍后再试')
                    result=execute(api,cmd[7:],rows,snapshot)
                    send(notice=result)
                except DesktopArchive as e:
                    send(desktopArchive=e.key,mainTitle=e.title,archiveToken=e.token)
                    continue
                except Refused as e:send(notice=str(e),failed=True)
                except TimeoutError:send(notice='Codex 响应超时，请在原生客户端核对结果。未自动重试。',failed=True)
                except Exception:send(notice='未确认操作结果，请在原生客户端核对后再试',failed=True)
                cmd='refresh'
            if cmd.startswith('archive '): archives=cmd.endswith('1')
            if cmd not in ('poll','projects'): cache.clear()
            try:
                if api is None:
                    api=RPC([sys.argv[1],'app-server'])
                    version=re.search(r'\b\d+\.\d+\.\d+(?:-alpha\.[.\d]+)?',api.info.get('userAgent',''))
                    send(localVersion=version.group() if version else '版本未知')
                if cmd not in ('poll','projects'):native_cache.clear()
                activity={}
                unread=set()
                revisions={}
                try:
                    rows,errors=catalog(api,cache,archives,native_cache,activity,unread,revisions=revisions,fast=badge_only and cmd=='poll')
                except RuntimeError:
                    if not badge_only:raise
                    rows,errors=catalog(api,cache,archives,native_cache,activity,unread,revisions=revisions)
                home=api.info.get('codexHome') or Path.home()/'.codex'
                side_titles={}
                side_state=side_snapshot(home,rows,activity,side_titles)
                if side_state is None:
                    side_state=side_snapshot(home,rows,activity)
                if side_state is not None:side_state=(*side_state,side_titles)
                if tracker is None:
                    tracker=Activity(home)
                    signal=LogChanges(tracker.root)
                    prior_activity=None
                updated={key:rows[key]['updated'] for key in activity if key in rows}
                if tracker.updated!=updated:
                    tracker.updated=updated
                    dirty=True
                    check_at=0
                if prior_activity!=activity:
                    tracker.bind(activity)
                    prior_activity=activity
                    dirty=True
                    check_at=0
                warning=''
                try:
                    snapshot=native_projects(api.info.get('codexHome') or Path.home()/'.codex')
                except (OSError,sqlite3.Error,ValueError,KeyError,TypeError,AttributeError):
                    warning='暂用上次项目分组' if snapshot else '项目记录暂不可用'
                if snapshot and (cmd!='poll' or old_projects!=snapshot[0]):
                    try:
                        names=project_labels(api,snapshot)
                        old_projects=snapshot[0]
                    except RuntimeError:
                        old_projects=snapshot[0]
                for tid,row in rows.items():
                    if row['native']:native_cache[tid]=row['native']
                    elif tid not in native_cache:
                        try:native_cache[tid]=api.call('thread/read',{'threadId':tid,'includeTurns':False})['thread'].get('projectId')
                        except RuntimeError:pass
                    row['native']=native_cache.get(tid)
                groups=group_rows(rows,apply_names(snapshot,names) if snapshot else ([],{},set(),{}))
                current=(rows,groups,errors,warning)
                if current!=last or cmd!='poll':
                    send(rows=list(rows.values()),projects=groups,missing=errors,warning=warning)
                    last=current
                if side_state is not None and side_state!=last_sides:
                    send(sideParents=side_state[0],sideUnread=side_state[1],sideTitles=side_state[2])
                    last_sides=side_state
                if unread!=last_unread or revisions!=last_revisions:
                    send(unread=sorted(unread),revisions=revisions)
                    last_unread,last_revisions=unread,revisions
            except Exception as e:
                send(error='连接失败，正在重试 · '+type(e).__name__)
                if api: api.close()
                send(localVersion='未连接')
                if signal:signal.close()
                api=last=tracker=last_active=last_unread=last_sides=last_revisions=None
                send(sideParents={},sideUnread=[])
                send(unread=[],revisions={})
                send(running=[],waiting={},started={},finished=[])
            due=time.monotonic()+5
    finally:
        if signal:signal.close()
        if api: api.close()

if __name__=='__main__': main()
