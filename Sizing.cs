using System;
using System.Windows.Forms;
using System.Drawing;

partial class Dock {
    const int Corner=20;
    static void RoundWindow(Control window,int radius){
        if(window.Width<3||window.Height<3)return;
        if(radius==0){window.Region=null;return;}
        using(var shape=Round(0,0,window.Width,window.Height,radius))
            window.Region=new Region(shape);
    }
    void UpdateCorners(){RoundWindow(this,MaxCanvas?0:Corner);}
    bool MaxCanvas {get{return cfg.canvas&&!cfg.slim&&cfg.maximized;}}
    void ToggleMax(){
        cfg.maximized=!cfg.maximized;Follow();UpdateCorners();Changed();
    }
    void WindowIcons(Graphics g){
        using(var p=new Pen(dim,1.45f)){
            int x=Width-59;
            if(MaxCanvas){
                g.DrawLines(p,new[]{new Point(x-3,30),new Point(x-3,27),new Point(x+7,27),new Point(x+7,37),new Point(x+4,37)});
                g.DrawRectangle(p,x-6,31,10,10);
            }else g.DrawRectangle(p,x-6,28,12,12);
            g.DrawLine(p,Width-29,34,Width-17,34);
        }
        LabelAt(g,"···",head,dim,Width-113,0,36,Bar,true);
    }
    bool windowHeld,windowMoved;
    Point dragOrigin,dragPointer,hostOrigin;
    bool WindowHandleAt(Point p){
        if(cfg.slim)return true;
        if(MapVisible)return p.Y>0&&p.Y<Bar&&ActionAt(p)=="";
        return p.Y>=0&&p.Y<45&&p.X<Width-(point==""?125:76);
    }
    bool BeginWindowMove(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left||!WindowHandleAt(e.Location))return false;
        if(MapVisible&&e.Clicks==2){ToggleMax();return true;}
        if(MaxCanvas)return true;
        windowHeld=true;windowMoved=false;dragOrigin=Location;dragPointer=PointToScreen(e.Location);
        Capture=true;tips.Hide(this);return true;
    }
    void MoveWindowTo(Point p){
        int dx=p.X-dragPointer.X,dy=p.Y-dragPointer.Y;
        if(!windowMoved&&Math.Abs(dx)<4&&Math.Abs(dy)<4)return;
        windowMoved=true;Cursor=Cursors.SizeAll;
        Location=new Point(dragOrigin.X+dx,dragOrigin.Y+dy);
    }
    void FinishWindowMove(bool clicked){
        windowHeld=false;Capture=false;Cursor=Cursors.Default;
        if(windowMoved){
            cfg.detached=true;cfg.dragX=Left-hostOrigin.X;cfg.dragY=Top-hostOrigin.Y;
            Follow();Changed();
        }else if(clicked&&cfg.slim)Slim();
    }
    void RestoreAnchor(){
        cfg.detached=false;Follow();Changed();
    }
    Rectangle FloatingBounds(int width,int height){
        var result=new Rectangle(hostOrigin.X+cfg.dragX,hostOrigin.Y+cfg.dragY,width,height);
        var a=Screen.FromRectangle(result).WorkingArea;
        result.Width=Math.Min(a.Width,width);result.Height=Math.Min(a.Height,height);
        result.X=Math.Max(a.Left,Math.Min(a.Right-result.Width,result.X));
        result.Y=Math.Max(a.Top,Math.Min(a.Bottom-result.Height,result.Y));
        return result;
    }
    void DrawMoveHandle(Graphics g){
        if(Compact||MaxCanvas)return;
        int l=ProjectButton.Right,r=Width-316;if(r-l<22)return;
        int x=(l+r)/2;
        using(var b=new SolidBrush(edge)){
            for(int i=-1;i<=1;i++)for(int j=0;j<2;j++)g.FillEllipse(b,x+j*5-4,33+i*5,2.7f,2.7f);
        }
    }
    const int InitialWidth=760,InitialHeight=600;
    int grip;
    Point gripStart;
    Size initialSize;
    Rectangle limit;
    void DockCanvas(Rectangle area,int hostLeft,ref int x,ref int y,ref int width,ref int h){
        int requested=cfg.windowWidth>0?cfg.windowWidth:InitialWidth;
        int tall=cfg.windowHeight>0?cfg.windowHeight:InitialHeight;
        width=Math.Min(area.Width,Math.Max(420,requested));
        h=Math.Min(h,Math.Max(320,tall));
        // Keep the left edge fixed while resizing. The saved size survives clamp on small monitors.
        x=Math.Max(area.Left,Math.Min(area.Right-width,hostLeft-260));
    }
    int EdgeAt(Point p){
        if(!cfg.canvas||cfg.slim||MaxCanvas)return 0;
        if(p.X>=Width-21&&p.Y>=Height-21)return 3;
        return (p.X>=Width-7?1:0)|(p.Y>=Height-7?2:0);
    }
    bool BeginGrip(MouseEventArgs e){
        if(e.Button!=MouseButtons.Left||EdgeAt(e.Location)==0)return false;
        grip=EdgeAt(e.Location);gripStart=PointToScreen(e.Location);initialSize=Size;
        limit=Screen.FromHandle(Handle).WorkingArea;
        RECT rect;
        if(!cfg.detached&&host!=IntPtr.Zero&&GetWindowRect(host,out rect))
            limit.Height=Math.Min(limit.Bottom,rect.b)-limit.Top;
        Capture=true;tips.Hide(this);return true;
    }
    bool SizeMove(MouseEventArgs e){
        if(mapHeld)return false;
        int edge=grip!=0?grip:EdgeAt(e.Location);
        if(edge==0)return false;
        Cursor=edge==3?Cursors.SizeNWSE:edge==1?Cursors.SizeWE:Cursors.SizeNS;
        if(grip==0)return true;
        Point q=PointToScreen(e.Location);
        int w=(grip&1)==0?initialSize.Width:Math.Max(420,Math.Min(limit.Right-Left,initialSize.Width+q.X-gripStart.X));
        int h=(grip&2)==0?initialSize.Height:Math.Max(320,Math.Min(limit.Bottom-Top,initialSize.Height+q.Y-gripStart.Y));
        Size=new Size(w,h);
        return true;
    }
    void EndGrip(){
        if(grip==0)return;
        if((grip&1)!=0)cfg.windowWidth=Width;
        if((grip&2)!=0)cfg.windowHeight=Height;
        grip=0;Capture=false;Cursor=Cursors.Default;Changed();
    }
    void GripMark(Graphics g){
        if(MaxCanvas)return;
        using(var p=new Pen(edge,1.45f))
            for(int i=5;i<=14;i+=4)g.DrawLine(p,Width-i-2,Height-4,Width-4,Height-i-2);
    }
    bool Compact {get{return Width<630;}}
    void SmallBar(Graphics g){
        int w=Width;
        Logo(g,16,26);
        var sel=ProjectButton;
        Box(g,soft,sel.Left,sel.Top,sel.Width,sel.Height,18);
        LabelAt(g,"项目导航  ·  "+projects.Count,bold,pine,sel.Left+10,sel.Top,sel.Width-37,sel.Height);
        using(var p=new Pen(dim,1.5f)){
            int a=sel.Right-16;g.DrawLines(p,new[]{new Point(a-4,32),new Point(a,36),new Point(a+4,32)});

        }
        TargetIcon(g,w-186,34,current==""?dim:green);
        LabelAt(g,"列表",normal,ink,w-161,0,48,Bar,true);

    }
}
