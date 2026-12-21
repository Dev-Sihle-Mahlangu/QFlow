# Troubleshooting

| Problem | Fix |
|---|---|
| `Cannot open database` / LocalDB not found | Install the *Data storage and processing* workload or SQL Server Express and change the server in `appsettings.json`. Check: `sqllocaldb info`. |
| `There is already an object named 'AspNetRoles'` | The DB was created by `EnsureCreated` before a migration existed. Drop it (`Drop-Database`) and run again after `Add-Migration InitialCreate`. |
| `The model for context has pending changes` | Add a new migration after changing entities. |
| `NU1301` / packages will not restore | Check your NuGet source (api.nuget.org) and network/proxy. |
| `SDK for .NET 10 not found` | Install the .NET 10 SDK from dotnet.microsoft.com. |
| `Add-Migration` not recognised | The `Microsoft.EntityFrameworkCore.Tools` package is in QFlow.Web; restore, then reopen the Package Manager Console. Or use `dotnet ef` from a terminal. |
| Live updates stay red | Check the browser console; the page must be served from the same origin as the hub (`/hubs/queue`). |
| Demo users missing | Demo data seeds only in the Development environment and only when the database has no organisations. |
| Port in use | Edit `applicationUrl` in `src/QFlow.Web/Properties/launchSettings.json`. |

When reporting an error, include the full message, the file/line and what you clicked.
