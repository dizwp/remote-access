namespace RemoteClient;

public partial class Form1
{
    private readonly CheckBox autoQuality = new(){Text="Auto",AutoSize=true,ForeColor=Color.White,Checked=true,Margin=new Padding(4,5,8,2)};
    private static readonly string dataDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RemoteAccess2");
    private readonly string contacts=Path.Combine(dataDir,"contacts.txt");
    private readonly string history=Path.Combine(dataDir,"client.log");
    private static readonly bool en=Environment.GetCommandLineArgs().Contains("--en");
    private static string L(string ru,string eng)=>en?eng:ru;
    private void ToolsMenu(FlowLayoutPanel bar){
        var tools=new Button{Text="•••",Width=48,Height=28,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=Color.FromArgb(39,82,95)};
        var menu=new ContextMenuStrip();
        tools.Click+=(_,_)=>{
            menu.Items.Clear();
            menu.Items.Add(L("Сохранить адрес","Save address"),null,(_,_)=>SafeIO(()=>{
                var host=_txtHost.Text.Trim();
                if(Uri.CheckHostName(host)==UriHostNameType.Unknown)throw new IOException(L("Проверьте адрес","Invalid address"));
                Directory.CreateDirectory(dataDir);
                File.AppendAllText(contacts,$"{host}|{_numPort.Value}\n");
            }));
            SafeIO(()=>{
                if(File.Exists(contacts))foreach(var row in File.ReadLines(contacts).Distinct().TakeLast(20)){
                    var pair=row.Split('|');
                    if(pair.Length!=2||!int.TryParse(pair[1],out var port)||port<1||port>65535)continue;
                    menu.Items.Add(pair[0]+"  •  "+port,null,(_,_)=>{if(!_isConnected&&!_isConnecting){_txtHost.Text=pair[0];_numPort.Value=port;}});
                }
            });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L("История сеансов","Session history"),null,(_,_)=>SafeIO(()=>MessageBox.Show(this,File.Exists(history)?string.Join("\n",File.ReadLines(history).TakeLast(15)):"—","Remote Access")));
            menu.Items.Add(L("Очистить адреса и историю клиента","Clear addresses and history"),null,(_,_)=>SafeIO(()=>{
                if(MessageBox.Show(this,L("Удалить сохранённые адреса и историю клиента?","Delete addresses and history?"),"Remote Access",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                    File.Delete(contacts);File.Delete(history);
                }
            }));
            menu.Items.Add(L("Комната связи","Collaboration room"),null,(_,_)=>SafeIO(()=>{
                var dir=new DirectoryInfo(AppContext.BaseDirectory);
                while(dir!=null&&!File.Exists(Path.Combine(dir.FullName,"Room.html")))dir=dir.Parent;
                if(dir==null)throw new FileNotFoundException("Room.html");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(dir.FullName,"Room.html")){UseShellExecute=true});
            }));
            menu.Show(tools,0,tools.Height);
        };
        bar.Controls.Add(autoQuality);
        bar.Controls.Add(tools);
    }
    void SafeIO(Action task){try{task();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Remote Access");}}
    void Journal(string entry)=>SafeIO(()=>{Directory.CreateDirectory(dataDir);File.AppendAllText(history,$"{DateTime.Now:g}   {entry}\n");});
}
