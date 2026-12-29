using Microsoft.Data.SqlClient;
using System.Text.Json;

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
    readonly NumericUpDown timeout = new() { Minimum = 3, Maximum = 120, Value = 15, Dock = DockStyle.Left };
    readonly Button test = new() { Text = "Test connection", AutoSize = true };
    readonly Button load = new() { Text = "Load databases", AutoSize = true };
    readonly Button connect = new() { Text = "Connect", AutoSize = true };
    readonly Button cancel = new() { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
    readonly Label status = new() { AutoSize = true, MaximumSize = new Size(560,0) };
    readonly TableLayoutPanel fields = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
    static string HistoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PDLM", "connections.json");
    sealed record Profile(string Server, string Database, bool Windows, bool Encrypt, bool Trust);
    List<Profile> history = [];
    public string ConnectionString { get; private set; } = "";

    public ConnectionDialog(string title, string existing)
    {
        Text = title + " — Connect to SQL Server";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(620, 480);
        MinimumSize = new Size(620, 480);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        Font = new Font("Segoe UI", 10);
        var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16), AutoScroll = true };
        root.Controls.Add(new Label { Text = "Connect to Database Engine", Font = new Font("Segoe UI", 16, FontStyle.Bold), AutoSize = true });
        fields.Width = 570; fields.Dock = DockStyle.None;
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        void Row(string caption, Control control) { int i = fields.RowCount++; fields.RowStyles.Add(new RowStyle(SizeType.AutoSize)); fields.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left },0,i); fields.Controls.Add(control,1,i); }
        auth.Items.AddRange(["Windows Authentication", "SQL Server Authentication"]); auth.SelectedIndex = 0;
        encryption.Items.AddRange(["Mandatory (recommended)", "Optional"]); encryption.SelectedIndex = 0;
        Row("Server name", server); Row("Authentication",auth); Row("Login",login); Row("Password",password); Row("Database",db); Row("Encryption",encryption); Row("Connection timeout",timeout);
        root.Controls.Add(fields); root.Controls.Add(trust); root.Controls.Add(remember);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false }; buttons.Controls.AddRange([load,test,connect,cancel]); root.Controls.Add(buttons); root.Controls.Add(status);
        Controls.Add(root); CancelButton = cancel;
        auth.SelectedIndexChanged += (_,_) => ToggleAuth();
        server.SelectionChangeCommitted += (_,_) => { var p = history.FirstOrDefault(x => x.Server == server.Text); if (p != null) { auth.SelectedIndex = p.Windows ? 0 : 1; db.Text = p.Database; encryption.SelectedIndex = p.Encrypt ? 0 : 1; trust.Checked = p.Trust; login.Clear(); password.Clear(); } };
        try { if(File.Exists(HistoryPath)) history = JsonSerializer.Deserialize<List<Profile>>(File.ReadAllText(HistoryPath)) ?? []; } catch { }
        server.Items.AddRange(history.Select(x => x.Server).Distinct().Cast<object>().ToArray());
        if (!string.IsNullOrWhiteSpace(existing)) {
            try { var c = new SqlConnectionStringBuilder(existing); server.Text = c.DataSource; db.Text = c.InitialCatalog; auth.SelectedIndex = c.IntegratedSecurity ? 0 : 1; login.Text = c.UserID; password.Text = c.Password; trust.Checked = c.TrustServerCertificate; encryption.SelectedIndex = c.Encrypt.ToString().Equals("Optional",StringComparison.OrdinalIgnoreCase) || c.Encrypt.ToString().Equals("False",StringComparison.OrdinalIgnoreCase) ? 1 : 0; timeout.Value = Math.Clamp(c.ConnectTimeout,3,120); } catch { }
        }
        ToggleAuth();
        load.Click += async (_,_) => await Run(true,false);
        test.Click += async (_,_) => await Run(false,false);
        connect.Click += async (_,_) => await Run(false,true);
    }
    void ToggleAuth() { login.Enabled = password.Enabled = auth.SelectedIndex == 1; }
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
        fields.Enabled = trust.Enabled = remember.Enabled = load.Enabled = test.Enabled = connect.Enabled = cancel.Enabled = false;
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
                var previous = db.Text; db.Items.Clear(); db.Items.AddRange(names.Cast<object>().ToArray()); db.Text = previous; if(string.IsNullOrWhiteSpace(previous) && names.Count > 0) db.SelectedIndex = 0;
                status.Text = names.Count + " accessible databases found."; db.DroppedDown = false;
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
        finally { if(!IsDisposed) { fields.Enabled = trust.Enabled = remember.Enabled = load.Enabled = test.Enabled = connect.Enabled = cancel.Enabled = true; ControlBox = true; } }
    }
}
