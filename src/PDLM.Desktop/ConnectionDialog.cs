using Microsoft.Data.SqlClient;
using System.Text.Json;
using System.Net;
using System.Text.RegularExpressions;

sealed class ConnectionDialog : Form
{
    readonly ComboBox server = new() { Dock = DockStyle.Fill };
    readonly ComboBox auth = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox login = new() { Dock = DockStyle.Fill };
    readonly TextBox password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    readonly ComboBox db = new() { Dock = DockStyle.Fill };
    readonly ComboBox encryption = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox trust = new() { Text = "Trust server certificate (only for trusted environments)", AutoSize = true };
    readonly CheckBox remember = new() { Text = "Remember server and database (never password)", AutoSize = true, Checked = true };
    readonly NumericUpDown timeout = new() { Minimum = 3, Maximum = 120, Value = 15, Dock = DockStyle.Fill };
    readonly Button test = new() { Text = "Test && Load Databases", AutoSize = true };
    readonly Button connect = new() { Text = "Connect", AutoSize = true };
    readonly Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
    readonly Label status = new() { AutoSize = true, MaximumSize = new Size(470,0) };
    readonly TableLayoutPanel fields = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
    readonly ErrorProvider errors = new() { BlinkStyle = ErrorBlinkStyle.NeverBlink };
    bool serverVerified;
    static string HistoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PDLM", "connections.json");
    sealed record Profile(string Server, string Database, bool Windows, bool Encrypt, bool Trust);
    List<Profile> history = [];
    public string ConnectionString { get; private set; } = "";

    public ConnectionDialog(string title, string existing)
    {
        Text = title + " — Connect to SQL Server";
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = false; MinimizeBox = false;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(560, 420);
        MinimumSize = SizeFromClientSize(new Size(540, 420));
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, AutoScroll = true, ColumnCount = 1, RowCount = 6, Padding = new Padding(12), GrowStyle = TableLayoutPanelGrowStyle.FixedSize };
        for (int i = 0; i < 6; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        errors.ContainerControl = this;
        root.Controls.Add(new Label { Text = "Connect to Database Engine", Font = new Font("Segoe UI", 16, FontStyle.Bold), AutoSize = true, Dock = DockStyle.Fill }, 0, 0);
        fields.Dock = DockStyle.Fill; fields.AutoSize = false; fields.RowCount = 7; fields.Height = 224; fields.Margin = new Padding(0,4,0,4);
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        int fieldRow = 0;
        void Row(string caption, Control control) { int i = fieldRow++; fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); fields.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left },0,i); control.Margin = new Padding(3,3,22,3); control.Dock = DockStyle.Fill; fields.Controls.Add(control,1,i); }
        auth.Items.AddRange(["Windows Authentication", "SQL Server Authentication"]); auth.SelectedIndex = 0;
        encryption.Items.AddRange(["Mandatory (recommended)", "Optional"]); encryption.SelectedIndex = 0;
        Row("Server name", server); Row("Authentication",auth); Row("Login",login); Row("Password",password); Row("Database",db); Row("Encryption",encryption); Row("Connection timeout",timeout);
        root.RowStyles[1] = new RowStyle(SizeType.Absolute, 232);
        root.Controls.Add(fields,0,1); root.Controls.Add(trust,0,2); root.Controls.Add(remember,0,3);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true }; buttons.Controls.AddRange([test,connect,cancel]); root.Controls.Add(buttons,0,4); root.Controls.Add(status,0,5);
        Controls.Add(root); CancelButton = cancel;
        auth.SelectedIndexChanged += (_,_) => ToggleAuth();
        server.SelectionChangeCommitted += (_,_) => { var p = history.FirstOrDefault(x => x.Server == server.Text); if (p != null) { auth.SelectedIndex = p.Windows ? 0 : 1; db.Text = p.Database; encryption.SelectedIndex = p.Encrypt ? 0 : 1; trust.Checked = p.Trust; login.Clear(); password.Clear(); } };
        try { if(File.Exists(HistoryPath)) history = JsonSerializer.Deserialize<List<Profile>>(File.ReadAllText(HistoryPath)) ?? []; } catch { }
        server.Items.AddRange(history.Select(x => x.Server).Distinct().Cast<object>().ToArray());
        if (!string.IsNullOrWhiteSpace(existing)) {
            try { var c = new SqlConnectionStringBuilder(existing); server.Text = c.DataSource; db.Text = c.InitialCatalog; auth.SelectedIndex = c.IntegratedSecurity ? 0 : 1; login.Text = c.UserID; password.Text = c.Password; trust.Checked = c.TrustServerCertificate; encryption.SelectedIndex = c.Encrypt.ToString().Equals("Optional",StringComparison.OrdinalIgnoreCase) || c.Encrypt.ToString().Equals("False",StringComparison.OrdinalIgnoreCase) ? 1 : 0; timeout.Value = Math.Clamp(c.ConnectTimeout,3,120); } catch { }
        }
        ToggleAuth();
        foreach (var control in new Control[] { server, login, password }) control.TextChanged += (_,_) => InvalidateServer();
        auth.SelectedIndexChanged += (_,_) => InvalidateServer();
        encryption.SelectedIndexChanged += (_,_) => InvalidateServer();
        trust.CheckedChanged += (_,_) => InvalidateServer();
        db.TextChanged += (_,_) => { ValidateFields(false, false); UpdateButtons(); };
        serverVerified = false;
        UpdateButtons();
        test.Click += async (_,_) => await Run(true,false);
        connect.Click += async (_,_) => await Run(false,true);
        AcceptButton = test;
    }
    protected override void Dispose(bool disposing) { if(disposing) errors.Dispose(); base.Dispose(disposing); }
    void ToggleAuth() { login.Enabled = password.Enabled = auth.SelectedIndex == 1; }
    void InvalidateServer()
    {
        serverVerified = false;
        db.Items.Clear();
        db.Text = "";
        status.Text = "Test the server connection to load databases.";
        ValidateFields(true, false);
        UpdateButtons();
    }
    void UpdateButtons()
    {
        connect.Enabled = serverVerified && !string.IsNullOrWhiteSpace(db.Text);
    }
    static bool ValidServer(string value)
    {
        var v = value.Trim();
        if (v.Length == 0 || v.Length > 300 || v.Any(char.IsControl) || v.Contains(';') || v.Any(char.IsWhiteSpace)) return false;
        if (v.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase)) v = v[4..];
        var comma = v.LastIndexOf(',');
        if (comma >= 0) {
            if (!int.TryParse(v[(comma+1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var port) || port < 1 || port > 65535) return false;
            v = v[..comma];
        }
        var slash = v.IndexOf('\\');
        if (slash >= 0) {
            if (!Regex.IsMatch(v[(slash+1)..], @"^[A-Za-z0-9_][A-Za-z0-9_$-]{0,127}$")) return false;
            v = v[..slash];
        }
        if (v == "." || v.Equals("(local)",StringComparison.OrdinalIgnoreCase)) return true;
        if (IPAddress.TryParse(v.Trim('[',']'), out _)) return true;
        if (Regex.IsMatch(v, @"^[0-9.]+$")) return false;
        return v.Length <= 253 && v.TrimEnd('.').Split('.').All(label => Regex.IsMatch(label, @"^[A-Za-z0-9_](?:[A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?$"));
    }
    bool ValidateFields(bool list, bool focus)
    {
        bool ok = true;
        Control? first = null;
        void Check(Control c, string error) { errors.SetError(c,error); if(error.Length>0) { ok=false; first ??= c; } }
        Check(server, ValidServer(server.Text) ? "" : "Use a hostname, IP, host\\instance or host,port (1–65535).");
        Check(login, auth.SelectedIndex == 1 && (string.IsNullOrWhiteSpace(login.Text) || login.Text.Length > 128 || login.Text.Any(char.IsControl)) ? "Enter a SQL login (1–128 characters)." : "");
        Check(password, auth.SelectedIndex == 1 && password.Text.Length == 0 ? "Enter your SQL password." : "");
        Check(db, !list && (string.IsNullOrWhiteSpace(db.Text) || db.Text.Length > 128 || db.Text.Any(char.IsControl)) ? "Select or enter a valid database name." : "");
        if(focus && !ok) first?.Focus();
        return ok;
    }
    SqlConnectionStringBuilder Build(bool list)
    {
        if(string.IsNullOrWhiteSpace(server.Text)) throw new InvalidOperationException("Enter server name (host, port or host\\instance).");
        if(!list && string.IsNullOrWhiteSpace(db.Text)) throw new InvalidOperationException("Select or enter a database name.");
        if(auth.SelectedIndex == 1 && string.IsNullOrWhiteSpace(login.Text)) throw new InvalidOperationException("Enter SQL Server login.");
        var c = new SqlConnectionStringBuilder { DataSource = server.Text.Trim(), InitialCatalog = list ? "master" : db.Text.Trim(), IntegratedSecurity = auth.SelectedIndex == 0, ConnectTimeout = (int)timeout.Value, TrustServerCertificate = trust.Checked, PersistSecurityInfo = false, ApplicationName = "PDLM" };
        c["Encrypt"] = encryption.SelectedIndex == 0 ? "True" : "False";
        if(!c.IntegratedSecurity) { c.UserID = login.Text.Trim(); c.Password = password.Text; }
        return c;
    }
    async Task Run(bool list, bool accept)
    {
        if (!ValidateFields(list, true)) { status.Text = "Correct the highlighted connection fields."; return; }
        if (list) { serverVerified = false; db.Items.Clear(); }
        fields.Enabled = trust.Enabled = remember.Enabled = test.Enabled = connect.Enabled = cancel.Enabled = false;
        ControlBox = false;
        status.Text = "Connecting...";
        try {
            var c = Build(list);
            using var connection = new SqlConnection(c.ConnectionString);
            await connection.OpenAsync();
            if(list) {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT name FROM sys.databases WHERE state = 0 AND HAS_DBACCESS(name) = 1 ORDER BY name";
                command.CommandTimeout = (int)timeout.Value;
                using var reader = await command.ExecuteReaderAsync();
                var names = new List<string>();
                while(await reader.ReadAsync()) names.Add(reader.GetString(0));
                var previous = db.Text; db.Items.Clear(); db.Items.AddRange(names.Cast<object>().ToArray()); db.Text = names.Contains(previous) ? previous : "";
                serverVerified = true;
                status.Text = "Server connected. " + names.Count + " accessible databases found. Select a database.";
                if (names.Count == 0) status.Text = "Server connected, but no accessible databases are visible. Enter an authorized database name manually.";
            } else {
                status.Text = "Connection successful: " + connection.Database;
                if(accept) {
                    ConnectionString = c.ConnectionString;
                    if(remember.Checked) {
                        try { history.RemoveAll(x => x.Server.Equals(c.DataSource,StringComparison.OrdinalIgnoreCase)); history.Insert(0,new Profile(c.DataSource,c.InitialCatalog,c.IntegratedSecurity,encryption.SelectedIndex == 0,c.TrustServerCertificate)); Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!); File.WriteAllText(HistoryPath,JsonSerializer.Serialize(history.Take(20).ToList())); } catch { }
                    }
                    DialogResult = DialogResult.OK; Close();
                }
            }
        } catch(SqlException ex) { status.Text = "SQL connection failed (error " + ex.Number + "). Check server, authentication, TLS and database access."; }
        catch(InvalidOperationException ex) { status.Text = ex.Message; }
        catch(Exception) { status.Text = "Connection failed. Check connection settings."; }
        finally { if(!IsDisposed) { fields.Enabled = trust.Enabled = remember.Enabled = test.Enabled = cancel.Enabled = true; ControlBox = true; ToggleAuth(); UpdateButtons(); if(list && serverVerified && db.Items.Count > 0) { db.Focus(); db.DroppedDown = true; } } }
    }
}
