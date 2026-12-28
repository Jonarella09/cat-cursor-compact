using System.Drawing.Drawing2D;
using T=CatTheme;

// Share the cat-size rail's pointer capture, keyboard steps and accessibility.
// Keep direct numeric entry for people who know an exact size.
internal sealed class TuningRail:CanvasPanel {
    readonly SizeRail rail;
    readonly TextBox inputBox;
    readonly int min,max;
    bool editing;
    internal event EventHandler? ValueChanged;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Value {
        get=>rail.Value;
        set{
            int n=Math.Clamp(value,min,max);
            bool changed=n!=rail.Value;
            rail.Value=n;
            if(!editing&&inputBox.Text!=n.ToString())inputBox.Text=n.ToString();
            if(changed)ValueChanged?.Invoke(this,EventArgs.Empty);
        }
    }
    internal TuningRail(string name,int min,int max,string unit=""){
        this.min=min;this.max=max;BackColor=T.Paper;AccessibleName=name;
        rail=new SizeRail(name,v=>Value=v,()=>{},min,max,unit);
        inputBox=new TextBox{Text=min.ToString(),BorderStyle=BorderStyle.None,MaxLength=3,
            BackColor=T.Panel,ForeColor=T.Ink,TextAlign=HorizontalAlignment.Center,
            AccessibleName=name+" value",AccessibleDescription=$"Enter a value from {min} to {max}."};
        Controls.AddRange([rail,inputBox]);inputBox.TabIndex=1;
        inputBox.KeyPress+=(_,e)=>e.Handled=!char.IsControl(e.KeyChar)&&!char.IsAsciiDigit(e.KeyChar);
        inputBox.TextChanged+=(_,_)=>{
            if(int.TryParse(inputBox.Text,out int n)&&n>=min&&n<=max){
                editing=true;try{Value=n;}finally{editing=false;}
            }
        };
        void Commit(){if(int.TryParse(inputBox.Text,out int n))Value=n;inputBox.Text=Value.ToString();}
        inputBox.Leave+=(_,_)=>{Commit();Invalidate();};
        inputBox.Enter+=(_,_)=>{inputBox.SelectAll();Invalidate();};
        inputBox.KeyDown+=(_,e)=>{
            if(e.KeyCode==Keys.Enter){Commit();rail.Focus();e.SuppressKeyPress=true;}
            if(e.KeyCode is Keys.Up or Keys.Down){Value+=e.KeyCode==Keys.Up?1:-1;e.SuppressKeyPress=true;}
        };
    }
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);
        if(inputBox==null)return;
        int u(double x)=>this.U(x);
        rail.SetBounds(0,0,Math.Max(1,Width-u(51)),Height);
        inputBox.SetBounds(Width-u(46),(Height-inputBox.PreferredHeight)/2,u(39),inputBox.PreferredHeight);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        int u(double x)=>this.U(x);
        Desk.Box(g,new Rectangle(Width-u(51),u(2),u(49),Height-u(5)),T.Panel,u(7),inputBox.Focused?T.Accent:T.Line,inputBox.Focused?u(2):1);
    }
}
