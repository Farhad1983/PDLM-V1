# PDLM V1 — Windows desktop
A small WinForms SQL Server schema comparison and script export tool. No web server, browser, or automatic database deployment.

## Build and run
On Windows x64, install the .NET 8 SDK. From the repository directory run:
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
Run dist/PDLM.exe. The publish configuration is self-contained and requests single-file packaging; keep any accompanying publish files with the executable. No SSMS is needed for comparison.

## Usage
1. Source = desired Development schema; Target = current customer schema.
2. Click Connect... for Source and Target. Enter the SQL Server name or instance, choose Windows or SQL authentication, configure encryption and timeout, load accessible databases, and test the connection. Alternatively browse to a trusted existing DACPAC. A selected file takes precedence over its connection settings.
3. For an offline target, enter the actual destination database name.
4. Choose an output folder and click Extract + Compare.
5. Review before/after definitions and tick the desired object-level changes. No change is selected initially. Delete selection requires explicit opt-in.
6. Export selected SQL. Dependency conflicts block export. Each comparison creates a timestamped folder containing both DACPAC files; each export adds the SQL and selection manifest.

The connection dialog remembers recent server/database settings under %LOCALAPPDATA%/PDLM/connections.json. Passwords and login names are not persisted; the active connection string is held in memory only.

Example (Windows authentication): `Server=localhost;Initial Catalog=PetroERP;Integrated Security=True;Encrypt=True;TrustServerCertificate=False`.
For SQL authentication, provide User ID and Password in the connection string locally. Connection strings are not saved by this application. Use a valid TLS certificate and least-privilege metadata access.

## Boundaries
- Schema-only; no row data migration, backup, or script execution.
- Selection is at the top-level DacFx difference/object level; related child changes may be grouped.
- Review every generated operation, including incidental table rebuilds, constraint or index changes. Explicit delete selection and BlockOnPossibleDataLoss are not a guarantee of safe execution.
- Recompare against live customer schema before using an offline-generated script. Test on a restored database; review SQLCMD variables and cross-database references. Use SQLCMD mode when required.
- Imported DACPACs must be trusted schema-only packages. Snapshots and SQL can contain sensitive definitions; this repository is public. Do not commit credentials or customer artifacts.
- MVP source is not yet validated against PetroERP databases. Build and runtime verification on Windows is required.

Engine: Microsoft.SqlServer.DacFx 162.2.111 (pinned for initial validation).
