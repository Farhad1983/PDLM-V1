using System.Text.Json;
using Microsoft.Data.SqlClient;

sealed class CustomerProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Connection { get; set; } = "";
    public string ProtectedPassword { get; set; } = "";
    public override string ToString() => Name;
}
sealed record ChangeRecord(string Name, string Type, string Action, bool Selected, string Before, string After);
sealed record HistoryEvent(DateTimeOffset Time, string User, string Status, string Note);
sealed class ExportRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CustomerId { get; set; }
    public string Product { get; set; } = "PetroERP";
    public string Database { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Version { get; set; } = Application.ProductVersion;
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;
    public string User { get; set; } = Environment.UserName;
    public string Status { get; set; } = "Generated";
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
    public string Script { get; set; } = "";
    public string ComparisonScript { get; set; } = "";
    public List<ChangeRecord> Changes { get; set; } = [];
    public List<HistoryEvent> Events { get; set; } = [];
}
sealed class WorkspaceStore
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PDLM","Workspace");
    static string StatePath => Path.Combine(Root,"workspace.json");
    public string Product { get; set; } = "PetroERP";
    public string SourceConnection { get; set; } = "";
    public string SourceProtectedPassword { get; set; } = "";
    public List<CustomerProfile> Customers { get; set; } = [];
    public List<ExportRecord> Records { get; set; } = [];
    public static WorkspaceStore Load() => File.Exists(StatePath) ? JsonSerializer.Deserialize<WorkspaceStore>(File.ReadAllText(StatePath)) ?? throw new IOException("Invalid workspace") : new();
    public void Save()
    {
        Directory.CreateDirectory(Root);
        var temp=StatePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllText(temp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true})); File.Move(temp,StatePath,true); }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    public static string WithoutPassword(string value)
    {
        if(string.IsNullOrEmpty(value)) return "";
        var b=new SqlConnectionStringBuilder(value); b.Remove("Password"); return b.ConnectionString;
    }
    public static string ProtectPassword(string connection) { var b=new SqlConnectionStringBuilder(connection); return b.IntegratedSecurity||b.Password.Length==0?"":Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(b.Password),null,System.Security.Cryptography.DataProtectionScope.CurrentUser)); }
    public static string RestoreConnection(string connection,string secret) { if(string.IsNullOrEmpty(connection)||string.IsNullOrEmpty(secret))return connection; try {var b=new SqlConnectionStringBuilder(connection);if(!b.IntegratedSecurity)b.Password=System.Text.Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(secret),null,System.Security.Cryptography.DataProtectionScope.CurrentUser));return b.ConnectionString;}catch{return connection;} }
    public void SetSource(string connection,bool remember) { SourceProtectedPassword=remember?ProtectPassword(connection):"";SourceConnection=WithoutPassword(connection); }
    public static void SetCustomer(CustomerProfile c,string connection,bool remember) { c.ProtectedPassword=remember?ProtectPassword(connection):"";c.Connection=WithoutPassword(connection); }
    public static void EnsureComparisonScript(ExportRecord record)
    {
        if(record.Changes.Count==0 || File.Exists(record.ComparisonScript))return;
        var dir=Path.Combine(Root,"Artifacts",record.Id.ToString("N"));Directory.CreateDirectory(dir);
        if(record.Changes.Count>0) {
            record.ComparisonScript=Path.Combine(dir,"Comparison.sql");
            using var writer=new StreamWriter(record.ComparisonScript,false,new System.Text.UTF8Encoding(true));
            writer.WriteLine("-- PDLM comparison reference only. NOT a deployment script.");
            writer.WriteLine("-- Before / after definitions for all recorded differences. Every line is commented for safety.");
            foreach(var c in record.Changes) {
                void Comment(string value) { using var reader=new StringReader(value); string? line; while((line=reader.ReadLine())!=null)writer.WriteLine("-- "+line); }
                Comment(c.Action+" | "+c.Type+" | "+c.Name+" | Selected: "+c.Selected);
                writer.WriteLine("-- TARGET / BEFORE");Comment(c.Before);writer.WriteLine("-- SOURCE / AFTER");Comment(c.After);writer.WriteLine();
            }
        }

    }
    public void Archive(ExportRecord record)
    {
        var dir=Path.Combine(Root,"Artifacts",record.Id.ToString("N")); Directory.CreateDirectory(dir);
        string Copy(string input,string name) { if(string.IsNullOrEmpty(input)) return ""; var dest=Path.Combine(dir,name); File.Copy(input,dest); return dest; }
        record.Source=Copy(record.Source,"Source.dacpac"); record.Target=Copy(record.Target,"Target.dacpac"); record.Script=Copy(record.Script,"Update.sql");
        EnsureComparisonScript(record);
        record.Events.Add(new(DateTimeOffset.Now,Environment.UserName,record.Status,"Local export recorded"));
        Records.Add(record);
        try { Save(); } catch { Records.Remove(record); throw; }
    }
}
sealed class WorkspaceForm : Form
{
    readonly WorkspaceStore store;
    readonly ListBox customers=new(){Dock=DockStyle.Fill};
    readonly DataGridView history=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false};
    readonly TextBox product=new(){Width=220};
    readonly Label sourceLabel=new(){AutoSize=true};
    string sourceSession="";
    readonly Dictionary<Guid,string> customerSessions=new();
    CustomerProfile? Selected => customers.SelectedItem as CustomerProfile;
    public WorkspaceForm()
    {
        store=WorkspaceStore.Load();
        Text="PDLM v"+Application.ProductVersion+" | Customer release workspace"; WindowState=FormWindowState.Maximized; MinimumSize=new Size(950,650); Font=new Font("Segoe UI",10);
        BackColor=Color.FromArgb(245,247,251);
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(20)};
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,55)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,72)); root.RowStyles.Add(new RowStyle(SizeType.Absolute,40)); root.RowStyles.Add(new RowStyle(SizeType.Percent,30)); root.RowStyles.Add(new RowStyle(SizeType.Percent,70));
        root.Controls.Add(new Label{Text="PDLM  |  Product & customer releases",Dock=DockStyle.Fill,BackColor=Color.FromArgb(17,29,53),ForeColor=Color.White,Font=new Font("Segoe UI",18,FontStyle.Bold)},0,0);
        var top=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true}; product.Text=store.Product;
        top.Controls.AddRange([new Label{Text="Product",AutoSize=true},product,Button("Save product",()=>{store.Product=product.Text.Trim();store.Save();}),sourceLabel,Button("Configure source",ConfigureSource),Button("Standalone tools",()=>OpenTools(null))]); root.Controls.Add(top,0,1);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Fill}; bar.Controls.AddRange([Button("Add customer",AddCustomer),Button("Configure customer",ConfigureCustomer),Button("Compare / export",()=>{if(Selected is {} c) OpenTools(c);}),Button("Open history details",OpenHistory),Button("Standalone history",()=>{customers.ClearSelected();RefreshHistory();})]); root.Controls.Add(bar,0,2);
        root.Controls.Add(customers,0,3); root.Controls.Add(history,0,4); Controls.Add(root);
        foreach(var label in new[]{"Date / time","Operation","Database","Status","Selected","Version","User"}) history.Columns.Add(label,label);
        customers.SelectedIndexChanged+=(_,_)=>RefreshHistory(); history.CellDoubleClick+=(_,e)=>{if(e.RowIndex>=0)OpenHistory();};
        RefreshCustomers(); RefreshSource();
        FormClosing+=(_,e)=>{var entry=new ExportRecord{CustomerId=Selected?.Id??Guid.Empty,Product=store.Product,Kind="Application exit",Status="Closed"};try {store.Records.Add(entry);store.Save();}catch(Exception ex){store.Records.Remove(entry);MessageBox.Show(this,"Could not save exit history: "+ex.Message);e.Cancel=true;}};
    }
    Button Button(string label,Action action){var b=new Button{Text=label,AutoSize=true,Height=34};b.Click+=(_,_)=>{try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,"PDLM");}};return b;}
    void RefreshSource(){var b=new SqlConnectionStringBuilder(store.SourceConnection);sourceLabel.Text="Source: "+(b.DataSource.Length==0?"Not configured":b.DataSource+" / "+b.InitialCatalog);}
    void ConfigureSource(){using var d=new ConnectionDialog("Product source",sourceSession.Length>0?sourceSession:WorkspaceStore.RestoreConnection(store.SourceConnection,store.SourceProtectedPassword),store.SourceProtectedPassword.Length>0);if(d.ShowDialog(this)!=DialogResult.OK)return;sourceSession=d.ConnectionString;store.SetSource(sourceSession,d.RememberPassword);store.Save();RefreshSource();}
    void RefreshCustomers(Guid? id=null){customers.Items.Clear();foreach(var c in store.Customers.OrderBy(c=>c.Name))customers.Items.Add(c);if(id.HasValue)for(int i=0;i<customers.Items.Count;i++)if(((CustomerProfile)customers.Items[i]).Id==id)customers.SelectedIndex=i;if(customers.SelectedIndex<0&&customers.Items.Count>0)customers.SelectedIndex=0;RefreshHistory();}
    void AddCustomer(){using var d=new Form{Text="New customer",ClientSize=new Size(450,120),StartPosition=FormStartPosition.CenterParent};var name=new TextBox{Dock=DockStyle.Top,PlaceholderText="Customer name"};var ok=new Button{Text="Add",Dock=DockStyle.Bottom,DialogResult=DialogResult.OK};d.Controls.Add(name);d.Controls.Add(ok);d.AcceptButton=ok;if(d.ShowDialog(this)!=DialogResult.OK)return;var n=name.Text.Trim();if(n.Length==0||store.Customers.Any(c=>string.Equals(c.Name,n,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Enter a unique customer name.");var c=new CustomerProfile{Name=n};store.Customers.Add(c);store.Save();RefreshCustomers(c.Id);}
    void ConfigureCustomer(){if(Selected is not {} c)return;using var d=new ConnectionDialog(c.Name,customerSessions.TryGetValue(c.Id,out var session)?session:WorkspaceStore.RestoreConnection(c.Connection,c.ProtectedPassword),c.ProtectedPassword.Length>0);if(d.ShowDialog(this)!=DialogResult.OK)return;customerSessions[c.Id]=d.ConnectionString;WorkspaceStore.SetCustomer(c,d.ConnectionString,d.RememberPassword);store.Save();}
    void OpenTools(CustomerProfile? c){using var d=new MainForm(store,c,sourceSession.Length>0?sourceSession:WorkspaceStore.RestoreConnection(store.SourceConnection,store.SourceProtectedPassword),c!=null&&customerSessions.TryGetValue(c.Id,out var session)?session:c==null?"":WorkspaceStore.RestoreConnection(c.Connection,c.ProtectedPassword));d.ShowDialog(this);sourceSession=d.SourceSession;if(c!=null){if(d.TargetSession.Length>0)customerSessions[c.Id]=d.TargetSession;else customerSessions.Remove(c.Id);}RefreshSource();RefreshHistory();}
    void RefreshHistory(){history.Rows.Clear();foreach(var r in store.Records.Where(r=>r.CustomerId==(Selected?.Id??Guid.Empty)).OrderByDescending(r=>r.Time)){int i=history.Rows.Add(r.Time.ToLocalTime().ToString("g"),r.Kind,r.Database,r.Status,r.Changes.Count(c=>c.Selected),r.Version,r.User);history.Rows[i].Tag=r;}}
    void OpenHistory(){if(history.CurrentRow?.Tag is not ExportRecord r)return;if(r.Changes.Count>0&&!File.Exists(r.ComparisonScript)){WorkspaceStore.EnsureComparisonScript(r);store.Save();}using var d=new HistoryDetailForm(store,r);d.ShowDialog(this);RefreshHistory();}
}
