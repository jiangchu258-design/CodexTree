using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

class BoardAnchor {
    public float x{get;set;} public float y{get;set;}
    public BoardAnchor(){}
    public BoardAnchor(float left,float mid){x=left;y=mid;}
}

partial class Dock {
    Dictionary<string,string> ProjectLinks{
        get{return cfg.projectParents??(cfg.projectParents=new Dictionary<string,string>());}
    }
    Dictionary<string,BoardAnchor> Anchors{
        get{return cfg.projectLocations??(cfg.projectLocations=new Dictionary<string,BoardAnchor>());}
    }
    readonly Dictionary<string,List<Entry>> childProjects=new Dictionary<string,List<Entry>>();
    readonly Dictionary<string,string> upper=new Dictionary<string,string>();
    bool Descends(string id,string ancestor){
        while(id!=null){
            if(id==ancestor)return true;
            string next;
            if(!upper.TryGetValue(id,out next))break;
            id=next;
        }
        return false;
    }
    bool Reveal(string id){
        bool changed=fold.Remove(id);
        string next;
        while(upper.TryGetValue(id,out next)){
            id=next;changed|=fold.Remove(id);
        }
        return changed;
    }
    bool Foldable(Entry t){
        List<Entry> children;
        return t.children.Count>0||(t.header&&childProjects.TryGetValue(t.id,out children)&&children.Count>0);
    }
    void MakeProjectLinks(){
        upper.Clear();childProjects.Clear();
        foreach(var g in projects)childProjects[g.id]=new List<Entry>();
        foreach(var g in projects){
            string pid;
            if(ProjectLinks.TryGetValue(g.id,out pid)&&pid!=null&&childProjects.ContainsKey(pid)&&!Descends(pid,g.id)){
                upper[g.id]=pid;childProjects[pid].Add(g);
            }
        }
    }
    void BuildForest(){
        MakeProjectLinks();
        var blocks=new List<TreeBlock>();
        foreach(var topProject in projects.Where(p=>!upper.ContainsKey(p.id))){
            var block=new TreeBlock{first=nodes.Count,w=RootW};
            var todo=new Stack<Entry>();todo.Push(topProject);
            while(todo.Count>0){
                var g=todo.Pop();string pid;
                Node parent=upper.TryGetValue(g.id,out pid)?index[pid]:null;
                var root=new Node{data=g,parent=parent,box=new RectangleF(parent==null?0:parent.box.Right+Gap,0,RootW,CardH)};
                if(parent==null)block.root=root;else parent.children.Add(root);
                nodes.Add(root);index.Add(g.id,root);
                block.w=Math.Max(block.w,root.box.Right);
                LocalTree(g);
                foreach(var t in mapLines){
                    Node owner=t.up==null?root:index[t.up.id];
                    var n=ThreadNode(owner,t);
                    string date="";
                    if(t.updated>0&&t.updated<253402300799L)
                        date=DateTimeOffset.FromUnixTimeSeconds(t.updated).LocalDateTime.ToString("MM/dd");
                    n.subtitle=(Links.ContainsKey(t.id)?"自定义":t.archived?"已归档":t.parentHint!=""?"跨项目":t.parent!=""?"分支":"会话")+
                        (date==""?"":"  ·  "+date);
                    owner.children.Add(n);nodes.Add(n);index.Add(t.id,n);
                    block.w=Math.Max(block.w,n.box.Right);
                }
                var children=childProjects[g.id];
                root.subtitle=g.children.Count+" 个会话  ·  "+(children.Count>0?children.Count+" 个子项目":g.children.Count(c=>mapById[c.id].up!=null)+" 条分支");
                if(!fold.Contains(g.id))for(int j=children.Count-1;j>=0;j--)todo.Push(children[j]);
            }
            block.end=nodes.Count;
            // Measure subtrees bottom-up, then allocate a disjoint vertical band per child.
            for(int i=block.end-1;i>=block.first;i--){
                var n=nodes[i];
                n.span=Math.Max(n.box.Height,n.children.Sum(c=>c.span+29)-29);
            }
            block.h=block.root.span;
            for(int i=block.first;i<block.end;i++){
                var n=nodes[i];
                float top=n.box.Y;
                n.box.Y=top+(n.span-n.box.Height)/2;
                float y=top+(n.span-(n.children.Sum(c=>c.span+29)-29))/2;
                foreach(var child in n.children){child.box.Y=y;y+=child.span+29;}
            }
            blocks.Add(block);
        }
        Pack(blocks);
        foreach(var block in blocks){
            var root=block.root;BoardAnchor anchor;
            if(!Anchors.TryGetValue(root.data.id,out anchor)||anchor==null)continue;
            float dx=anchor.x-root.box.X,dy=anchor.y-root.mid;
            for(int k=block.first;k<block.end;k++)nodes[k].box.Offset(dx,dy);
        }
        if(Anchors.Count>0)SeparateBlocks(blocks);
        // Every project's bounds include all of its displayed descendants.
        projectBounds.Clear();graph=RectangleF.Empty;
        for(int i=nodes.Count-1;i>=0;i--){
            var n=nodes[i];string id=n.data.header?n.data.id:n.data.project;
            GrowProject(id,n.box);
            if(n.data.header&&n.parent!=null)GrowProject(n.parent.data.id,projectBounds[id]);
            graph=graph.IsEmpty?n.box:RectangleF.Union(graph,n.box);
        }
    }
    // Keep the just-dropped tree under the pointer. Shift only intersecting neighbors.
    void SeparateBlocks(List<TreeBlock> blocks){
        var occupied=new List<RectangleF>();
        foreach(var b in blocks.OrderByDescending(t=>t.root.data.id==cfg.lastPlaced)){
            var area=new RectangleF(b.root.box.Left,nodes[b.first].box.Top,b.w,b.h);
            for(int i=b.first+1;i<b.end;i++)area.Y=Math.Min(area.Y,nodes[i].box.Y);
            area.Inflate(28,28);
            if(occupied.Any(r=>r.IntersectsWith(area))){
                float dist=float.MaxValue,dx=0,dy=0;
                foreach(var r in occupied){
                    foreach(var delta in new[]{new PointF(0,r.Top-area.Bottom-1),new PointF(0,r.Bottom-area.Top+1),
                        new PointF(r.Left-area.Right-1,0),new PointF(r.Right-area.Left+1,0)}){
                        float d=Math.Abs(delta.X)+Math.Abs(delta.Y);
                        if(d>=dist)continue;
                        RectangleF candidate=area;candidate.Offset(delta);
                        if(occupied.Any(test=>test.IntersectsWith(candidate)))continue;
                        dx=delta.X;dy=delta.Y;dist=d;
                    }
                }
                area.Offset(dx,dy);
                for(int i=b.first;i<b.end;i++)nodes[i].box.Offset(dx,dy);
            }
            occupied.Add(area);
        }
    }
    void GrowProject(string id,RectangleF box){
        RectangleF currentBox;
        projectBounds[id]=projectBounds.TryGetValue(id,out currentBox)?RectangleF.Union(currentBox,box):box;
    }
    void PinLayout(){
        foreach(var n in nodes)if(n.parent==null)Anchors[n.data.id]=new BoardAnchor(n.box.Left,n.mid);
    }
    bool SetProjectParent(string id,string target,BoardAnchor pos){
        if(!childProjects.ContainsKey(id)||target!=null&&(!childProjects.ContainsKey(target)||Descends(target,id)))return false;
        PinLayout();
        if(target==null){
            ProjectLinks.Remove(id);
            if(pos!=null)Anchors[id]=pos;
            else{
                Node n;
                if(index.TryGetValue(id,out n))Anchors[id]=new BoardAnchor(n.box.Left,n.mid);
            }
        }else{
            ProjectLinks[id]=target;Anchors.Remove(id);Reveal(target);
        }
        string top=target??id,ancestor;
        while(upper.TryGetValue(top,out ancestor))top=ancestor;
        cfg.lastPlaced=top;
        cam.fit=false;
        Build();PinLayout();
        if(target!=null){
            RectangleF parentBox=projectBounds[target];
            if(!MapBody.Contains(ToViewport(index[id].box.Left+RootW/2,index[id].mid)))FocusRect(parentBox,false);
        }
        Changed();return true;
    }
    Point ToViewport(float x,float y){
        return new Point((int)Math.Round(Center.X+(x-cam.x)*cam.zoom),(int)Math.Round(Center.Y+(y-cam.y)*cam.zoom));
    }
    void ProjectOptions(ContextMenuStrip menu,Entry t){
        var parents=new ToolStripMenuItem("项目上级（仅画布）");
        parents.DropDownItems.Add("移到顶层",null,(s,e)=>SetProjectParent(t.id,null,null)).Enabled=upper.ContainsKey(t.id);
        parents.DropDownItems.Add(new ToolStripSeparator());
        foreach(var project in projects.Where(p=>!Descends(p.id,t.id))){
            var parent=project;
            var item=new ToolStripMenuItem(ClipName(parent));
            string pid;item.Checked=upper.TryGetValue(t.id,out pid)&&pid==parent.id;
            item.Click+=(s,e)=>SetProjectParent(t.id,parent.id,null);
            parents.DropDownItems.Add(item);
        }
        menu.Items.Add(parents);
    }
    string pickedProject,overProject;
    float deltaX,deltaY;
    bool ProjectMotion {get{return pickedProject!=null&&moved;}}
    string ProjectAt(Point p){
        if(!MapBody.Contains(p))return null;
        var q=World(p);
        for(int i=nodes.Count-1;i>=0;i--){
            var n=nodes[i];
            if(n.data.header&&n.data.id!=pickedProject&&n.box.Contains(q))return n.data.id;
        }
        return null;
    }
    void PreviewProject(Point p){
        deltaX=(p.X-pressed.X)/cam.zoom;deltaY=(p.Y-pressed.Y)/cam.zoom;
        overProject=ProjectAt(p);
        Cursor=overProject==null?Cursors.SizeAll:Descends(overProject,pickedProject)?Cursors.No:Cursors.Cross;
        Invalidate(MapBody);
    }
    void CommitProject(Point p){
        string id=pickedProject,target=ProjectAt(p);
        var n=index[id];
        var pos=new BoardAnchor(n.box.Left+(p.X-pressed.X)/cam.zoom,n.mid+(p.Y-pressed.Y)/cam.zoom);
        CancelMap();Invalidate();
        if(!MapBody.Contains(p))return;
        if(!SetProjectParent(id,target,pos)){
            feedback="不能把项目移到自己的子项目下";expires=DateTime.UtcNow.AddSeconds(4);
        }
    }
    void DrawProjectDrag(Graphics g){
        if(!ProjectMotion||!index.ContainsKey(pickedProject))return;
        RectangleF bounds=projectBounds[pickedProject];
        bounds.Offset(deltaX,deltaY);bounds.Inflate(10,10);
        Color highlight=overProject!=null&&Descends(overProject,pickedProject)?Color.Firebrick:green;
        using(var p=new Pen(highlight,2/cam.zoom))using(var b=new SolidBrush(Color.FromArgb(25,highlight))){
            p.DashStyle=DashStyle.Dash;
            g.FillRectangle(b,bounds);g.DrawRectangle(p,bounds.X,bounds.Y,bounds.Width,bounds.Height);
            if(overProject!=null){
                var box=index[overProject].box;box.Inflate(7,7);
                p.DashStyle=DashStyle.Solid;
                using(var path=Round(box.X,box.Y,box.Width,box.Height,14))g.DrawPath(p,path);
            }
        }
        var root=index[pickedProject];
        var state=g.Save();
        g.TranslateTransform(deltaX,deltaY);DrawCard(g,root,false,false);g.Restore(state);
    }
}
