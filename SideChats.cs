using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

partial class Dock {
    // Only an explicit frog open gets a one-shot center request.
    string focusToken;
    DateTime focusUntil,nextFocusRead,sideUntil;
    bool focusSent,hasSavedView;
    void RequestFocus(){
        CloseSides();
        focusToken=Guid.NewGuid().ToString("N");focusSent=false;
        nextFocusRead=DateTime.MinValue;focusUntil=DateTime.UtcNow.AddSeconds(8);
        hasSavedView=cfg.board!=null&&cfg.board.zoom>0&&cfg.board.zoom<=High;
    }
    void ApplyFocus(Response m){
        if(m.focusToken!=focusToken)return;
        focusToken=null;
        if(!MapVisible||m.target==null||DateTime.UtcNow>=focusUntil||!byId.ContainsKey(m.target))return;
        Locate(m.target,true);
        if(m.selectedSide!=null&&m.sides!=null&&m.sides.Length>0&&index.ContainsKey(m.target)){
            byId[m.target].sideCount=m.sides.Length;
            sideParent=m.target;sideAnchor=Center;sides=m.sides;chosenSide=m.selectedSide;
            int pos=Array.FindIndex(sides,s=>s.id==chosenSide);
            sideOffset=Math.Max(0,pos-SideCapacity+1);
            Invalidate();
        }
    }

    // A view overlay, never a member of the editable project or fork tree.
    // Side marks never change the main thread's own read or running state.
    Dictionary<string,string> sideParents=new Dictionary<string,string>();
    HashSet<string> sideUnread=new HashSet<string>();
    readonly HashSet<string> parentsWithUnread=new HashSet<string>(),parentsRunning=new HashSet<string>();
    void UpdateSideMarks(){
        parentsWithUnread.Clear();parentsRunning.Clear();sideBusy.Clear();
        foreach(var pair in sideParents){
            if(sideUnread.Contains(pair.Key))parentsWithUnread.Add(pair.Value);
            if(activeThreads.Contains(pair.Key)){
                parentsRunning.Add(pair.Value);
                if(!sideBusy.ContainsKey(pair.Value)||waiting.ContainsKey(pair.Key))sideBusy[pair.Value]=pair.Key;
            }
        }
    }
    string SideHint(string id){
        int count=SideCount(id)??0;
        return count==0?"":"侧聊 "+count+(parentsRunning.Contains(id)?" · 运行中":"")+
            (parentsWithUnread.Contains(id)?" · 有未读回复":"")+" · 单击查看 · ";
    }
    int? SideCount(string id){
        Entry t;return byId.TryGetValue(id,out t)?t.sideCount:null;
    }
    const int SideHead=46,SideRow=41;
    string sideToken,sideParent,sideDown,chosenSide;
    bool workSides;
    Entry[] sides=new Entry[0];
    Point sideAnchor;
    int sideOffset,sideHover=-1;
    int SideCapacity {get{return Math.Max(1,Math.Min(8,(MapBody.Height-SideHead-34)/SideRow));}}
    Rectangle SideBox {
        get{
            Node n=null;
            if(sideParent==null||sides.Length==0||!MapVisible||cam==null||(!workSides&&!index.TryGetValue(sideParent,out n)))return Rectangle.Empty;
            var b=MapBody;
            int h=SideHead+Math.Min(sides.Length,SideCapacity)*SideRow+8;
            int y=Math.Max(b.Top+12,Math.Min(b.Bottom-12-h,sideAnchor.Y-h/2));
            if(workSides)return new Rectangle(b.Left+9,y,Math.Min(322,b.Width-18),h);
            bool right=sideAnchor.X<=Center.X;
            int w=Math.Min(322,Math.Max(140,(right?b.Right-sideAnchor.X:sideAnchor.X-b.Left)-24));
            int x=right?Math.Min(b.Right-w-12,Math.Max(sideAnchor.X+12,ToViewport(n.box.Right,n.mid).X+12)):
                        Math.Max(b.Left+12,Math.Min(sideAnchor.X-12,ToViewport(n.box.Left,n.mid).X-12)-w);
            return new Rectangle(x,y,w,h);
        }
    }
    void CloseSides(){
        if(sideParent==null)return;
        workSides=false;sideParent=sideToken=sideDown=chosenSide=null;
        sideHover=-1;sideOffset=0;sides=new Entry[0];tips.Hide(this);Invalidate();
    }
    void RequestSides(string id,Point at,bool fromWork=false){
        CloseSides();
        if(SideCount(id)==0)return;
        workSides=fromWork;sideParent=id;sideAnchor=at;sideToken=Guid.NewGuid().ToString("N");
        sideUntil=DateTime.UtcNow.AddSeconds(8);
        Send("sides "+id+" "+sideToken);
    }
    void ShowSides(Response m){
        if(m.sideToken!=sideToken||sideParent==null)return;
        Entry entry;
        if(m.error!=null||!byId.TryGetValue(sideParent,out entry)){
            if(m.error!=null)status=m.error;
            CloseSides();return;
        }
        sideToken=null;sides=m.sides??new Entry[0];
        entry.sideCount=sides.Length;
        if(sides.Length==0){CloseSides();return;}
        Invalidate();
    }
    int SideAt(Point pt){
        var b=SideBox;
        if(!b.Contains(pt)||pt.Y<b.Top+SideHead)return -1;
        int i=(pt.Y-b.Top-SideHead)/SideRow;
        return i<SideCapacity&&sideOffset+i<sides.Length?sideOffset+i:-1;
    }
    bool PressSide(MouseEventArgs e){
        var b=SideBox;
        if(!b.Contains(e.Location))return false;
        int i=SideAt(e.Location);
        sideDown=null;
        if(e.Button==MouseButtons.Left){
            if(e.Y<b.Top+SideHead&&e.X>=b.Right-36)CloseSides();
            else if(i>=0)sideDown=sides[i].id;
        }
        return true;
    }
    bool ReleaseSide(MouseEventArgs e){
        if(sideDown==null)return false;
        string id=sideDown;sideDown=null;
        int i=SideAt(e.Location);
        if(e.Button!=MouseButtons.Left||i<0||sides[i].id!=id)return true;
        chosenSide=id;Invalidate(SideBox);
        if(doublePress&&lastThreadClick=="side:"+id){
            lastThreadClick=null;canvasOpenToken=Guid.NewGuid().ToString("N");
            Send("open-side "+sideParent+" "+id+" "+canvasOpenToken);
        }else lastThreadClick="side:"+id;
        return true;
    }
    bool HoverSides(MouseEventArgs e){
        if(sideParent==null)return false;
        int i=SideAt(e.Location);
        var b=SideBox;
        if(i!=sideHover){sideHover=i;Invalidate(b);}
        if(!b.Contains(e.Location))return false;
        if(mapHover!=null){DirtyCard(mapHover);mapHover=null;}
        string hint=i<0?"":(Running(sides[i])?"运行中 · ":"")+(sideUnread.Contains(sides[i].id)?"未读 · ":"")+"双击打开 · "+sides[i].name;
        if(tooltip!=hint){tooltip=hint;tips.SetToolTip(this,hint);}
        Cursor=i>=0||(e.X>=b.Right-36&&e.Y<b.Top+SideHead)?Cursors.Hand:Cursors.Default;
        return true;
    }
    bool ScrollSides(MouseEventArgs e){
        var b=SideBox;if(!b.Contains(e.Location))return false;
        sideOffset=Math.Max(0,Math.Min(sides.Length-SideCapacity,sideOffset-Math.Sign(e.Delta)));
        sideHover=-1;tips.Hide(this);Invalidate(b);return true;
    }
    void PaintSides(Graphics g){
        var b=SideBox;if(b.IsEmpty)return;
        int x=b.X,y=b.Y,w=b.Width,h=b.Height;
        sideOffset=Math.Max(0,Math.Min(sideOffset,sides.Length-SideCapacity));
        Box(g,Color.FromArgb(22,0,0,0),x-1,y+3,w+2,h+2,16);
        Box(g,cardBorder,x,y,w,h,15);
        Box(g,surface,x+1,y+1,w-2,h-2,14);
        LabelAt(g,"侧边聊天  "+sides.Length,nodeName,ink,x+15,y,w-50,SideHead);
        if(w>208)LabelAt(g,"双击打开",nodeMeta,dim,b.Right-100,y,62,SideHead);
        LabelAt(g,"×",head,dim,b.Right-36,y,32,SideHead,true);
        using(var p=new Pen(border))g.DrawLine(p,x+12,y+SideHead-3,b.Right-12,y+SideHead-3);
        int count=Math.Min(sides.Length,SideCapacity);
        for(int j=0;j<count;j++){
            int i=sideOffset+j,topY=y+SideHead+j*SideRow;
            bool selected=sides[i].id==chosenSide;
            if(selected||i==sideHover)Box(g,selected?pale:soft,x+7,topY+1,w-14,SideRow-2,10);
            using(var p=new Pen(selected?green:edge,1.6f)){
                g.DrawLines(p,new[]{new Point(x+18,topY+12),new Point(x+18,topY+22),new Point(x+26,topY+22)});
                g.DrawEllipse(p,x+26,topY+20,4,4);
            }
            bool live=Running(sides[i]),unread=sideUnread.Contains(sides[i].id);
            int right=b.Right-16;
            if(unread){
                UnreadDot(g,right-5,topY+SideRow/2,4.5f,1.3f);right-=18;
            }
            if(live){
                right-=88;bool wait=NeedsUser(sides[i].id);
                Box(g,wait?amber:runBadge,right,topY+9,88,23,11);
                LabelAt(g,TaskLabel(sides[i].id),nodeMeta,wait?amberText:runBadgeInk,right,topY,88,SideRow,true);
                right-=6;
            }
            LabelAt(g,sides[i].name,normal,live?runText:selected?green:ink,x+40,topY,right-x-40,SideRow);
        }
        if(sides.Length>count)Box(g,edge,b.Right-7,y+SideHead+sideOffset*SideRow*count/sides.Length,
                                    3,Math.Max(4,SideRow*count*count/sides.Length),1);
    }
}
