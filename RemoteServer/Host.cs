using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
namespace RemoteServer;

internal sealed class Host : Form
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint vk);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    protected override void WndProc(ref Message m){
        if(m.Msg==0x312 && m.WParam.ToInt32()==77)session?.Cancel();
        base.WndProc(ref m);
    }
    static readonly bool english=Environment.GetCommandLineArgs().Contains("--en");
    static string L(string ru,string en)=>english?en:ru;
    readonly Button start = new(){Text=L("Создать приглашение","Create invitation"), Width=235, Height=42};
    readonly Button stop = new(){Text=L("Остановить","Stop"), Width=180, Height=42, Enabled=false};
    readonly ComboBox screens = new(){Width=440,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly TextBox ticket = new(){Width=440,ReadOnly=true,PlaceholderText=L("Одноразовое приглашение на 5 минут","Single-use invitation • 5 minutes")};
    readonly Label status = new(){Width=450,Height=65,Text=L("Сеанс не запущен","No active session")};
    CancellationTokenSource? session;
    public Host(){
        Shown+=ReleaseCheck.OnShown;
        Text=L("Remote Access 2.1   /   Показ экрана","Remote Access 2.1   /   Share screen");
        Font=new Font("Segoe UI",11); BackColor=Color.FromArgb(20,26,39); ForeColor=Color.White;
        ClientSize=new Size(510,370); AutoScaleMode=AutoScaleMode.Dpi;
        var box=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(25),AutoScroll=true};
        Controls.Add(box);
        foreach(var s in Screen.AllScreens) screens.Items.Add($"{s.DeviceName}   {s.Bounds.Width} × {s.Bounds.Height}  {(s.Primary?L("Основной","Primary"):L("Только просмотр","View only"))}");
        screens.SelectedIndex=Array.FindIndex(Screen.AllScreens,s=>s.Primary);
        box.Controls.AddRange([new Label{Text=L("REMOTE    /    02     •     Выберите экран","REMOTE    /    02     •     Choose display"),Width=440,Height=40},screens,
            new Label{Text=L("Передайте приглашение лично доверенному человеку","Only share the invitation with someone you trust"),Width=445,Height=38},ticket,start,stop,status]);
        start.BackColor=Color.Teal;stop.BackColor=Color.Firebrick;
        start.Click+=async (_,_)=>await Run();
        stop.Click+=(_,_)=>session?.Cancel();
        FormClosing+=(_,_)=>session?.Cancel();
    }
    static void Log(string value){
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RemoteAccess2");
        Directory.CreateDirectory(folder);
        File.AppendAllText(Path.Combine(folder,"history.log"),$"{DateTimeOffset.Now:o} {value}\n");
    }
    async Task Run(){
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        session=cancel; start.Enabled=screens.Enabled=false; stop.Enabled=true;
        try{
            var display=Screen.AllScreens[screens.SelectedIndex];
            using var key=RSA.Create(3072);
            var req=new CertificateRequest("CN=RemoteAccess",key,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            using var generated=req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1),DateTimeOffset.UtcNow.AddHours(8));
            // Windows Schannel requires a named key. The temporary key is removed on disposal.
            byte[] pfx=generated.Export(X509ContentType.Pfx);
            using var cert=X509CertificateLoader.LoadPkcs12(pfx,(string?)null,X509KeyStorageFlags.UserKeySet);
            CryptographicOperations.ZeroMemory(pfx);
            var secret=RandomNumberGenerator.GetBytes(24);
            using var listener=new TcpListener(IPAddress.Any,8888);
            listener.Start(1);
            ticket.Text=Convert.ToBase64String([..cert.GetCertHash(HashAlgorithmName.SHA256),..secret]);
            ticket.SelectAll();ticket.Focus();
            status.Text=L("Ожидание • TCP 8888 • Ctrl+C копирует выделенный код","Waiting • TCP 8888 • Ctrl+C copies the selected code");
            using var peer=await listener.AcceptTcpClientAsync(cancel.Token);
            listener.Stop();
            var ip=peer.Client.RemoteEndPoint;
            ticket.Clear();
            using var abort=cancel.Token.Register(()=>peer.Dispose());
            using var tls=new SslStream(peer.GetStream());
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            limit.CancelAfter(15000);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions{ServerCertificate=cert},limit.Token);
            var proof=new byte[24];
            await tls.ReadExactlyAsync(proof,limit.Token);
            if(!CryptographicOperations.FixedTimeEquals(proof,secret)){Log($"Denied {ip}");return;}
            Log($"Request {ip}");
            if(MessageBox.Show(this,L($"Разрешить {ip} видеть весь экран {display.DeviceName}?",$"Allow {ip} to see the entire display {display.DeviceName}?"),L("Подтверждение просмотра","Confirm screen sharing"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            bool control=display.Primary && MessageBox.Show(this,L("Разрешить также управление мышью и клавиатурой на компьютере? Выберите Нет для просмотра.","Also allow mouse and keyboard control of this computer? Choose No for view only."),L("Управление","Control"),MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
            cancel.Token.ThrowIfCancellationRequested();
            cancel.CancelAfter(TimeSpan.FromHours(1));
            TopMost=true;WindowState=FormWindowState.Normal;
            bool shortcut=RegisterHotKey(Handle,77,3,0x7B);
            status.Text=$"● {ip}  •  {(control?L("УПРАВЛЕНИЕ","CONTROL"):L("ПРОСМОТР","VIEW"))}  •  {L("до 1 часа","up to 1 hour")}";
            if(shortcut)status.Text+=L("\nCtrl + Alt + F12 — завершить","\nCtrl + Alt + F12 — stop");
            status.ForeColor=Color.Salmon;
            Log(status.Text);
            peer.NoDelay=true;
            tls.WriteTimeout=8000;
            tls.WriteByte(control?(byte)2:(byte)1);
            await Task.Run(()=>Program.HandleClientSession(peer,cancel.Token,tls,control,display));
        } catch(Exception e){ if(!cancel.IsCancellationRequested && !IsDisposed)MessageBox.Show(this,e.Message,L("Сеанс завершён","Session ended")); }
        finally{
            session=null;
            if(!IsDisposed){UnregisterHotKey(Handle,77);ticket.Clear();TopMost=false;start.Enabled=screens.Enabled=true;stop.Enabled=false;status.ForeColor=Color.White;status.Text=L("Сеанс завершён","Session ended");}
            try{Log("Closed");}catch(IOException){}
        }
    }
}




