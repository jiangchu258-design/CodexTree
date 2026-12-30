"""User-initiated operations. Only project and thread IDs from the loaded catalog are accepted."""
import base64, json
from pathlib import Path
from activity import Activity

class Refused(ValueError):
    pass

class DesktopArchive(Refused):
    """The first request was definitively refused by the other writer."""
    def __init__(self,key,title,token):
        super().__init__('Codex 正在占用会话，需要从原生侧栏归档')
        self.key,self.title,self.token=key,title,token

def archive_state(api,key):
    thread=api.call('thread/read',{'threadId':key,'includeTurns':False})['thread']
    if thread.get('id')!=key:return None
    parts=Path(thread.get('path') or '').parts
    if 'archived_sessions' in parts:return True
    if 'sessions' in parts:return False
    return None

def check_idle(api,key,thread):
    if (thread.get('status') or {}).get('type')=='active':
        raise Refused('会话运行中，请稍后归档')
    tracker=Activity(api.info['codexHome'])
    tracker.bind({key:(thread.get('status'),thread.get('path'))})
    if tracker.busy_for_archive():raise Refused('会话运行中，请稍后归档')

def desktop_target(api,key,row,obj,rows):
    title=row.get('title','').strip()
    token=obj.get('archiveToken')
    if not token or not title or obj.get('expectedName')!=title:
        raise Refused('会话被占用，无法核对标题。请在 Codex 中归档。')
    matches=[k for k,r in rows.items() if (r.get('title') or r.get('name') or '').strip()==title]
    if matches!=[key]:raise Refused('存在同名会话，已停止。请在 Codex 中核对后归档。')
    current=api.call('thread/read',{'threadId':key,'includeTurns':False})['thread']
    if (current.get('id')!=key or current.get('ephemeral') or current.get('attachedToThreadId')
            or (current.get('name') or '').strip()!=title or 'archived_sessions' in Path(current.get('path') or '').parts):
        raise Refused('会话信息已变化，请刷新后核对。')
    check_idle(api,key,current)
    raise DesktopArchive(key,title,token)

def project_ids(snapshot):
    if not snapshot:return {}
    valid={g["id"][8:] for g in snapshot[0]}
    return {"project:"+legacy:native for native,legacy in snapshot[3].items()
            if legacy in valid and native!=legacy}

def project_labels(api,snapshot):
    names={}
    cursor=None
    seen=set()
    while True:
        result=api.call("project/list",{"cursor":cursor,"limit":100})
        for p in result["data"]:
            names[p["id"]]=p["name"]
        cursor=result.get("nextCursor")
        if not cursor:break
        if cursor in seen:raise Refused("无法读取完整项目列表")
        seen.add(cursor)
    return names

def apply_names(snapshot,names):
    ids=project_ids(snapshot)
    return ([dict(g,name=names.get(ids.get(g['id'])) or g['name']) for g in snapshot[0]],*snapshot[1:])

def execute(api,command,rows,snapshot):
    obj=json.loads(base64.b64decode(command,validate=True).decode('utf-8'))
    action=obj['action']
    key=obj['id']
    def project(logical):
        pid=project_ids(snapshot).get(logical)
        if not pid:raise Refused('项目映射不可用，请刷新')
        p=api.call('project/read',{'projectId':pid})['project']
        if p['id']!=pid or p['name']!=obj['expectedName']:
            raise Refused('项目已变化，请刷新后重试')
        return pid
    if action=='rename':
        new=obj['value'].strip()
        if not new or len(new)>100 or any(ord(ch)<32 for ch in new):
            raise Refused('请输入有效项目名')
        pid=project(key)
        api.call('project/update',{'projectId':pid,'name':new})
        p=api.call('project/read',{'projectId':pid})['project']
        if p['name']!=new:raise Refused('未核实改名结果，请刷新')
        return '项目名称已更新'
    if key not in rows:raise Refused('会话已变化，请刷新')
    row=rows[key]
    if action=='readState':
        operation=obj.get('value')
        revision=obj.get('expectedRevision')
        if row['archived'] or operation not in ('read','unread') or not isinstance(revision,str) or not revision:
            raise Refused('当前会话暂时无法修改已读状态，请刷新')
        try:
            reply=api.call('thread/readState/update',dict(threadId=key,
                           operation={'type':operation},expectedRevision=revision))
        except RuntimeError:
            # The native revision must match the menu the user actually saw.
            raise Refused('未能更改已读状态。请刷新后重新选择，避免覆盖新回复。')
        state=reply.get('readState') or {}
        if 'firstUnread' not in state or (state['firstUnread'] is not None)!=(operation=='unread'):
            raise Refused('未确认已读状态，请在 Codex 中核对')
        return '已标记为未读' if operation=='unread' else '已标记为已读'
    if action=='title':
        new=obj['value'].strip()
        if not new or len(new)>100 or any(ord(ch)<32 for ch in new):
            raise Refused('请输入有效的会话名称')
        def current_name():
            thread=api.call('thread/read',{'threadId':key,'includeTurns':False})['thread']
            if thread['id']!=key:raise Refused('目标会话已变化，请刷新')
            return (thread.get('name') or '').strip()
        previous=current_name()
        if previous!=obj['expectedName']:
            raise Refused('原生会话名称已变化，请刷新后再试')
        if previous!=new:
            api.call('thread/name/set',{'threadId':key,'name':new})
            if current_name()!=new:
                raise Refused('尚未读到新名称，请刷新核对')
        return '已更新 Codex 会话名称'
    if action in ('archive','restore'):
        target=action=='archive'
        if row['archived']==target:raise Refused('归档状态已变化，请刷新')
        thread=api.call('thread/read',{'threadId':key,'includeTurns':False})['thread']
        if thread['id']!=key:raise Refused('会话已变化，请刷新')
        if target:
            if obj.get('expectedName') and (thread.get('name') or '').strip()!=obj['expectedName']:
                raise Refused('会话名称已变化，请重新确认。')
            check_idle(api,key,thread)
        try:
            api.call('thread/archive' if target else 'thread/unarchive',{'threadId':key})
        except RuntimeError as exc:
            msg=str(exc).strip().lower()
            # Do not retry unknown failures: the server may already have applied the change.
            if target and msg=='thread '+key.lower()+' already has an active writer':
                desktop_target(api,key,row,obj,rows)
            if 'not found' in msg or 'no rollout' in msg or 'os error 2' in msg:
                raise Refused('Codex 找不到该会话记录，请在原生客户端核对。')
            if 'access is denied' in msg or 'os error 5)' in msg:
                raise Refused('Codex 无权访问会话文件，请检查目录权限。')
            raise Refused('Codex 未确认归档操作，请先在原生客户端核对。未自动重试。')
        if archive_state(api,key) is not target:raise Refused('归档结果待核实，请刷新')
        return '已归档' if target else '已恢复归档会话'
    if action=='move':
        if row['project']!=obj['fromProject']:raise Refused('归属已变化，请刷新')
        pid=project(obj['value'])
        before=api.call('thread/read',{'threadId':key,'includeTurns':False})['thread']
        if before['id']!=key:raise Refused('会话已变化，请刷新')
        original=before.get('projectId')
        if original and 'project:'+snapshot[3].get(original,'')!=row['project']:
            raise Refused('归属已变化，请刷新')
        api.call('thread/metadata/update',{'threadId':key,'projectId':pid})
        if api.call('thread/read',{'threadId':key,'includeTurns':False})['thread'].get('projectId')!=pid:
            raise Refused('未核实移动结果，请刷新')
        return '已更新会话所属项目'
    raise Refused('未知操作')
