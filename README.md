# PDLM V1

Local web tool for SQL Server schema snapshots, selective schema comparison and SQL script export. No database deployment is performed.

## Run
Install .NET 8 SDK, then run `dotnet run --project src/PDLM --no-launch-profile`. Open http://localhost:5080 on the same machine. Do not expose this unauthenticated prototype to a network.

Enter two SQL Server connection strings (including Initial Catalog) or upload schema-only DACPAC files. Source is the desired development schema; target is the customer schema. Download both snapshots, select object-level changes, then generate SQL. Deletions are excluded by default. Dependency conflicts block generation. Review the script and test on a restored database before execution in SQLCMD mode. No row data is migrated. Cross-database references and SQLCMD variables may require manual setup. Never commit actual snapshots, scripts or credentials to this public repository.

Build: `dotnet build src/PDLM`. This MVP is intended for local validation before integration into PetroERP Admin.
