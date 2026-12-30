"""Archive a confirmed set of desktop project threads. No SQL writes, no retries."""
from pathlib import Path
from activity import Activity
from changes import Refused, project_ids


def listed(api, archived):
    cursor=None
    seen=set()
    while True:
        page=api.call('thread/list',dict(limit=100,sortKey='updated_at',modelProviders=[],
                                          archived=archived,cursor=cursor))
        for thread in page['data']:
            if not thread.get('ephemeral'):
                yield thread
        cursor=page.get('nextCursor')
        if not cursor:return
        if cursor in seen:raise Refused('无法核对完整的会话列表')
        seen.add(cursor)


def check_project(api, snap, key, expected):
    if key=='project:unassigned' or not key.startswith('project:'):
        raise Refused('未归属项目不能归档')
    group=next((g for g in snap[0] if g['id']==key),None)
    if not group:raise Refused('项目已变化，请刷新后重试')
    pid=project_ids(snap).get(key)
    if pid:
        project=api.call('project/read',{'projectId':pid})['project']
        if project['id']!=pid or project['name']!=expected:
            raise Refused('原生项目已变化，请刷新后重试')
    elif group['name']!=expected:raise Refused('项目名称已变化，请刷新后重试')


def owner(snap, thread):
    native=thread.get('projectId')
    tid=thread['id']
    if native:
        return snap[3].get(native)
    if tid not in snap[2]:
        return snap[1].get(tid)


def membership(api,snap,key,expected):
    check_project(api,snap,key,expected)
    target=key[8:]
    return {t['id'] for t in listed(api,False) if owner(snap,t)==target}


def verify_one(api,snap,key,tid,tracker):
    t=api.call('thread/read',{'threadId':tid,'includeTurns':False})['thread']
    if t['id']!=tid or t.get('ephemeral') or owner(snap,t)!=key[8:]:
        raise Refused('会话归属变化，已停止归档')
    path=t.get('path')
    if path and 'archived_sessions' in Path(path).parts:
        raise Refused('会话归档状态已变化，请刷新后重试')
    tracker.bind({tid:((t.get('status') or {}).get('type'),path)})
    if tracker.busy_for_archive():
        raise Refused('该项目有运行中的会话，请等待结束后再归档')


def archive_batch(api,request,rows,snapshot_for):
    key=request['project']
    name=request['name']
    ids=request['threads']
    confirmed=set(ids)
    if (request.get('confirmed') is not True or len(ids)!=len(confirmed)
            or not name or key=='project:unassigned'):
        raise Refused('需要重新确认归档范围')
    local={tid for tid,row in rows.items() if row['project']==key and not row['archived']}
    snap=snapshot_for()
    if local!=confirmed or membership(api,snap,key,name)!=confirmed:
        raise Refused('项目会话列表已变化，未执行归档。请刷新后重新确认')
    tracker=Activity(api.info['codexHome'])
    # Preflight every member before the first mutation, then recheck each at the point of use.
    for tid in ids:verify_one(api,snap,key,tid,tracker)
    done=0
    try:
        for tid in ids:
            fresh=snapshot_for()
            check_project(api,fresh,key,name)
            verify_one(api,fresh,key,tid,tracker)
            api.call('thread/archive',{'threadId':tid})
            done+=1
        if confirmed:
            archived={t['id'] for t in listed(api,True)}
            if not confirmed.issubset(archived):
                raise Refused('Codex 暂未回读到全部归档结果')
        if membership(api,snapshot_for(),key,name):
            raise Refused('项目中仍有未归档的对话')
    except Exception as exc:
        reason=str(exc) if isinstance(exc,Refused) else '原生操作或结果核对失败'
        raise Refused(f'{reason}。已收到 {done}/{len(ids)} 条归档响应，项目仍显示。请核对 Codex 归档列表。') from exc
    return f'已在 Codex 归档 {done} 条会话，项目已从工作树收起' if done else '没有待归档的会话，项目已从工作树收起'
