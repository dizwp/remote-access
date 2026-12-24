namespace RemoteClient;

internal sealed class Workspace : Form
{
    readonly FlowLayoutPanel tabs=new(){Dock=DockStyle.Top,Height=44,AutoScroll=true,WrapContents=false,BackColor=Color.FromArgb(18,23,33)};
    readonly Panel canvas=new(){Dock=DockStyle.Fill};
    readonly Dictionary<Form1,Button> pages=new();
    Form1? active;
    public Workspace(){
        Text="Remote Access 2.1";
        Shown+=ReleaseCheck.OnShown;
        ClientSize=new Size(1320,810); MinimumSize=new Size(1020,540);
        Controls.Add(canvas);Controls.Add(tabs);
        var add=Tab("+",54);var close=Tab("×",54);
        add.Click+=(_,_)=>AddPage();
        close.Click+=(_,_)=>{
            if(active==null)return;
            var old=active;
            if(old.Busy && MessageBox.Show(this,"Завершить сеанс? / End session?",Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            var tab=pages[old];pages.Remove(old);active=null;old.Close();old.Dispose();tab.Dispose();
            if(pages.Count==0)AddPage();else SelectPage(pages.Keys.Last());
        };
        Deactivate+=(_,_)=>active?.LoseFocus();
        FormClosing+=(_,_)=>{foreach(var page in pages.Keys.ToArray())page.Close();};
        AddPage();
    }
    Button Tab(string text,int width){
        var b=new Button{Text=text,Width=width,Height=36,BackColor=Color.FromArgb(36,44,60),ForeColor=Color.White,FlatStyle=FlatStyle.Flat};
        b.FlatAppearance.BorderSize=0;tabs.Controls.Add(b);return b;
    }
    void AddPage(){
        var page=new Form1{TopLevel=false,FormBorderStyle=FormBorderStyle.None,Dock=DockStyle.Fill};
        var b=Tab("Remote Access",160);
        b.Click+=(_,_)=>SelectPage(page);
        page.TextChanged+=(_,_)=>b.Text=page.Text;
        pages.Add(page,b);canvas.Controls.Add(page);SelectPage(page);
    }
    void SelectPage(Form1 next){
        if(active==next)return;
        if(active!=null){active.LoseFocus();active.Hide();pages[active].BackColor=Color.FromArgb(36,44,60);}
        active=next;next.Show();next.BringToFront();pages[next].BackColor=Color.Teal;
    }
    public void ShowTabs(bool value)=>tabs.Visible=value;
}

