using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

class Camera {
    public float x{get;set;} public float y{get;set;}
    public float zoom{get;set;} public bool fit{get;set;}
}
partial class Dock {
    sealed class Node {
        public Entry data;
        public Node parent;
        public readonly List<Node> children=new List<Node>();
        public RectangleF box;
        public float mid {get{return box.Top+box.Height/2;}}
        public string subtitle;
        public float span;
    }
    const float CardW=220,CardH=82,RootW=182,Gap=64;
    const int Bar=68,Foot=58;
    const float Low=.025f,High=2.4f;
    readonly List<Node> nodes=new List<Node>();
    readonly Dictionary<string,Node> index=new Dictionary<string,Node>();
    readonly Font overview=new Font("Microsoft YaHei UI",9,FontStyle.Regular,GraphicsUnit.Pixel);
    readonly Font nodeName=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel);
    readonly Font nodeMeta=new Font("Microsoft YaHei UI",12,FontStyle.Regular,GraphicsUnit.Pixel);
    readonly Font projectName=new Font("Microsoft YaHei UI",16,FontStyle.Bold,GraphicsUnit.Pixel);
    readonly StringFormat lineFormat=new StringFormat{FormatFlags=StringFormatFlags.NoWrap,
        Trimming=StringTrimming.EllipsisCharacter,LineAlignment=StringAlignment.Center};
    readonly StringFormat wrapFormat=new StringFormat{FormatFlags=StringFormatFlags.LineLimit,
        Trimming=StringTrimming.EllipsisCharacter,LineAlignment=StringAlignment.Center};
    readonly Bitmap measureTile=new Bitmap(1,1);
    Node ThreadNode(Node owner,Entry t){
        float w=CardW,h=CardH;
        if(t.project!="project:unassigned"){
            using(var g=Graphics.FromImage(measureTile)){
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                if(g.MeasureString(t.name,nodeName).Width>CardW-32){
                    w=292;
                    float height=g.MeasureString(t.name,nodeName,new SizeF(w-34,10000),wrapFormat).Height;
                    h=Math.Max(CardH,Math.Min(184,(float)Math.Ceiling(height)+60));
                }
            }
        }
        return new Node{data=t,parent=owner,box=new RectangleF(owner.box.Right+Gap,0,w,h)};
    }
    // Keep the board and grid stable across accent, custom and night themes.
    static readonly Color paper=C("F3F4F5"),grid=C("CFD6DB");
    Color edge=C("9EB5AD"),pine=C("123D34"),soft=C("EFF5F2");
    Bitmap dots;
    Camera cam;
    RectangleF graph;
    Node mapHover;
    Point pressed;
    float originX,originY;
    bool mapHeld,moved,rightPan;
    string pressedId;
    bool MapVisible {get{return cfg.canvas&&!cfg.slim&&point=="";}}
    Rectangle MapBody {get{return new Rectangle(1+WorkWidth,Bar,Math.Max(1,Width-2-WorkWidth),Math.Max(1,Height-Bar-Foot));}}
    Point Center {get{var b=MapBody;return new Point(b.Left+b.Width/2,b.Top+b.Height/2);}}
    Rectangle ProjectButton {get{return Compact?new Rectangle(48,15,Width-265,37):new Rectangle(147,15,Math.Max(110,Math.Min(232,Width-508)),37);}}
    void ReleaseMap(){
        if(dots!=null)dots.Dispose();
        overview.Dispose();nodeName.Dispose();nodeMeta.Dispose();projectName.Dispose();lineFormat.Dispose();wrapFormat.Dispose();measureTile.Dispose();
    }
    void SwitchMode(){
        ClosePoint();cfg.slim=false;cfg.canvas=!cfg.canvas;hover=-1;
        CancelMap();Follow();RebuildMap();Clamp();Changed();
    }
    void Locate(string target=null,bool preserveZoom=false){
        Entry t;if(!byId.TryGetValue(target??current,out t))return;
        ClosePoint();if(cfg.slim)Slim();
        if(!cfg.canvas){
            fold.Remove(t.project);
            for(var p=t.up;p!=null;p=p.up)fold.Remove(p.id);
        }
        if(cfg.canvas){
            if(cam!=null)cam.fit=false;
            cfg.mapProject=t.project;
            if(Reveal(t.project)&&!mapById.ContainsKey(t.id))RebuildMap();
            Entry local;if(mapById.TryGetValue(t.id,out local))
                for(var p=local.up;p!=null;p=p.up)fold.Remove(p.id);
        }
        Build();
        if(cfg.canvas){
            Node node;if(index.TryGetValue(t.id,out node)){
                cam.fit=false;if(!preserveZoom)cam.zoom=1;
                cam.x=node.box.Left+node.box.Width/2;cam.y=node.mid;
            }
        }else{offset=lines.IndexOf(t)*row-ListHeight/2;Clamp();}
        Changed();
    }
    readonly Dictionary<string,RectangleF> projectBounds=new Dictionary<string,RectangleF>();
    sealed class TreeBlock {
        public Node root;
        public int first,end;
        public float w,h;
    }
    void ChooseProject(Entry g){
        if(Reveal(g.id))Build();
        FocusProject(g.id);Changed();
    }
    void FocusProject(string id){
        RectangleF b;
        if(cam==null||!projectBounds.TryGetValue(id,out b))return;
        cfg.mapProject=id;
        FocusRect(b,false);
    }
    void ProjectMenu(){
        var menu=menus.Prepare(false,true);menu.Font=normal;
        CreateOption(menu);
        RestoreProjectsOption(menu);
        menu.Items.Add("适应全部项目",null,(s,e)=>{FitMap();Changed();});
        menu.Items.Add(new ToolStripSeparator());
        foreach(var g in projects){
            var t=g;
            var item=new ToolStripMenuItem(t.name.Replace("&","&&")+"    "+t.children.Count);
            item.Checked=cam!=null&&!cam.fit&&cfg.mapProject==t.id;
            item.Click+=(s,e)=>ChooseProject(t);
            menu.Items.Add(item);
        }
        menu.Show(this,new Point(ProjectButton.Left,ProjectButton.Bottom+3));
    }
    void RebuildMap(){
        nodes.Clear();index.Clear();mapById.Clear();projectBounds.Clear();mapHover=null;
        if(!cfg.canvas||projects.Count==0){cam=null;CancelMap();UpdateUnread();return;}
        cam=cfg.board;
        if(cam==null||!(cam.zoom>0&&cam.zoom<=High)||float.IsNaN(cam.x)||float.IsNaN(cam.y)
           ||float.IsInfinity(cam.x)||float.IsInfinity(cam.y))
            cfg.board=cam=new Camera{fit=true,zoom=1};
        if(mapHeld)CancelMap();
        BuildForest();UpdateUnread();
        ResizeMap();
    }
    // Pick the most compact column arrangement independently of the window.
    void Pack(List<TreeBlock> blocks){
        const int gapX=102,gapY=108;
        float best=float.MaxValue;
        for(int cols=1;cols<=Math.Min(8,blocks.Count);cols++){
            float[] heights=new float[cols],widths=new float[cols];
            var pos=new List<PointF>();var col=new List<int>();
            foreach(var b in blocks){
                int j=Array.IndexOf(heights,heights.Min());
                col.Add(j);pos.Add(new PointF(0,heights[j]));
                widths[j]=Math.Max(widths[j],b.w);heights[j]+=b.h+gapY;
            }
            float w=widths.Sum()+gapX*(cols-1),h=heights.Max()-gapY;
            float score=Math.Max(w/1.55f,h);
            if(score>=best)continue;
            best=score;graph=new RectangleF(0,0,w,h);
            float[] starts=new float[cols];
            for(int k=1;k<cols;k++)starts[k]=starts[k-1]+widths[k-1]+gapX;
            for(int i=0;i<blocks.Count;i++){
                var b=blocks[i];
                projectBounds[b.root.data.id]=new RectangleF(starts[col[i]],pos[i].Y,b.w,b.h);
            }
        }
        foreach(var b in blocks){
            var box=projectBounds[b.root.data.id];
            for(int i=b.first;i<b.end;i++)nodes[i].box.Offset(box.X,box.Y);
        }
    }
    void ResizeMap(){
        if(cam!=null&&cfg.canvas&&!cfg.slim&&cam.fit&&(focusToken==null||!hasSavedView))FitMap();
    }
    void FocusRect(RectangleF b,bool all){
        cam.fit=all;cam.x=b.Left+b.Width/2;cam.y=b.Top+b.Height/2;
        cam.zoom=Math.Max(.01f,Math.Min(1.12f,Math.Min((MapBody.Width-50)/b.Width,(MapBody.Height-54)/b.Height)));
    }
    void FitMap(){
        if(cam==null)return;
        cfg.mapProject=null;FocusRect(graph,true);
    }
    PointF World(Point p){
        return new PointF((p.X-Center.X)/cam.zoom+cam.x,(p.Y-Center.Y)/cam.zoom+cam.y);
    }
    void ZoomAt(Point p,float factor){
        if(cam==null||mapHeld)return;
        var before=World(p);
        cam.zoom=Math.Min(High,Math.Max(Math.Min(Low,cam.zoom),cam.zoom*factor));cam.fit=false;
        cam.x=before.X-(p.X-Center.X)/cam.zoom;cam.y=before.Y-(p.Y-Center.Y)/cam.zoom;
        mapHover=null;Changed();
    }
    Node Hit(Point p){
        if(cam==null||!MapBody.Contains(p))return null;
        var q=World(p);
        foreach(var n in nodes){
            if(n.box.Contains(q)||OnFold(n,q))return n;
        }
        return null;
    }
    bool OnFold(Node n,PointF q){
        return Foldable(n.data) && Math.Abs(n.box.Right-q.X)<=13 && Math.Abs(n.mid-q.Y)<=14;
    }
    void ToggleNode(Node n){
        if(!Foldable(n.data))return;
        float ax=n.box.Right,ay=n.mid;
        if(!fold.Remove(n.data.id))fold.Add(n.data.id);
        Build();
        Node after;
        if(!cam.fit&&index.TryGetValue(n.data.id,out after)){
            cam.x+=after.box.Right-ax;cam.y+=after.mid-ay;
        }
        Changed();
    }
    static GraphicsPath Round(float x,float y,float w,float h,float r){
        var p=new GraphicsPath();float d=Math.Min(2*r,Math.Min(w,h));
        p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
        p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);p.CloseFigure();return p;
    }
    void MapText(Graphics g,string text,Font font,Color color,float x,float y,float w,float h){
        using(var b=new SolidBrush(color))g.DrawString(text,font,b,new RectangleF(x,y,w,h),lineFormat);
    }
    // A visual marker only. Its size stays legible at normal overview zooms.
    void TodoPin(Graphics g,float x,float y,bool fixedSize=false){
        float scale=fixedSize ? .86f : Math.Min(1.65f,Math.Max(1f,.94f/cam.zoom));
        var state=g.Save();
        g.TranslateTransform(x+11,y+5);
        g.ScaleTransform(scale,scale);
        g.RotateTransform(36);
        using(var shape=new GraphicsPath())
        using(var rim=new Pen(night?C("55341E"):Color.White,2.4f))
        using(var fill=new SolidBrush(night?C("FFAF62"):C("DE722C")))
        using(var needle=new Pen(night?C("FFE0BA"):C("91451B"),1.8f))
        using(var glint=new Pen(Color.FromArgb(176,255,249,220),1.15f)){
            rim.LineJoin=LineJoin.Round;
            needle.EndCap=glint.StartCap=glint.EndCap=LineCap.Round;
            shape.AddLine(-4,-9,4,-9);
            shape.AddArc(2.5f,-9,3,3,-90,180);
            shape.AddLine(4,-6,3,0);
            shape.AddBezier(3,0,5,1,6.5f,2,6.5f,4);
            shape.AddLine(6.5f,4,-6.5f,4);
            shape.AddBezier(-6.5f,4,-6.5f,2,-5,1,-3,0);
            shape.AddLine(-3,0,-4,-6);
            shape.AddArc(-5.5f,-9,3,3,90,180);
            shape.CloseFigure();
            g.DrawLine(needle,0,3,0,11);
            g.DrawPath(rim,shape);g.FillPath(fill,shape);
            g.DrawLine(glint,-3.5f,-7.5f,2,-7.5f);
        }
        g.Restore(state);
    }
    void DrawCard(Graphics g,Node n,bool selected,bool path){
        float x=n.box.Left,y=n.box.Top,w=n.box.Width,h=n.box.Height;
        var t=n.data;bool root=t.header,hot=n==mapHover;
        bool todo=todos.Contains(t.id),running=WorkRunning(t),wait=NeedsUser(t.id);
        float radius=root?23:20;
        Color face=wait?amber:running?(hot?runHover:runFace):todo?(hot?todoHover:todoFill):root?projectFace:selected?cardTint:surface;
        Color outline=wait?C("DEAB2C"):running?runEdge:todo&&!selected?todoEdge:root?(hot?green:edge):selected?green:hot?cardHover:cardBorder;
        using(var sh=Round(x,y+3,w,h,radius))using(var b=new SolidBrush(Color.FromArgb(11,19,68,54)))g.FillPath(b,sh);
        using(var card=Round(x,y,w,h,radius))using(var b=new SolidBrush(face))using(var p=new Pen(outline,running?Math.Max(2.4f,Math.Min(5,1.8f/cam.zoom)):selected?2:1.15f)){
            g.FillPath(b,card);g.DrawPath(p,card);
        }
        if(todo)TodoPin(g,x,y);
        if(unreadMarks.ContainsKey(t.id)){
            float r=Math.Max(4.5f,Math.Min(14f,6.3f/cam.zoom));
            UnreadDot(g,x+w-10,y+7,r,r*.32f);
        }
        if(root&&cam.zoom<.63f){
            float z=cam.zoom;
            var state=g.Save();
            g.TranslateTransform(x+8,y+h/2);g.ScaleTransform(1/z,1/z);
            MapText(g,t.name,overview,pine,0,-10,(w-16)*z,20);
            g.Restore(state);
        }else if(root){
            using(var pen=new Pen(folderIcon,1.6f)){
                pen.LineJoin=LineJoin.Round;
                g.DrawPolygon(pen,new[]{new PointF(x+17,y+19),new PointF(x+24,y+19),new PointF(x+27,y+22),
                    new PointF(x+34,y+22),new PointF(x+34,y+33),new PointF(x+17,y+33)});
                g.DrawLine(pen,x+17,y+24,x+34,y+24);
            }
            MapText(g,t.name,projectName,pine,x+41,y+10,w-55,31);
            MapText(g,n.subtitle,nodeMeta,folderText,x+15,y+43,w-25,24);
        }else{
            int sideCount=SideCount(t.id)??0;
            bool sideNew=sideCount>0&&parentsWithUnread.Contains(t.id);
            bool sideLive=sideCount>0&&parentsRunning.Contains(t.id);
            Color a=selected?green:dim;
            Color titleColor=wait?amberText:running?runText:selected?pine:ink;
            if(cam.zoom<.51f&&h==CardH){
                if(running)using(var dot=new SolidBrush(runBadge))g.FillEllipse(dot,x+(todo?30:12),y+9,13,13);
                float z=cam.zoom;
                var state=g.Save();
                g.TranslateTransform(x+10,y+h/2);g.ScaleTransform(1/z,1/z);
                float width=(w-20)*z;
                if(sideCount>0&&width>=55){
                    string label="侧聊 "+sideCount;
                    float badgeWidth=24+sideCount.ToString().Length*6;
                    if(sideNew){UnreadDot(g,width-2,-4,3.2f,1);width-=9;}
                    MapText(g,label,overview,sideLive?runBadge:green,width-badgeWidth,-10,badgeWidth,20);
                    width-=badgeWidth+3;
                }
                else if(sideNew)UnreadDot(g,width-1,6,2.6f,1);
                MapText(g,t.name,overview,titleColor,0,-10,width,20);
                g.Restore(state);
            }else{
                float meta=y+h-40;
                if(w==CardW)MapText(g,t.name,nodeName,titleColor,x+14,y+9,w-28,29);
                else using(var b=new SolidBrush(titleColor))
                    g.DrawString(t.name,nodeName,b,new RectangleF(x+14,y+8,w-30,h-50),wrapFormat);
                float end=x+w-12;
                if(sideCount>0){
                    string count=sideCount.ToString();
                    float bw=44+count.Length*8;
                    using(var badge=Round(end-bw,meta+2,bw,23,11))
                    using(var fill=new SolidBrush(sideLive?runBadge:selected?surface:pale))g.FillPath(fill,badge);
                    MapText(g,"侧聊 "+count,nodeMeta,sideLive?runBadgeInk:green,end-bw+8,meta,bw-10,27);
                    if(sideNew){
                        float dot=Math.Min(7f,Math.Max(4f,4.5f/cam.zoom));
                        UnreadDot(g,end-1,meta+4,dot,1.5f);
                    }
                    end-=bw+5;
                }
                if(selected){MapText(g,"当前",nodeMeta,green,end-32,meta,32,27);end-=36;}
                if(running||wait){
                    float badgeW=Math.Min(116,end-x-18);
                    using(var badge=Round(x+14,meta+1,badgeW,25,13))
                    using(var fill=new SolidBrush(wait?C("FFCF55"):runBadge))
                    using(var mark=new SolidBrush(wait?C("583800"):runBadgeInk)){
                        g.FillPath(fill,badge);
                        g.FillEllipse(mark,x+24,meta+10,7,7);
                        MapText(g,TaskLabel(t.id,badgeW<103),nodeMeta,mark.Color,x+36,meta,badgeW-24,27);
                    }
                }else{
                using(var pen=new Pen(a,1.45f)){
                    pen.LineJoin=LineJoin.Round;float l=x+17,m=meta+13;
                    if(t.parent!=""){
                        g.DrawLines(pen,new[]{new PointF(l+2,m-5),new PointF(l+2,m+1),new PointF(l+9,m+1),new PointF(l+9,m-3)});
                        g.DrawLine(pen,l+2,m,l+2,m+5);
                        g.DrawEllipse(pen,l,m+4,4,4);g.DrawEllipse(pen,l+7,m-7,4,4);
                    }else{
                        g.DrawPolygon(pen,new[]{new PointF(l,m-5),new PointF(l+12,m-5),new PointF(l+12,m+4),
                            new PointF(l+6,m+4),new PointF(l+2,m+7),new PointF(l+2,m+4),new PointF(l,m+4)});
                    }
                }
                float space=end-x-35;
                string subtitle=n.subtitle;
                if(space<100){
                    subtitle=subtitle.Replace("  ·  "," ");
                    if(space<80&&subtitle.Contains(" "))subtitle=subtitle.Substring(subtitle.LastIndexOf(' ')+1);
                }
                MapText(g,subtitle,nodeMeta,a,x+35,meta,space,27);
                }
            }
            using(var b=new SolidBrush(path?green:edge))g.FillEllipse(b,x-3.5f,n.mid-3.5f,7,7);
        }
        if(Foldable(t)){
            using(var pen=new Pen(root?pine:green,1.4f)){
                float l=x+w,m=n.mid;
                using(var fill=new SolidBrush(surface))g.FillEllipse(fill,l-10,m-10,20,20);g.DrawEllipse(pen,l-10,m-10,20,20);
                g.DrawLine(pen,l-4,m,l+4,m);if(fold.Contains(t.id))g.DrawLine(pen,l,m-4,l,m+4);
            }
        }
    }
    void DrawGraph(Graphics g){
        var clip=MapBody;
        if(!g.ClipBounds.IntersectsWith(clip))return;
        using(var bg=new SolidBrush(paper))g.FillRectangle(bg,clip);
        if(cam==null){LabelAt(g,status==""?"暂无项目或会话":status,normal,dim,clip.Left+8,Center.Y-20,clip.Width-16,40,true);return;}
        var gs=g.Save();g.SetClip(clip,CombineMode.Intersect);
        float z=cam.zoom,ox=Center.X-z*cam.x,oy=Center.Y-z*cam.y;
        float spacing=24*z;
        while(spacing<16)spacing*=2;
        while(spacing>35)spacing/=2;
        int step=(int)Math.Round(spacing);
        if(dots==null||dots.Width!=step){
            if(dots!=null)dots.Dispose();dots=new Bitmap(step,step);
            using(var tile=Graphics.FromImage(dots)){
                tile.Clear(paper);tile.SmoothingMode=SmoothingMode.AntiAlias;
                using(var b=new SolidBrush(grid))tile.FillEllipse(b,2,2,1.65f,1.65f);
            }
        }
        using(var b=new TextureBrush(dots)){b.TranslateTransform((int)ox%step,(int)oy%step);g.FillRectangle(b,clip);}
        var dirty=g.ClipBounds;
        var area=new RectangleF((dirty.Left-ox)/z-16,(dirty.Top-oy)/z-16,dirty.Width/z+32,dirty.Height/z+32);
        g.TranslateTransform(ox,oy);g.ScaleTransform(z,z);
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        Node active;index.TryGetValue(current,out active);
        var path=new HashSet<Node>();
        for(Node n=active;n!=null;n=n.parent)path.Add(n);
        Color connector=night?C("47836F"):green;
        using(var projectPen=new Pen(connector,Math.Max(2.2f,1.3f/z)))
        using(var regular=new Pen(edge,Math.Max(1.5f,1/z)))using(var accent=new Pen(connector,Math.Max(2,1.5f/z))){
            foreach(var n in nodes){
                var p=n.parent;if(p==null)continue;
                float x=p.box.Right,y=p.mid,end=n.box.Left;
                if(x>area.Right||end<area.Left||Math.Max(y,n.mid)<area.Top||Math.Min(y,n.mid)>area.Bottom)continue;
                g.DrawBezier(n.data.header?projectPen:path.Contains(n)?accent:regular,x,y,x+Gap*.54f,y,end-Gap*.54f,n.mid,end,n.mid);
            }
        }
        foreach(var n in nodes)if(n.box.IntersectsWith(area))DrawCard(g,n,n==active,path.Contains(n));
        DrawProjectDrag(g);
        g.Restore(gs);DragLink(g);
    }
    void TargetIcon(Graphics g,int x,int y,Color c){
        using(var p=new Pen(c,1.45f))using(var b=new SolidBrush(c)){
            g.DrawEllipse(p,x-6,y-6,12,12);g.FillEllipse(b,x-2,y-2,4,4);
            g.DrawLine(p,x-9,y,x-6,y);g.DrawLine(p,x+6,y,x+9,y);
            g.DrawLine(p,x,y-9,x,y-6);g.DrawLine(p,x,y+6,x,y+9);
        }
    }
    void PaintMap(Graphics g){
        int w=Width,h=Height,y=h-Foot,z=w-232;
        DrawGraph(g);
        if(MapBody.Contains(Rectangle.Round(g.ClipBounds)))return;
        using(var pen=new Pen(border)){
            g.DrawLine(pen,1,Bar-1,w-2,Bar-1);g.DrawLine(pen,1,y,w-2,y);
            if(!Compact)g.DrawLine(pen,131,22,131,46);
            if(!Compact)g.DrawLine(pen,w-113,23,w-113,45);
        }
        WindowIcons(g);
        if(Compact)SmallBar(g);else{
        DrawMoveHandle(g);Logo(g,21,26);LabelAt(g,"会话画布",head,ink,51,0,78,Bar);
        Rectangle sel=ProjectButton;
        Box(g,soft,sel.Left,sel.Top,sel.Width,sel.Height,18);
        LabelAt(g,"项目导航  ·  "+projects.Count,bold,pine,sel.Left+13,sel.Top,sel.Width-46,sel.Height);
        using(var p=new Pen(dim,1.5f)){
            int a=sel.Right-18;g.DrawLines(p,new[]{new Point(a-4,32),new Point(a,36),new Point(a+4,32)});
            for(int i=-1;i<=1;i++){g.DrawLine(p,w-171,34+i*5,w-159,34+i*5);g.DrawLine(p,w-176,34+i*5,w-175,34+i*5);}

        }
        TargetIcon(g,w-296,34,current==""?dim:green);
        LabelAt(g,"定位当前",normal,current==""?dim:green,w-279,0,68,Bar);
        LabelAt(g,"列表",normal,ink,w-151,0,38,Bar);

        }
        if(ProjectMotion)LabelAt(g,overProject==null?"放到空白处 · 顶层项目":Descends(overProject,pickedProject)?"不能放到子项目下":"移到「"+index[overProject].data.name+"」下",small,green,16,y,z-22,Foot);
        else if(feedback!="")LabelAt(g,feedback,small,green,16,y,z-22,Foot);
        else if(status==""){
            using(var b=new SolidBrush(green))g.FillEllipse(b,22,y+26,7,7);
            LabelAt(g,"本机同步",small,dim,36,y,73,Foot);
            if(w>585)LabelAt(g,"单击看侧边聊天  ·  双击打开  ·  右键平移",small,dim,116,y,w-356,Foot);
        }else LabelAt(g,status,small,dim,21,y,z-36,Foot);
        Box(g,soft,z,y+10,149,37,18);
        LabelAt(g,"−",head,pine,z,y+10,40,37,true);
        LabelAt(g,cam==null?"—":Math.Round(cam.zoom*100)+"%",bold,pine,z+40,y+10,69,37,true);
        LabelAt(g,"+",head,pine,z+109,y+10,40,37,true);
        LabelAt(g,"适应",normal,green,w-76,y,63,Foot,true);
    }
    string ActionAt(Point p){
        if(p.Y<Bar){
            if(ProjectButton.Contains(p))return "project";
            if(p.X>=Width-41)return "slim";
            if(p.X>=Width-77)return "max";
            if(p.X>=Width-113)return "menu";
            if(Compact){
                if(p.X>=Width-161)return "list";
                return p.X>=Width-211?"locate":"";
            }

            if(p.X>=Width-193)return "list";
            if(p.X>=Width-316)return "locate";
        }else if(p.Y>=Height-Foot){
            int x=p.X-(Width-232);
            if(x>=149)return "fit";
            if(x>=109)return "in";
            if(x>=40)return "reset";
            if(x>=0)return "out";
            if(p.X<=116||status!="")return "refresh";
        }
        return "";
    }
    void BeginMap(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left&&e.Button!=MouseButtons.Middle&&e.Button!=MouseButtons.Right)return;
        if(!MapBody.Contains(e.Location)){
            switch(ActionAt(e.Location)){
                case "project":ProjectMenu();break;
                case "max":ToggleMax();break;
                case "slim":Slim();break;
                case "list":SwitchMode();break;
                case "menu":MenuAt(e.Location);break;
                case "locate":Locate();break;
                case "refresh":status="正在刷新…";Send("refresh");Invalidate();break;
                case "fit":FitMap();Changed();break;
                case "in":ZoomAt(Center,1.2f);break;
                case "out":ZoomAt(Center,1/1.2f);break;
                case "reset":if(cam!=null)ZoomAt(Center,1/cam.zoom);break;
            }
            return;
        }
        if(cam==null)return;
        rightPan=e.Button==MouseButtons.Right;
        pressed=e.Location;originX=cam.x;originY=cam.y;
        Node node=Hit(pressed);
        pressedId=node!=null&&e.Button==MouseButtons.Left?node.data.id:null;
        pickedProject=pressedId!=null&&node.data.header&&!OnFold(node,World(pressed))?node.data.id:null;
        moving=pressedId!=null&&!node.data.header&&(ModifierKeys&Keys.Shift)!=0?node.data:null;
        dropTarget=null;moved=false;mapHeld=true;Capture=true;tips.Hide(this);
    }
    void DirtyCard(Node n){
        if(n==null||cam==null)return;
        RectangleF box=n.box;
        var dirty=new RectangleF(Center.X+(box.X-cam.x)*cam.zoom-5,
            Center.Y+(box.Y-cam.y)*cam.zoom-5,box.Width*cam.zoom+10,box.Height*cam.zoom+12);
        Invalidate(Rectangle.Ceiling(dirty));
    }
    void MoveMap(MouseEventArgs e){
        if(mapHeld&&cam!=null){
            int dx=e.X-pressed.X,dy=e.Y-pressed.Y;
            if(!moved&&Math.Abs(dx)<4&&Math.Abs(dy)<4)return;
            moved=true;mapHover=null;Cursor=Cursors.SizeAll;
            if(pickedProject!=null){PreviewProject(e.Location);Invalidate(new Rectangle(0,Height-Foot,Width,Foot));return;}
            if(moving!=null){
                pointer=e.Location;var target=Hit(pointer);
                dropTarget=target!=null&&CanParent(moving,target.data)?target.data:null;
                Cursor=dropTarget!=null?Cursors.Cross:Cursors.No;
                Invalidate(MapBody);return;
            }
            cam.x=originX-dx/cam.zoom;cam.y=originY-dy/cam.zoom;cam.fit=false;cfg.mapProject=null;
            Invalidate(MapBody);return;
        }
        var node=Hit(e.Location);
        if(node!=mapHover){
            DirtyCard(mapHover);DirtyCard(node);mapHover=node;
        }
        string hint="";
        if(node!=null){
            var t=node.data;var pos=World(e.Location);
            hint=t.header&&!OnFold(node,pos)?"拖动移动项目，放到其他项目上建立层级（仅画布）":OnFold(node,pos)?(fold.Contains(t.id)?"展开 ":"折叠 ")+t.name:
                SideHint(t.id)+"双击打开 · "+t.name+(t.parentHint==""?"":"\n"+t.parentHint);
        }else switch(ActionAt(e.Location)){
            case "locate":hint=current==""?"当前标题无法唯一匹配":"定位当前会话";break;
            case "list":hint="切换到窄列表";break;
            case "project":hint="在画布中定位项目";break;
            case "in":hint="放大";break;
            case "out":hint="缩小";break;
            case "fit":hint="适应画布  Ctrl+0";break;
            case "reset":hint="恢复 100%";break;
            case "max":hint=MaxCanvas?"还原窗口":"最大化画布";break;
            case "slim":hint="收起会话树";break;
            case "menu":hint="更多选项";break;
            case "refresh":hint="刷新会话";break;
        }
        if(node!=null)hint=UnreadHint(node.data.id)+hint;
        if(node!=null&&Running(node.data))hint="运行中 · "+hint;
        if(node!=null&&todos.Contains(node.data.id))hint="待办 · "+hint;
        if(hint!=tooltip){tooltip=hint;tips.SetToolTip(this,hint);}
        Cursor=node!=null&&node.data.header&&!OnFold(node,World(e.Location))?Cursors.SizeAll:hint!=""?Cursors.Hand:MapBody.Contains(e.Location)?Cursors.SizeAll:Cursors.Default;
    }
    void CancelMap(){
        pickedProject=overProject=null;moving=dropTarget=null;mapHeld=false;pressedId=null;Capture=false;mapHover=null;Cursor=Cursors.Default;
    }
    protected override void OnMouseCaptureChanged(EventArgs e){
        if(!Capture&&resizingWork)EndWorkGrip();
        if(!Capture&&resizingPlan)EndPlanGrip();
        if(!Capture&&miniHeld){miniHeld=false;Changed();}
        if(!Capture&&dragKey!=null){workPress=dragKey=dropKey=null;draggingTask=false;Invalidate();}
        if(!Capture&&windowHeld)FinishWindowMove(false);
        if(!Capture&&grip!=0)EndGrip();
        if(!Capture&&mapHeld){pickedProject=overProject=null;moving=dropTarget=null;mapHeld=false;pressedId=null;if(moved)Changed();}
        base.OnMouseCaptureChanged(e);
    }
    void EndMap(MouseEventArgs e){
        var id=pressedId;bool dragged=moved||Math.Abs(e.X-pressed.X)>=4||Math.Abs(e.Y-pressed.Y)>=4;
        if(rightPan){
            if(dragged)MoveMap(e);
            CancelMap();
            if(dragged)Changed();
            else if(e.Button==MouseButtons.Right){
                var at=Hit(pressed);
                if(at!=null)NodeMenu(at,pressed);else MenuAt(pressed);
            }
            return;
        }
        if(pickedProject!=null&&dragged){CommitProject(e.Location);return;}
        if(moving!=null){
            var target=Hit(e.Location);var src=moving;
            bool valid=dragged&&target!=null&&CanParent(src,target.data);
            CancelMap();Invalidate();
            if(valid)Reparent(src.id,target.data.header?"":target.data.id);
            else if(dragged&&target!=null){feedback="请在同项目内调整，且不能指向自身或后代";expires=DateTime.UtcNow.AddSeconds(4);}
            return;
        }
        CancelMap();
        if(dragged){Changed();return;}
        var n=Hit(e.Location);
        if(n==null||n.data.id!=id||e.Button!=MouseButtons.Left)return;
        var t=n.data;var q=World(e.Location);
        if(t.header||OnFold(n,q)){ToggleNode(n);return;}
        bool opening=doublePress&&lastThreadClick==t.id;
        ConversationClick(t.id);
        if(!opening)RequestSides(t.id,e.Location);
    }
}
