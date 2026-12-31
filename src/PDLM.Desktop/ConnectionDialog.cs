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
    readonly CheckBox remember = new() { Text = "Save connection profile", AutoSize = true, Checked = true };
    readonly ComboBox profiles = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox profileName = new() { Dock = DockStyle.Fill, PlaceholderText = "Optional friendly name" };
    readonly Button removeProfile = new() { Text = "Delete selected profile", AutoSize = true };
    bool restoring;
    bool running;
    readonly CheckBox rememberPassword = new() { Text = "Remember password securely (this Windows account only)", AutoSize = true };
    public bool RememberPassword => rememberPassword.Checked && auth.SelectedIndex == 1;
    readonly NumericUpDown timeout = new() { Minimum = 3, Maximum = 120, Value = 15, Dock = DockStyle.Fill };
    readonly Button test = new() { Text = "Test && Load Databases", AutoSize = true };
    readonly Button connect = new() { Text = "Connect", AutoSize = true };
    readonly Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
    readonly Label status = new() { AutoSize = true, MaximumSize = new Size(470,0) };
    readonly TableLayoutPanel fields = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
    readonly ErrorProvider errors = new() { BlinkStyle = ErrorBlinkStyle.NeverBlink };
    bool serverVerified;
    static string HistoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PDLM", "connections.json");
    sealed record Profile(string Server, string Database, bool Windows, bool Encrypt, bool Trust, string? Login = null, int Timeout = 15, string? Name = null, DateTimeOffset? LastUsed = null)
    {
        public override string ToString() => (string.IsNullOrWhiteSpace(Name) ? "" : Name + " | ") + Server + " / " + Database + " / " + (Login ?? (Windows ? "Windows" : "SQL login")) + (LastUsed is { } t ? " | " + t.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "");
    }
    List<Profile> history = [];
    public string ConnectionString { get; private set; } = "";

    public ConnectionDialog(string title, string existing, bool passwordSaved = false)
    {
        Text = title + " — Connect to SQL Server";
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = false; MinimizeBox = false;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(760, 560);
        MinimumSize = SizeFromClientSize(new Size(640, 560));
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, AutoScroll = true, ColumnCount = 1, RowCount = 8, Padding = new Padding(12), GrowStyle = TableLayoutPanelGrowStyle.FixedSize };
        for (int i = 0; i < 8; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        errors.ContainerControl = this;
        root.Controls.Add(new Label { Text = "Connect to Database Engine", Font = new Font("Segoe UI", 16, FontStyle.Bold), AutoSize = true, Dock = DockStyle.Fill }, 0, 0);
        fields.Dock = DockStyle.Fill; fields.AutoSize = false; fields.RowCount = 9; fields.Height = 288; fields.Margin = new Padding(0,4,0,4);
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        int fieldRow = 0;
        void Row(string caption, Control control) { int i = fieldRow++; fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 32)); fields.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left },0,i); control.Margin = new Padding(3,3,22,3); control.Dock = DockStyle.Fill; fields.Controls.Add(control,1,i); }
        auth.Items.AddRange(["Windows Authentication", "SQL Server Authentication"]); auth.SelectedIndex = 0;
        encryption.Items.AddRange(["Mandatory (recommended)", "Optional"]); encryption.SelectedIndex = 0;
        Row("Saved profiles", profiles); Row("Profile name", profileName); Row("Server name", server); Row("Authentication",auth); Row("Login",login); Row("Password",password); Row("Database",db); Row("Encryption",encryption); Row("Connection timeout",timeout);
        root.RowStyles[1] = new RowStyle(SizeType.Absolute, 296);
        root.Controls.Add(fields,0,1); root.Controls.Add(trust,0,2); root.Controls.Add(remember,0,3);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true }; buttons.Controls.AddRange([test,connect,cancel]); root.Controls.Add(rememberPassword,0,4); root.Controls.Add(removeProfile,0,5); root.Controls.Add(buttons,0,6); root.Controls.Add(status,0,7);
        Controls.Add(root); CancelButton = cancel;
        auth.SelectedIndexChanged += (_,_) => ToggleAuth();
        try { if(File.Exists(HistoryPath)) history = JsonSerializer.Deserialize<List<Profile>>(File.ReadAllText(HistoryPath)) ?? []; } catch { status.Text = "Could not read saved profiles."; }
        RefreshProfiles();
        profiles.SelectionChangeCommitted += (_,_) => { if(profiles.SelectedItem is Profile p) RestoreProfile(p); };
        removeProfile.Click += (_,_) => {
            if(profiles.SelectedItem is not Profile p) return;
            if(MessageBox.Show(this, "Delete this saved profile?", "PDLM", MessageBoxButtons.YesNo, MessageBoxIcon.Question)!=DialogResult.Yes) return;
            var next = history.Where(x => x != p).ToList();
            try { Persist(next); history = next; RefreshProfiles(); password.Clear(); status.Text="Profile deleted."; }
            catch { status.Text="Could not delete profile from local storage."; }
        };
        if (!string.IsNullOrWhiteSpace(existing)) {
            try { var c = new SqlConnectionStringBuilder(existing); server.Text = c.DataSource; db.Text = c.InitialCatalog; auth.SelectedIndex = c.IntegratedSecurity ? 0 : 1; login.Text = c.UserID; password.Text = c.Password; trust.Checked = c.TrustServerCertificate; encryption.SelectedIndex = c.Encrypt.ToString().Equals("Optional",StringComparison.OrdinalIgnoreCase) || c.Encrypt.ToString().Equals("False",StringComparison.OrdinalIgnoreCase) ? 1 : 0; timeout.Value = Math.Clamp(c.ConnectTimeout,3,120); } catch { }
        }
        rememberPassword.Checked = passwordSaved;
        ToggleAuth();
        foreach (var control in new Control[] { server, login }) control.TextChanged += (_,_) => InvalidateServer();
        password.TextChanged += (_,_) => { if(restoring)return; serverVerified=false; ValidateFields(false,false); UpdateButtons(); };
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
    static bool SameIdentity(Profile a, Profile b) =>
        string.Equals(a.Server,b.Server,StringComparison.OrdinalIgnoreCase) &&
        string.Equals(a.Database,b.Database,StringComparison.Ordinal) &&
        a.Windows==b.Windows && string.Equals(a.Login,b.Login,StringComparison.Ordinal);
    static void Persist(List<Profile> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath)!);
        var temp=HistoryPath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllText(temp,JsonSerializer.Serialize(items,new JsonSerializerOptions { WriteIndented=true })); File.Move(temp,HistoryPath,true); }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
    void RefreshProfiles()
    {
        profiles.Items.Clear(); profiles.Items.AddRange(history.OrderByDescending(p=>p.LastUsed).Cast<object>().ToArray());
        server.Items.Clear(); server.Items.AddRange(history.Select(p=>p.Server).Distinct(StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
    }
    void RestoreProfile(Profile p)
    {
        restoring=true;
        try {
            server.Text=p.Server; auth.SelectedIndex=p.Windows?0:1; login.Text=p.Windows?"":p.Login??"";
            password.Clear(); rememberPassword.Checked=false; encryption.SelectedIndex=p.Encrypt?0:1; trust.Checked=p.Trust;
            timeout.Value=Math.Clamp(p.Timeout,3,120); profileName.Text=p.Name??""; db.Items.Clear(); db.Text=p.Database;
            remember.Checked=true;
            serverVerified=false; status.Text="Profile loaded. Enter password if required, then connect or reload databases.";
        } finally { restoring=false; ToggleAuth(); ValidateFields(false,false); UpdateButtons(); }
    }
    protected override void Dispose(bool disposing) { if(disposing) errors.Dispose(); base.Dispose(disposing); }
    void ToggleAuth() { login.Enabled = password.Enabled = auth.SelectedIndex == 1; rememberPassword.Enabled = auth.SelectedIndex == 1 && !running; if(auth.SelectedIndex==0)rememberPassword.Checked=false; }
    void InvalidateServer()
    {
        if(restoring) return;
        serverVerified = false;
        db.Items.Clear();
        db.Text = "";
        status.Text = "Test the server connection to load databases.";
        ValidateFields(true, false);
        UpdateButtons();
    }
    void UpdateButtons()
    {
        connect.Enabled = !running && !string.IsNullOrWhiteSpace(db.Text);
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
        running=true; removeProfile.Enabled=rememberPassword.Enabled=false;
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
                        try {
                            var user = c.IntegratedSecurity ? System.Security.Principal.WindowsIdentity.GetCurrent().Name : c.UserID;
                            var p = new Profile(c.DataSource,c.InitialCatalog,c.IntegratedSecurity,encryption.SelectedIndex==0,c.TrustServerCertificate,user,c.ConnectTimeout,profileName.Text.Trim(),DateTimeOffset.UtcNow);
                            var next = history.Where(old => !SameIdentity(old,p)).Prepend(p).ToList();
                            Persist(next); history=next;
                        } catch { MessageBox.Show(this,"Connected successfully, but the profile could not be saved.","PDLM",MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                    }
                    DialogResult = DialogResult.OK; Close();
                }
            }
        } catch(SqlException ex) { status.Text = "SQL connection failed (error " + ex.Number + "). Check server, authentication, TLS and database access."; }
        catch(InvalidOperationException ex) { status.Text = ex.Message; }
        catch(Exception) { status.Text = "Connection failed. Check connection settings."; }
        finally { running=false; if(!IsDisposed) { removeProfile.Enabled=true; fields.Enabled = trust.Enabled = remember.Enabled = test.Enabled = cancel.Enabled = true; ControlBox = true; ToggleAuth(); UpdateButtons(); if(list && serverVerified && db.Items.Count > 0) { db.Focus(); db.DroppedDown = true; } } }
    }
}
