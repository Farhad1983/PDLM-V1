# PDLM V1 — Windows desktop
A small WinForms SQL Server schema comparison and script export tool. No web server, browser, or automatic database deployment.

## Build and run
On Windows x64, install the .NET 8 SDK. From the repository directory run:
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```
Run dist/PDLM.exe. The publish configuration is self-contained, folder-based (PublishSingleFile=false). Copy the entire dist folder, not only PDLM.exe. The build script removes the previous dist directory; never store user data there. DacFx requires physical assembly paths during DACPAC finalization. No SSMS is needed for comparison.

## Usage
1. Source = desired Development schema; Target = current customer schema.
2. Click Connect... for Source and Target. Enter the SQL Server name or instance, choose Windows or SQL authentication, configure encryption and timeout, load accessible databases, and test the connection. Alternatively browse to a trusted existing DACPAC. A selected file takes precedence over its connection settings.
3. For an offline target, enter the actual destination database name.
4. Choose an output folder and click Extract + Compare.
5. Review before/after definitions and tick the desired object-level changes. No change is selected initially. Delete selection requires explicit opt-in.
6. Export selected SQL. Dependency conflicts block export. Each comparison creates a timestamped folder containing both DACPAC files; each export adds the SQL and selection manifest.

The connection dialog remembers recent server/database settings under %LOCALAPPDATA%/PDLM/connections.json. Passwords are not persisted. Saved profiles include login name, server, database, authentication, encryption, certificate trust, timeout, friendly name and last successful connection timestamp.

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

## Standalone DACPAC export and offline support
- Configure only the Source SQL Server connection and click **Export Source DACPAC...** to save a schema-only snapshot. No target is required.
- Configure only the Target SQL Server connection and click **Export Target DACPAC...** to capture the customer's schema independently.
- Choose the output path and filename in the Save dialog. The default name includes database name and timestamp. The package is opened for validation before moving it to the destination.
- On a customer's offline machine, select the received file as Source DACPAC, connect to the local target database, then Extract + Compare and Export selected SQL. Two existing DACPACs also work offline, with the destination database name supplied explicitly.
- The published application and dependencies must already be installed/copied locally. Internet is not required for local extraction or comparison. Use trusted encrypted transfer for sensitive schema definitions. No email is sent by PDLM.

## Connection profiles
Choose Saved profiles in either connection dialog to restore previous settings. Enable Save connection profile and optionally enter a friendly name. Profiles are saved after successful database connection and sorted by last use. Multiple databases and logins on a server are supported. Delete selected profile removes it locally. Passwords must be entered again for SQL authentication. Profiles are stored locally in %LOCALAPPDATA%/PDLM/connections.json; no central service is required.
