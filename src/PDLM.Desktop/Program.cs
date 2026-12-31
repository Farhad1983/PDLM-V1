using Microsoft.SqlServer.Dac;
using Microsoft.SqlServer.Dac.Compare;
using Microsoft.Data.SqlClient;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

internal static class Program
{
    [STAThread] static void Main()
    {
        ApplicationConfiguration.Initialize();
        try { Application.Run(new WorkspaceForm()); } catch(Exception ex) { MessageBox.Show("PDLM v"+Application.ProductVersion+" — "+ex.Message); }
    }
}

sealed class MainForm : Form
{
    static string AppVersion => Application.ProductVersion;
    readonly WorkspaceStore store;
    readonly CustomerProfile? customer;
    bool operationBusy;
    ExportRecord NewRecord(string kind,string state,string dbName) => new() { CustomerId=customer?.Id??Guid.Empty,Product=store.Product,Kind=kind,Status=state,Database=dbName };
    List<ChangeRecord> CaptureChanges() => nodes.Select((d,i)=> { string old="",next=""; try { if(d.UpdateAction.ToString()!="Add") old=result!.GetDiffEntryTargetScript(d)??""; if(d.UpdateAction.ToString()!="Delete") next=result!.GetDiffEntrySourceScript(d)??""; } catch { old="Definition unavailable"; next="Definition unavailable"; } var obj=d.SourceObject??d.TargetObject; return new ChangeRecord(obj?.Name.ToString()??"(model property)",obj?.ObjectType.Name??"Property",d.UpdateAction.ToString(),grid.Rows[i].Cells[0].Value is true,old,next); }).ToList();
    void Archive(ExportRecord entry) { try { store.Archive(entry); } catch(Exception ex) { MessageBox.Show(this,"Operation output may exist, but history could not be archived: "+ex.Message,"History error"); } }
    readonly TextBox source = new() { Dock = DockStyle.Fill, ReadOnly = true };
    readonly TextBox target = new() { Dock = DockStyle.Fill, ReadOnly = true };
    readonly TextBox sourceFile = new() { Dock = DockStyle.Fill };
    readonly TextBox targetFile = new() { Dock = DockStyle.Fill };
    readonly TextBox targetName = new() { Dock = DockStyle.Fill };
    readonly TextBox folder = new() { Dock = DockStyle.Fill, Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PDLM") };
    readonly DataGridView grid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    readonly TextBox before = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10) };
    readonly TextBox after = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10) };
    readonly Label status = new() { AutoSize = true, Text = "Ready. Source = Development; Target = Customer." };
    readonly Button extractSource = new() { Text = "Export Source DACPAC...", AutoSize = true };
    readonly Button extractTarget = new() { Text = "Export Target DACPAC...", AutoSize = true };
    readonly Button compare = new() { Text = "Extract + Compare", AutoSize = true };
    readonly Button generate = new() { Text = "Export selected SQL", AutoSize = true, Enabled = false };
    readonly Button select = new() { Text = "Select adds / changes", AutoSize = true, Enabled = false };
    readonly Button clear = new() { Text = "Clear selection", AutoSize = true, Enabled = false };
    readonly CheckBox deletes = new() { Text = "Allow explicit delete selection", AutoSize = true };
    string sourceConnection = "", targetConnection = "";
    TableLayoutPanel? connectionInputs;
    string? srcPath, dstPath, output, database;
    SchemaComparisonResult? result;
    SchemaDifference[] nodes = [];

    static Color C(string hex) => ColorTranslator.FromHtml(hex);
    readonly Label summary = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    readonly Label comparedAt = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight };
    readonly Label[] counts = Enumerable.Range(0, 4).Select(_ => new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, BackColor = Color.White, Padding = new Padding(12,0,0,0) }).ToArray();
    readonly TextBox search = new() { PlaceholderText = "Search objects...", Width = 220 };
    readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    readonly Label readiness = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    void StyleButton(Button b, bool primary = false)
    {
        b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = C("#d9e1ee");
        b.BackColor = primary ? C("#1949c6") : Color.White;
        b.ForeColor = primary ? Color.White : C("#162540");
        b.Font = new Font("Segoe UI", 9, FontStyle.Bold);
        b.Height = 34; b.Padding = new Padding(8,0,8,0); b.UseVisualStyleBackColor = false;
    }
    void ResetComparison()
    {
        result = null; nodes = []; grid.Rows.Clear(); before.Clear(); after.Clear();
        generate.Enabled = select.Enabled = clear.Enabled = false; UpdateSummary();
        status.Text = "Inputs changed. Start comparison.";
    }
    void UpdateSummary()
    {
        summary.Text = "Comparison results   ·   " + nodes.Length + " differences";
        counts[0].Text = nodes.Length + "   Differences";
        counts[1].Text = nodes.Count(d => d.UpdateAction.ToString() == "Change") + "   Changed";
        counts[2].Text = nodes.Count(d => d.UpdateAction.ToString() == "Add") + "   Source only";
        counts[3].Text = nodes.Count(d => d.UpdateAction.ToString() == "Delete") + "   Target only";
        if (result == null) comparedAt.Text = "";
    }
    void ApplyFilter()
    {
        grid.CurrentCell = null;
        foreach(DataGridViewRow row in grid.Rows)
        {
            var action = Convert.ToString(row.Cells[1].Value) ?? "";
            var name = Convert.ToString(row.Cells[3].Value) ?? "";
            var type = Convert.ToString(row.Cells[2].Value) ?? "";
            row.Visible = (filter.SelectedIndex <= 0 || action == new[] {"","Change","Add","Delete"}[filter.SelectedIndex]) &&
                (name.Contains(search.Text,StringComparison.OrdinalIgnoreCase) || type.Contains(search.Text,StringComparison.OrdinalIgnoreCase));
        }
    }
    public string SourceSession => sourceConnection;
    public string TargetSession => targetConnection;
    public MainForm(WorkspaceStore store, CustomerProfile? customer, string savedSource, string savedTarget)
    {
        this.store=store; this.customer=customer;
        sourceConnection=savedSource; targetConnection=savedTarget;
        // Saved SQL credentials are deliberately not persisted; require a successful reconnect.
        FormClosing+=(_,e)=>{if(operationBusy)e.Cancel=true;};
        Text = "PDLM v" + AppVersion + " | "+store.Product+" | "+(customer?.Name??"Standalone")+" | DB Compare"; ClientSize = new Size(1208, 782);
        MinimumSize = new Size(1000, 700); StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9);
        BackColor = C("#f5f7fb"); ForeColor = C("#162540");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, Padding = new Padding(24,0,24,0) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach (var h in new[] {42,76,166,45,34,48,42}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        var title = new Label { Text = "PDLM v" + AppVersion + "  |  DB Compare", Dock = DockStyle.Fill, BackColor = C("#111d35"), ForeColor = Color.White, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12,0,0,0), Font = new Font("Segoe UI",11,FontStyle.Bold), Margin = new Padding(0) };
        layout.Controls.Add(title,0,0);
        var intro = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        intro.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); intro.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,230));
        intro.RowStyles.Add(new RowStyle(SizeType.Percent,60)); intro.RowStyles.Add(new RowStyle(SizeType.Percent,40));
        intro.Controls.Add(new Label { Text = "Compare databases", Dock = DockStyle.Fill, Font = new Font("Segoe UI",22,FontStyle.Bold), TextAlign = ContentAlignment.BottomLeft },0,0);
        intro.Controls.Add(new Label { Text = "Connect to a SQL Server database or import a DACPAC snapshot on each side.", Dock = DockStyle.Fill, ForeColor = C("#52627b") },0,1);
        var tag = new Label { Text = "LIVE DATABASES & SNAPSHOTS", BackColor = C("#eaf1ff"), ForeColor = C("#1949c6"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI",8,FontStyle.Bold) };
        intro.Controls.Add(tag,1,0); intro.SetRowSpan(tag,2); tag.Margin = new Padding(0,20,0,20); layout.Controls.Add(intro,0,1);
        var inputs = connectionInputs = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50)); inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        bool Ready(string conn) => HasCredentials(conn);
        void RefreshReady()
        {
            bool a = Ready(sourceConnection) || sourceFile.Text.Length > 0, b = Ready(targetConnection) || targetFile.Text.Length > 0;
            readiness.Text = a && b ? "Both inputs are ready" : "Choose Source and Target to compare";
            readiness.ForeColor = a && b ? C("#16654c") : C("#52627b");
        }
        Control Card(bool isSource)
        {
            var card = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, CellBorderStyle = TableLayoutPanelCellBorderStyle.None, Padding = new Padding(13,9,13,9), ColumnCount = 2, RowCount = 4 };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65)); card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));
            card.RowStyles.Add(new RowStyle(SizeType.Absolute,28)); card.RowStyles.Add(new RowStyle(SizeType.Absolute,38)); card.RowStyles.Add(new RowStyle(SizeType.Absolute,44)); card.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var state = new Label { Text = "Not configured", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = C("#52627b") };
            var detail = new Label { Text = "No database or snapshot selected", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Font = new Font("Segoe UI",10,FontStyle.Bold) };
            var edit = new Button { Text = "Configure...", Dock = DockStyle.Fill };
            var live = new Button { Text = "Connect to database", Dock = DockStyle.Fill };
            var file = new Button { Text = "Import from file", Dock = DockStyle.Fill };
            var sub = new Label { Text = "SQL Server · DACPAC", Dock = DockStyle.Fill, ForeColor = C("#52627b"), AutoEllipsis = true };
            card.Controls.Add(new Label { Text = isSource ? "Source" : "Target", Font = new Font("Segoe UI",12,FontStyle.Bold), Dock = DockStyle.Fill },0,0);
            card.Controls.Add(state,1,0); card.Controls.Add(live,0,1); card.Controls.Add(file,1,1);
            card.Controls.Add(detail,0,2); card.Controls.Add(edit,1,2);
            card.Controls.Add(sub,0,3); card.SetColumnSpan(sub,2);
            foreach(var b in new[] {live,file,edit}) StyleButton(b);
            bool fileMode = false;
            void UpdateCard()
            {
                var path = isSource ? sourceFile.Text : targetFile.Text;
                var conn = isSource ? sourceConnection : targetConnection;
                state.Text = fileMode ? "Imported" : "Configured"; state.ForeColor = C("#16654c"); state.BackColor = C("#e8f6ee");
                if(fileMode) { detail.Text = Path.GetFileName(path); sub.Text = "DACPAC snapshot · " + (new FileInfo(path).Length / 1024.0).ToString("N0") + " KB"; }
                else { var cs = new SqlConnectionStringBuilder(conn); detail.Text = cs.InitialCatalog; sub.Text = "SQL Server · " + cs.DataSource; }
                edit.Text = fileMode ? "Browse files" : "Edit connection";
                live.BackColor = fileMode ? C("#f2f6fc") : C("#eaf1ff"); file.BackColor = fileMode ? C("#eaf1ff") : C("#f2f6fc");
                ResetComparison(); RefreshReady();
            }
            void Connect()
            {
                using var dialog = new ConnectionDialog(isSource ? "Source" : "Target",isSource ? sourceConnection : targetConnection, isSource ? store.SourceProtectedPassword.Length>0 : customer?.ProtectedPassword.Length>0);
                if(dialog.ShowDialog(this) != DialogResult.OK) return;
                if(isSource) { sourceConnection = dialog.ConnectionString; sourceFile.Clear(); } else { targetConnection = dialog.ConnectionString; targetFile.Clear(); }
                try { if(isSource)store.SetSource(sourceConnection,dialog.RememberPassword); else if(customer!=null)WorkspaceStore.SetCustomer(customer,targetConnection,dialog.RememberPassword); store.Save(); } catch(Exception ex) { MessageBox.Show(this,"Connection established but profile could not be saved: "+ex.Message); }
                fileMode = false; UpdateCard();
            }
            void Import()
            {
                using var d = new OpenFileDialog { Filter = "DACPAC (*.dacpac)|*.dacpac", CheckFileExists = true };
                if(d.ShowDialog(this) != DialogResult.OK) return;
                try { using var pkg = DacPackage.Load(d.FileName); } catch(Exception ex) { ShowFailure("Import DACPAC",ex); return; }
                if(!isSource) {
                    using var prompt = new Form { Text = "Target database name", ClientSize = new Size(440,120), StartPosition = FormStartPosition.CenterParent };
                    var entry = new TextBox { Dock = DockStyle.Top, Text = targetName.Text };
                    var ok = new Button { Text = "OK", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
                    prompt.Controls.Add(entry); prompt.Controls.Add(ok); prompt.AcceptButton = ok;
                    if(prompt.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(entry.Text)) return;
                    targetName.Text = entry.Text.Trim();
                }
                if(isSource) { sourceFile.Text = d.FileName; sourceConnection = ""; } else { targetFile.Text = d.FileName; targetConnection = ""; }
                fileMode = true; UpdateCard();
            }
            live.Click += (_,_) => Connect(); file.Click += (_,_) => Import(); edit.Click += (_,_) => { if(fileMode) Import(); else Connect(); };
            var saved=isSource?sourceConnection:targetConnection;
            if(!string.IsNullOrWhiteSpace(saved)){var cs=new SqlConnectionStringBuilder(saved);detail.Text=cs.InitialCatalog;sub.Text="SQL Server · "+cs.DataSource;state.Text=HasCredentials(saved)?"Credentials available":"Password required";edit.Text="Edit connection";}
            return card;
        }
        inputs.Controls.Add(Card(true),0,0); inputs.Controls.Add(Card(false),1,0); layout.Controls.Add(inputs,0,2);
        var actions = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        extractSource.Text = "Export source"; extractTarget.Text = "Export target"; compare.Text = "Start comparison";
        var outputButton = new Button { Text = "Output folder", AutoSize = true }; outputButton.Click += (_,_) => { using var d = new FolderBrowserDialog(); if(d.ShowDialog(this)==DialogResult.OK) { folder.Text=d.SelectedPath; status.Text="Output: "+folder.Text; } };
        foreach(var b in new[] {outputButton,extractSource,extractTarget,compare,generate,select,clear}) StyleButton(b,b==compare || b==generate);
        buttons.Controls.AddRange([outputButton,extractSource,extractTarget,compare]); actions.Controls.Add(readiness,0,0); actions.Controls.Add(buttons,1,0); layout.Controls.Add(actions,0,3);
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 }; heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,65)); heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,35));
        summary.Font = new Font("Segoe UI",13,FontStyle.Bold); heading.Controls.Add(summary,0,0); heading.Controls.Add(comparedAt,1,0); layout.Controls.Add(heading,0,4);
        var stats = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 }; for(int i=0;i<4;i++){stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25)); counts[i].Font=new Font("Segoe UI",11,FontStyle.Bold); stats.Controls.Add(counts[i],i,0);} layout.Controls.Add(stats,0,5);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Color.White };
        filter.Items.AddRange(["Differences","Changed","Source only","Target only"]); filter.SelectedIndex=0;
        select.Text = "Select adds / changes"; clear.Text = "Clear"; deletes.Text = "Allow deletes";
        toolbar.Controls.AddRange([filter,search,select,clear,deletes,generate]); layout.Controls.Add(toolbar,0,6);
        grid.BackgroundColor=Color.White; grid.BorderStyle=BorderStyle.None; grid.EnableHeadersVisualStyles=false;
        grid.ColumnHeadersDefaultCellStyle.BackColor=C("#e9edf6"); grid.ColumnHeadersDefaultCellStyle.ForeColor=C("#52627b"); grid.ColumnHeadersHeight=30;
        grid.DefaultCellStyle.ForeColor=C("#162540"); grid.DefaultCellStyle.SelectionBackColor=C("#eaf1ff"); grid.DefaultCellStyle.SelectionForeColor=C("#162540"); grid.AlternatingRowsDefaultCellStyle.BackColor=C("#f8faff"); grid.GridColor=C("#d9e1ee"); grid.RowTemplate.Height=32;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name="Use", HeaderText="Include", FillWeight=14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Status", ReadOnly=true, FillWeight=25 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Type", ReadOnly=true, FillWeight=28 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Object", ReadOnly=true, FillWeight=85 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Source", ReadOnly=true, FillWeight=25 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Target", ReadOnly=true, FillWeight=25 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText="Details", ReadOnly=true, FillWeight=35 });
        foreach(DataGridViewColumn col in grid.Columns) col.SortMode=DataGridViewColumnSortMode.NotSortable;
        grid.CellFormatting += (_,e) => { if(e.RowIndex>=0 && e.ColumnIndex==1) { var a=Convert.ToString(e.Value); e.Value=a=="Add"?"Source only":a=="Delete"?"Target only":"Changed"; e.CellStyle.BackColor=C(a=="Add"?"#eaf1ff":a=="Delete"?"#eee8f8":"#fff2d6"); e.CellStyle.ForeColor=C(a=="Add"?"#1949c6":a=="Delete"?"#63428a":"#946000"); e.FormattingApplied=true; } };
        grid.CurrentCellDirtyStateChanged += (_,_) => { if(grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.SelectionChanged += (_,_) => Preview();
        grid.CellDoubleClick += (_,e)=>{if(!operationBusy && e.RowIndex>=0 && result!=null){var d=nodes[e.RowIndex];var obj=d.SourceObject??d.TargetObject;var c=new ChangeRecord(obj?.Name.ToString()??"",obj?.ObjectType.Name??"",d.UpdateAction.ToString(),grid.Rows[e.RowIndex].Cells[0].Value is true,d.UpdateAction.ToString()=="Add"?"":result.GetDiffEntryTargetScript(d)??"",d.UpdateAction.ToString()=="Delete"?"":result.GetDiffEntrySourceScript(d)??"");using var detail=new ChangeDetailWindow(c);detail.ShowDialog(this);}};
        search.TextChanged += (_,_) => ApplyFilter(); filter.SelectedIndexChanged += (_,_) => ApplyFilter();
        var split = new SplitContainer { Dock=DockStyle.Fill, Orientation=Orientation.Horizontal };
        split.Panel1.Controls.Add(grid);
        var sql = new SplitContainer { Dock=DockStyle.Fill, Orientation=Orientation.Vertical };
        var tabs1=new TabControl { Dock=DockStyle.Fill }; var page1=new TabPage("Target / Before"); page1.Controls.Add(before); tabs1.TabPages.Add(page1);
        var tabs2=new TabControl { Dock=DockStyle.Fill }; var page2=new TabPage("Source / Desired"); page2.Controls.Add(after); tabs2.TabPages.Add(page2);
        sql.Panel1.Controls.Add(tabs1); sql.Panel2.Controls.Add(tabs2); split.Panel2.Controls.Add(sql);
        layout.Controls.Add(split,0,7);
        var bottom = new Panel { Dock=DockStyle.Bottom, Height=29, BackColor=C("#e9edf6"), Padding=new Padding(24,5,24,0) }; status.Dock=DockStyle.Fill; status.AutoEllipsis=true; bottom.Controls.Add(status);
        Controls.Add(layout); Controls.Add(bottom);
        Shown += (_,_) => { if(split.Height>150) split.SplitterDistance=Math.Max(70,split.Height*2/3); if(sql.Width>100) sql.SplitterDistance=sql.Width/2; };
        extractSource.Click += async (_,_) => await ExportSnapshot(true); extractTarget.Click += async (_,_) => await ExportSnapshot(false);
        compare.Click += async (_,_) => await CaptureAndCompareAsync(); generate.Click += async (_,_) => await Export();
        select.Click += (_,_) => { foreach(DataGridViewRow row in grid.Rows) row.Cells[0].Value=nodes[row.Index].UpdateAction.ToString()!="Delete" && !InfrastructureChange(nodes[row.Index]); };
        clear.Click += (_,_) => { foreach(DataGridViewRow row in grid.Rows) row.Cells[0].Value=false; };
        deletes.CheckedChanged += (_,_) => { if(!deletes.Checked) foreach(DataGridViewRow row in grid.Rows) if(nodes[row.Index].UpdateAction.ToString()=="Delete") row.Cells[0].Value=false; };
        grid.CellBeginEdit += (_,e) => { if(e.RowIndex>=0 && e.ColumnIndex==0 && !deletes.Checked && nodes[e.RowIndex].UpdateAction.ToString()=="Delete") e.Cancel=true; };
        UpdateSummary(); RefreshReady();
    }

    static SchemaComparisonResult Compare(string src, string dst, bool allowRebuild = false)
    {
        var comparison = new SchemaComparison(new SchemaCompareDacpacEndpoint(src), new SchemaCompareDacpacEndpoint(dst))
        {
            Options = new DacDeployOptions { BlockOnPossibleDataLoss = true, IgnoreColumnOrder = true, AllowTableRecreation = allowRebuild, DropObjectsNotInSource = true, DropPermissionsNotInSource = false, DropRoleMembersNotInSource = false, ScriptDatabaseOptions = false, IncludeTransactionalScripts = true }
        };
        var r = comparison.Compare();
        if (!r.IsValid) throw new InvalidOperationException("Invalid comparison.\n" + string.Join("\n", r.GetErrors().Select(e => e.ToString())));
        return r;
    }

    static string Snapshot(string connection, string input, string path, ConcurrentQueue<string>? diagnostics = null)
    {
        if (!string.IsNullOrWhiteSpace(input))
        {
            if (!string.Equals(Path.GetExtension(input), ".dacpac", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Only DACPAC files are accepted.");
            File.Copy(input, path);
            return "";
        }
        var cs = new SqlConnectionStringBuilder(connection);
        if (string.IsNullOrWhiteSpace(cs.InitialCatalog) || string.IsNullOrWhiteSpace(cs.DataSource)) throw new InvalidOperationException("Connection requires server and Initial Catalog.");
        if(!HasCredentials(connection))throw new InvalidOperationException("SQL connection credentials are incomplete. Reconnect before extraction.");
        var dac = new DacServices(cs.ConnectionString);
        dac.Message += (_, e) => diagnostics?.Enqueue(e.Message.ToString());
        dac.Extract(path, cs.InitialCatalog, "PDLM", new Version(1,0,0), extractOptions: new DacExtractOptions { ExtractAllTableData = false });
        return cs.InitialCatalog;
    }

    static string Key(SchemaDifference d) => d.UpdateAction + "|" + (d.SourceObject ?? d.TargetObject)?.ObjectType.Name + "|" + (d.SourceObject ?? d.TargetObject)?.Name;

    void Busy(bool busy)
    {
        operationBusy=busy;
        extractSource.Enabled = extractTarget.Enabled = !busy;
        compare.Enabled = !busy; generate.Enabled = select.Enabled = clear.Enabled = !busy && result != null;
        grid.Enabled = !busy; deletes.Enabled = !busy; search.Enabled = filter.Enabled = !busy; if (connectionInputs != null) connectionInputs.Enabled = !busy;
    }

    void ShowFailure(string stage, Exception ex, ConcurrentQueue<string>? diagnostics = null)
    {
        var detail = "PDLM Version: " + AppVersion + "\nUTC: " + DateTime.UtcNow.ToString("O") + "\nStage: " + stage + "\nDacFx: " + typeof(DacServices).Assembly.GetName().Version + "\n" + ex.ToString() + "\nDacFx messages:\n" + string.Join("\n", diagnostics?.ToArray() ?? []);
        foreach (var connection in new[] { sourceConnection, targetConnection })
        {
            if (string.IsNullOrEmpty(connection)) continue;
            detail = detail.Replace(connection, "[connection redacted]");
            try { var pw = new SqlConnectionStringBuilder(connection).Password; if (!string.IsNullOrEmpty(pw)) detail = detail.Replace(pw, "[redacted]"); } catch { }
        }
        detail = Regex.Replace(detail, @"(?i)(password|pwd)\s*=\s*[^;\r\n]*", "$1=[redacted]");
        string path = "";
        try {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PDLM", "Logs");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "Error-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
            File.WriteAllText(path, detail);
        } catch { path = ""; }
        using var dialog = new Form { Text = "PDLM — " + stage, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(850, 500), MinimumSize = new Size(550, 350) };
        var body = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false, Text = detail + "\n\nLog: " + path };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42 };
        var copy = new Button { Text = "Copy details", AutoSize = true }; copy.Click += (_, _) => { try { Clipboard.SetText(body.Text); } catch { MessageBox.Show("Clipboard unavailable. Select and copy the text manually."); } };
        var close = new Button { Text = "Close", DialogResult = DialogResult.OK, AutoSize = true };
        bar.Controls.AddRange([copy,close]); dialog.Controls.Add(body); dialog.Controls.Add(bar); dialog.AcceptButton = close;
        dialog.ShowDialog(this);
    }

    static bool HasCredentials(string conn) { if(string.IsNullOrWhiteSpace(conn))return false; var b=new SqlConnectionStringBuilder(conn); return b.DataSource.Length>0 && b.InitialCatalog.Length>0 && (b.IntegratedSecurity || (b.UserID.Length>0 && b.Password.Length>0)); }
    bool RequireCredentials(bool isSource, bool allowFile) {
        if(allowFile && !string.IsNullOrWhiteSpace(isSource?sourceFile.Text:targetFile.Text))return true;
        if(HasCredentials(isSource?sourceConnection:targetConnection))return true;
        MessageBox.Show(this,"Configure or reconnect the "+(isSource?"Source":"Target")+" database in its connection card. Saved SQL profiles require a password after restart.","Connection required");return false;
    }
    async Task ExportSnapshot(bool isSource)
    {
        if(!RequireCredentials(isSource,false))return;
        var connection = isSource ? sourceConnection : targetConnection;
        if (string.IsNullOrWhiteSpace(connection)) { MessageBox.Show(this, "Configure the " + (isSource ? "Source" : "Target") + " SQL Server connection first.", "PDLM"); return; }
        var name = new SqlConnectionStringBuilder(connection).InitialCatalog;
        var safeName = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        using var save = new SaveFileDialog { Filter = "DACPAC (*.dacpac)|*.dacpac", DefaultExt = "dacpac", AddExtension = true, OverwritePrompt = true, FileName = safeName + "_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".dacpac", Title = "Export schema-only DACPAC" };
        if (Directory.Exists(folder.Text)) save.InitialDirectory = folder.Text;
        if (save.ShowDialog(this) != DialogResult.OK) return;
        var destination = save.FileName;
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, ".pdlm-" + Guid.NewGuid().ToString("N") + ".dacpac");
        Busy(true);
        var diagnostics = new ConcurrentQueue<string>();
        status.Text = "Extracting schema-only DACPAC from " + name + "...";
        try {
            await Task.Run(() => {
                Snapshot(connection, "", temporary, diagnostics);
                using (var verified = DacPackage.Load(temporary)) { }
                File.Move(temporary, destination, true);
            });
            var entry=NewRecord(isSource?"Source DACPAC export":"Target DACPAC export","Exported",name); if(isSource)entry.Source=destination;else entry.Target=destination; Archive(entry);
            status.Text = "DACPAC saved: " + destination;
            MessageBox.Show(this, "Schema-only DACPAC exported successfully. No database changes executed.\n\n" + destination, "PDLM", MessageBoxButtons.OK, MessageBoxIcon.Information);
        } catch (Exception ex) { Archive(NewRecord(isSource?"Source DACPAC export":"Target DACPAC export","Failed",name)); status.Text = "DACPAC export failed."; ShowFailure(isSource ? "Source DACPAC export" : "Target DACPAC export", ex, diagnostics); }
        finally { try { File.Delete(temporary); } catch { } Busy(false); }
    }

    async Task CaptureAndCompareAsync()
    {
        if(!RequireCredentials(true,true)||!RequireCredentials(false,true))return;
        result = null; grid.Rows.Clear(); nodes = []; before.Clear(); after.Clear(); UpdateSummary(); Busy(true);
        var stage = "Prepare output folder";
        var diagnostics = new ConcurrentQueue<string>();
        var a = sourceConnection; var b = targetConnection; var af = sourceFile.Text; var bf = targetFile.Text; var db = targetName.Text.Trim(); var dir = folder.Text;
        try
        {
            output = Path.Combine(Path.GetFullPath(dir), DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(output);
            srcPath = Path.Combine(output, "Source.dacpac"); dstPath = Path.Combine(output, "Target.dacpac");
            status.Text = "Extracting and comparing snapshots...";
            var captured = await Task.Run(() => {
                stage = "Source snapshot extraction / import";
                Snapshot(a, af, srcPath, diagnostics);
                stage = "Target snapshot extraction / import";
                var actual = Snapshot(b, bf, dstPath, diagnostics);
                var name = string.IsNullOrWhiteSpace(actual) ? db : actual;
                if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Enter target database name for file mode.");
                stage = "DACPAC schema comparison";
                return (name, Compare(srcPath, dstPath));
            });
            stage = "Display comparison results";
            database = captured.name; result = captured.Item2; nodes = result.Differences.ToArray();
            foreach (var d in nodes)
            {
                var obj = d.SourceObject ?? d.TargetObject;
                grid.Rows.Add(false, d.UpdateAction.ToString(), obj?.ObjectType.Name ?? "Property", obj?.Name.ToString() ?? "(model property)", d.SourceObject == null ? "—" : "Present", d.TargetObject == null ? "—" : "Present", d.UpdateAction.ToString() == "Add" ? "Not in target" : d.UpdateAction.ToString() == "Delete" ? "Not in source" : "Definition differs");
            }
            UpdateSummary(); comparedAt.Text = "Last compared " + DateTime.Now.ToString("g"); ApplyFilter();
            var entry=NewRecord("Comparison","Compared",database??"");entry.Source=srcPath!;entry.Target=dstPath!;entry.Changes=CaptureChanges();Archive(entry);
            status.Text = $"{nodes.Length} differences. Select desired objects. Snapshots: {output}";
        }
        catch (Exception ex) { result = null; Archive(NewRecord("Comparison","Failed",db)); status.Text = "Failed: " + stage; ShowFailure(stage, ex, diagnostics); }
        finally { Busy(false); }
    }

    void Preview()
    {
        before.Clear(); after.Clear();
        if (result == null || grid.CurrentRow == null || grid.CurrentRow.Index >= nodes.Length) return;
        try {
            var d = nodes[grid.CurrentRow.Index];
            if (d.UpdateAction.ToString() != "Add") before.Text = result.GetDiffEntryTargetScript(d) ?? "";
            if (d.UpdateAction.ToString() != "Delete") after.Text = result.GetDiffEntrySourceScript(d) ?? "";
        } catch { before.Text = "Definition preview unavailable."; }
    }

    sealed class TableRebuildRequiredException(string message) : Exception(message) { }
    static bool InfrastructureChange(SchemaDifference d)
    {
        var obj=d.SourceObject??d.TargetObject;
        var type=obj?.ObjectType.Name??"";
        var name=obj?.Name.ToString()??"";
        return type is "Login" or "User" or "Role" or "DatabaseRole" or "ServerRole" or "Permission" or "RoleMembership" || name.Contains("[SqlMcpAudit]",StringComparison.OrdinalIgnoreCase) || name.Contains("SqlMcpDataWriter_db_mcp",StringComparison.OrdinalIgnoreCase);
    }
    async Task Export()
    {
        grid.EndEdit();
        var chosen = grid.Rows.Cast<DataGridViewRow>().Select(r => r.Cells[0].Value is true).ToArray();
        if (!chosen.Any(x => x)) { MessageBox.Show("Select at least one change."); return; }
        if (!deletes.Checked && nodes.Where((d,i) => chosen[i] && d.UpdateAction.ToString() == "Delete").Any()) { MessageBox.Show("Delete selection is disabled."); return; }
        if(nodes.Where((d,i)=>chosen[i] && InfrastructureChange(d)).Any()) {
            MessageBox.Show(this,"Security or SQL MCP infrastructure changes are selected. Exclude them before generating a customer script.","Protected objects"); return;
        }
        if (MessageBox.Show("Generate script only. Review all operations and test on a restored database before execution. Continue?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        Busy(true);
        try {
            status.Text = "Generating dependency-aware script...";
            string BuildPlan(bool allowRebuild) {
                var fresh = Compare(srcPath!, dstPath!, allowRebuild);
                var list = fresh.Differences.ToArray();
                if (list.Length != nodes.Length || list.Where((d,i) => Key(d) != Key(nodes[i])).Any()) throw new InvalidOperationException("Comparison changed; compare again.");
                for (int pass = 0; pass < list.Length + 1; pass++) {
                    bool changed = false;
                    for (int i = 0; i < list.Length; i++)
                        if (!chosen[i] && list[i].Included && list[i].IsExcludable) { fresh.Exclude(list[i]); if (!list[i].Included) changed = true; }
                    if (!changed) break;
                }
                if (list.Where((d,i) => d.Included != chosen[i]).Any()) throw new InvalidOperationException("Selected changes conflict with dependencies. Adjust selection; no script was saved.");
                var generated = fresh.GenerateScript(database!);
                var details = new System.Text.StringBuilder();
                details.AppendLine("Success: " + generated.Success);
                details.AppendLine("Database script length: " + (generated.Script?.Length ?? 0));
                details.AppendLine("Master script length: " + (generated.MasterScript?.Length ?? 0));
                details.AppendLine("AllowTableRecreation="+allowRebuild+"; BlockOnPossibleDataLoss=True");
                foreach (var error in fresh.GetErrors()) details.AppendLine(error.ToString());
                // Result diagnostics vary between DacFx versions. Read public diagnostic members only.
                foreach (var name in new[] { "Errors", "Messages", "Warnings", "Diagnostics", "ErrorMessage", "Exception", "GetErrors", "GetMessages" })
                {
                    try {
                        var t = generated.GetType();
                        var value = t.GetProperty(name)?.GetValue(generated) ??
                            t.GetMethod(name, Type.EmptyTypes)?.Invoke(generated, null);
                        if (value is System.Collections.IEnumerable items && value is not string)
                            foreach (var item in items) details.AppendLine(name + ": " + item);
                        else if (value != null) details.AppendLine(name + ": " + value);
                    } catch { /* Optional diagnostic member unavailable. */ }
                }
                details.AppendLine("Selected changes:");
                foreach (var d in list.Where((d,i) => chosen[i])) details.AppendLine(Key(d));
                if (!generated.Success && !allowRebuild && details.ToString().Contains("SQL74503",StringComparison.OrdinalIgnoreCase))
                    throw new TableRebuildRequiredException(details.ToString());
                if (!generated.Success)
                    throw new InvalidOperationException("DacFx failed to generate SQL. A required table rebuild or model validation error may be blocking the plan.\n" + details);
                if (string.IsNullOrWhiteSpace(generated.Script))
                    throw new InvalidOperationException("DacFx returned no database script.\n" + details);
                if (!string.IsNullOrWhiteSpace(generated.MasterScript))
                    throw new InvalidOperationException("DacFx returned a separate master script. Server-level operations require review and are not exported automatically.\n" + details);
                if (!allowRebuild && Regex.IsMatch(generated.Script, @"(?im)^\s*DROP\s+TABLE\s+(?!#)|^\s*CREATE\s+TABLE\s+[^\r\n]*tmp_ms_xx_", RegexOptions.CultureInvariant))
                    throw new InvalidOperationException("The generated plan drops or rebuilds a table. Export blocked.");
                return generated.Script;
            }
            string script;
            bool rebuildApproved=false;
            try { script=await Task.Run(()=>BuildPlan(false)); }
            catch(TableRebuildRequiredException ex) {
                using var review=new Form { Text="Review required table recreation", ClientSize=new Size(850,550), StartPosition=FormStartPosition.CenterParent };
                var detailsBox=new TextBox { Dock=DockStyle.Fill, Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Both, Text=ex.Message };
                var approve=new Button { Text="Approve rebuild — generate SQL only", AutoSize=true, DialogResult=DialogResult.Yes };
                var cancel=new Button { Text="Cancel", AutoSize=true, DialogResult=DialogResult.Cancel };
                var controls=new FlowLayoutPanel { Dock=DockStyle.Bottom, Height=48 }; controls.Controls.AddRange([approve,cancel]);
                review.Controls.Add(detailsBox);review.Controls.Add(controls);review.CancelButton=cancel;
                if(review.ShowDialog(this)!=DialogResult.Yes) { var cancelled=NewRecord("SQL generation","Cancelled",database??"");cancelled.Changes=CaptureChanges();Archive(cancelled);status.Text="Table recreation not approved.";return; }
                rebuildApproved=true;
                script=await Task.Run(()=>BuildPlan(true));
                using var plan=new Form { Text="Review generated SQL — table recreation approved", ClientSize=new Size(950,650), StartPosition=FormStartPosition.CenterParent };
                var body=new TextBox { Dock=DockStyle.Fill, Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Both, WordWrap=false, Text=script };
                var panel=new FlowLayoutPanel { Dock=DockStyle.Bottom, Height=48 };
                panel.Controls.AddRange([new Button{Text="Save SQL (not execute)",AutoSize=true,DialogResult=DialogResult.Yes},new Button{Text="Cancel",AutoSize=true,DialogResult=DialogResult.Cancel}]);
                plan.Controls.Add(body);plan.Controls.Add(panel);
                if(plan.ShowDialog(this)!=DialogResult.Yes){var cancelled=NewRecord("SQL generation","Cancelled",database??"");cancelled.Changes=CaptureChanges();Archive(cancelled);status.Text="SQL export cancelled.";return;}
            }
            var file = Path.Combine(output!, "Update-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6] + ".sql");
            // Keep the DacFx SQLCMD semantics intact; add an early guard before any generated DDL.
            var header = "-- PDLM v" + AppVersion + " | SQLCMD deployment script\r\n" +
                "-- SSMS: Query > SQLCMD Mode. Run the entire script in a NEW query window.\r\n" +
                "-- Verify the destination server and database; test against a restored backup first.\r\n" +
                "-- Do not remove SQLCMD directives or execute individual batches.\r\n" +
                ":setvar PDLM_SQLCMD_ENABLED \"YES\"\r\nGO\r\n" +
                ":on error exit\r\nGO\r\n" +
                "IF N'$(PDLM_SQLCMD_ENABLED)' <> N'YES'\r\nBEGIN\r\n" +
                "    RAISERROR(N'PDLM: SQLCMD Mode is required. Stop and open a new SQLCMD query.', 16, 1);\r\n" +
                "    SET NOEXEC ON;\r\nEND;\r\nGO\r\n\r\n";
            File.WriteAllText(file, header + script, new System.Text.UTF8Encoding(true));
            File.WriteAllLines(Path.ChangeExtension(file, ".selection.txt"), nodes.Where((d,i) => chosen[i]).Select(Key));
            var entry=NewRecord("SQL export","Generated",database??"");entry.Source=srcPath!;entry.Target=dstPath!;entry.Script=file;entry.Changes=CaptureChanges();if(rebuildApproved)entry.Events.Add(new(DateTimeOffset.Now,Environment.UserName,"Rebuild approved","User approved table recreation for script generation only."));Archive(entry);
            status.Text = "Script saved: " + file;
            MessageBox.Show(this,"SQLCMD script exported.\n\nIMPORTANT: Open a NEW SSMS query, enable Query > SQLCMD Mode, verify the destination server and database, and execute the complete file only after testing on a restored backup.\n\nNo database changes executed by PDLM.\n"+file,"SQLCMD mode required",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        } catch (Exception ex) { var failed=NewRecord("SQL generation","Failed",database??"");failed.Changes=CaptureChanges();Archive(failed); status.Text = "Script generation blocked."; ShowFailure("Generate selected SQL", ex); }
        finally { Busy(false); }
    }
}