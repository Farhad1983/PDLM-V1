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
        Application.Run(new MainForm());
    }
}

sealed class MainForm : Form
{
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

    public MainForm()
    {
        Text = "PDLM V1 | SQL Server Schema Compare";
        Width = 1250; Height = 850; MinimumSize = new Size(850, 600);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(12) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var inputs = connectionInputs = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3 };
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        void Row(string label, TextBox box, Action? browse = null)
        {
            int i = inputs.RowCount++;
            inputs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            inputs.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, i);
            inputs.Controls.Add(box, 1, i);
            if (browse != null) { var b = new Button { Text = box == source || box == target ? "Connect..." : "Browse...", AutoSize = true }; b.Click += (_, _) => browse(); inputs.Controls.Add(b, 2, i); }
        }
        void Browse(TextBox box) { using var d = new OpenFileDialog { Filter = "DACPAC (*.dacpac)|*.dacpac" }; if (d.ShowDialog() == DialogResult.OK) box.Text = d.FileName; }
        void Configure(bool isSource)
        {
            using var dialog = new ConnectionDialog(isSource ? "Source" : "Target", isSource ? sourceConnection : targetConnection);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var cs = new SqlConnectionStringBuilder(dialog.ConnectionString);
            var summary = cs.DataSource + " / " + cs.InitialCatalog + (cs.IntegratedSecurity ? " (Windows)" : " (SQL Login)");
            if (isSource) { sourceConnection = dialog.ConnectionString; source.Text = summary; sourceFile.Clear(); }
            else { targetConnection = dialog.ConnectionString; target.Text = summary; targetFile.Clear(); }
            result = null; nodes = []; grid.Rows.Clear(); before.Clear(); after.Clear(); generate.Enabled = select.Enabled = clear.Enabled = false;
            status.Text = "Connection configured. Run Extract + Compare.";
        }
        Row("Source database", source, () => Configure(true));
        Row("Source DACPAC (optional)", sourceFile, () => Browse(sourceFile));
        Row("Target database", target, () => Configure(false));
        Row("Target DACPAC (optional)", targetFile, () => Browse(targetFile));
        Row("Target DB name (file mode)", targetName);
        Row("Output folder", folder, () => { using var d = new FolderBrowserDialog(); if (d.ShowDialog() == DialogResult.OK) folder.Text = d.SelectedPath; });
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true };
        buttons.WrapContents = true;
        buttons.Controls.AddRange([extractSource, extractTarget, compare, generate, select, clear, deletes]);
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Use", HeaderText = "Include", FillWeight = 15 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Action", ReadOnly = true, FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Type", ReadOnly = true, FillWeight = 35 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Object", ReadOnly = true });
        grid.CurrentCellDirtyStateChanged += (_, _) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.SelectionChanged += (_, _) => Preview();
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        var tabs1 = new TabControl { Dock = DockStyle.Fill }; var page1 = new TabPage("Target / Before"); page1.Controls.Add(before); tabs1.TabPages.Add(page1);
        var tabs2 = new TabControl { Dock = DockStyle.Fill }; var page2 = new TabPage("Source / Desired"); page2.Controls.Add(after); tabs2.TabPages.Add(page2);
        split.Panel1.Controls.Add(tabs1); split.Panel2.Controls.Add(tabs2);
        layout.Controls.Add(inputs, 0, 0); layout.Controls.Add(buttons, 0, 1); layout.Controls.Add(grid, 0, 2); layout.Controls.Add(split, 0, 3); layout.Controls.Add(status, 0, 4);
        Controls.Add(layout);
        extractSource.Click += async (_, _) => await ExportSnapshot(true);
        extractTarget.Click += async (_, _) => await ExportSnapshot(false);
        compare.Click += async (_, _) => await CaptureAndCompareAsync();
        generate.Click += async (_, _) => await Export();
        select.Click += (_, _) => { foreach (DataGridViewRow row in grid.Rows) row.Cells[0].Value = nodes[row.Index].UpdateAction.ToString() != "Delete"; };
        clear.Click += (_, _) => { foreach (DataGridViewRow row in grid.Rows) row.Cells[0].Value = false; };
        deletes.CheckedChanged += (_, _) => { if (!deletes.Checked) foreach (DataGridViewRow row in grid.Rows) if (nodes[row.Index].UpdateAction.ToString() == "Delete") row.Cells[0].Value = false; };
    }

    static SchemaComparisonResult Compare(string src, string dst)
    {
        var comparison = new SchemaComparison(new SchemaCompareDacpacEndpoint(src), new SchemaCompareDacpacEndpoint(dst))
        {
            Options = new DacDeployOptions { BlockOnPossibleDataLoss = true, DropObjectsNotInSource = true, DropPermissionsNotInSource = false, DropRoleMembersNotInSource = false, ScriptDatabaseOptions = false, IncludeTransactionalScripts = true }
        };
        var r = comparison.Compare();
        if (!r.IsValid) throw new InvalidOperationException("Invalid comparison. Check SQL Server versions and model dependencies.");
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
        var dac = new DacServices(cs.ConnectionString);
        dac.Message += (_, e) => diagnostics?.Enqueue(e.Message.ToString());
        dac.Extract(path, cs.InitialCatalog, "PDLM", new Version(1,0,0), extractOptions: new DacExtractOptions { ExtractAllTableData = false });
        return cs.InitialCatalog;
    }

    static string Key(SchemaDifference d) => d.UpdateAction + "|" + (d.SourceObject ?? d.TargetObject)?.ObjectType.Name + "|" + (d.SourceObject ?? d.TargetObject)?.Name;

    void Busy(bool busy)
    {
        extractSource.Enabled = extractTarget.Enabled = !busy;
        compare.Enabled = !busy; generate.Enabled = select.Enabled = clear.Enabled = !busy && result != null;
        grid.Enabled = !busy; deletes.Enabled = !busy; if (connectionInputs != null) connectionInputs.Enabled = !busy;
    }

    void ShowFailure(string stage, Exception ex, ConcurrentQueue<string>? diagnostics = null)
    {
        var detail = "UTC: " + DateTime.UtcNow.ToString("O") + "\nStage: " + stage + "\nDacFx: " + typeof(DacServices).Assembly.GetName().Version + "\n" + ex.ToString() + "\nDacFx messages:\n" + string.Join("\n", diagnostics?.ToArray() ?? []);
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

    async Task ExportSnapshot(bool isSource)
    {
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
            status.Text = "DACPAC saved: " + destination;
            MessageBox.Show(this, "Schema-only DACPAC exported successfully. No database changes executed.\n\n" + destination, "PDLM", MessageBoxButtons.OK, MessageBoxIcon.Information);
        } catch (Exception ex) { status.Text = "DACPAC export failed."; ShowFailure(isSource ? "Source DACPAC export" : "Target DACPAC export", ex, diagnostics); }
        finally { try { File.Delete(temporary); } catch { } Busy(false); }
    }

    async Task CaptureAndCompareAsync()
    {
        result = null; grid.Rows.Clear(); nodes = []; before.Clear(); after.Clear(); Busy(true);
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
                grid.Rows.Add(false, d.UpdateAction.ToString(), obj?.ObjectType.Name ?? "Property", obj?.Name.ToString() ?? "(model property)");
            }
            status.Text = $"{nodes.Length} differences. Select desired objects. Snapshots: {output}";
        }
        catch (Exception ex) { result = null; status.Text = "Failed: " + stage; ShowFailure(stage, ex, diagnostics); }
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

    async Task Export()
    {
        grid.EndEdit();
        var chosen = grid.Rows.Cast<DataGridViewRow>().Select(r => r.Cells[0].Value is true).ToArray();
        if (!chosen.Any(x => x)) { MessageBox.Show("Select at least one change."); return; }
        if (!deletes.Checked && nodes.Where((d,i) => chosen[i] && d.UpdateAction.ToString() == "Delete").Any()) { MessageBox.Show("Delete selection is disabled."); return; }
        if (MessageBox.Show("Generate script only. Review all operations and test on a restored database before execution. Continue?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        Busy(true);
        try {
            status.Text = "Generating dependency-aware script...";
            var script = await Task.Run(() => {
                var fresh = Compare(srcPath!, dstPath!);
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
                if (!generated.Success || string.IsNullOrWhiteSpace(generated.Script) || !string.IsNullOrWhiteSpace(generated.MasterScript))
                    throw new InvalidOperationException("Script generation failed or requires a separate master script. No script exported.");
                return generated.Script;
            });
            var file = Path.Combine(output!, "Update-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6] + ".sql");
            File.WriteAllText(file, script);
            File.WriteAllLines(Path.ChangeExtension(file, ".selection.txt"), nodes.Where((d,i) => chosen[i]).Select(Key));
            status.Text = "Script saved: " + file;
            MessageBox.Show("SQL exported. No database changes executed.\n" + file);
        } catch (Exception ex) { status.Text = "Script generation blocked."; ShowFailure("Generate selected SQL", ex); }
        finally { Busy(false); }
    }
}