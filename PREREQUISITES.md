# Before Day 1: laptop checklist

Install these **before** the course. Allow 30 to 40 minutes. Open a terminal and run each check command.

| Tool | Version | Check command | Where to get it |
|---|---|---|---|
| .NET SDK | 8.x | `dotnet --version` (shows 8.x) | https://dotnet.microsoft.com/download/dotnet/8.0 |
| Node.js | 20.x or newer | `node --version` | https://nodejs.org |
| Git | any recent | `git --version` | https://git-scm.com |
| Azure CLI | latest | `az --version` | https://learn.microsoft.com/cli/azure/install-azure-cli |
| VS Code | latest | open it | https://code.visualstudio.com |
| VS Code extension: **C# Dev Kit** | | Extensions panel, search "C# Dev Kit" | VS Code |
| VS Code extension: **Claude Code** | | Extensions panel, search "Claude Code" | VS Code (you already have a licence) |
| `psql` (optional) | any | `psql --version` | PostgreSQL client tools. Not required. |

## Check your access

1. Open a terminal and run `az login`. A browser window opens. Sign in with the **lab account** you will be given at the start of Day 1 (`User-NN-Claude-FDE@...`). The instructor provides the password.
2. Run `az account show`. You should see your lab email.

You **do not** create anything in the Azure portal or Azure AI Foundry.

## Network

Your laptop must be able to reach: `github.com`, `nuget.org` (NuGet packages), `registry.npmjs.org` (npm), `*.azure.com`, `*.windows.net`, `*.openai.azure.com`, `*.postgres.database.azure.com`, and `*.search.windows.net`. If your corporate network blocks any of these, tell your instructor before Day 1.

## Never put in this repo

Keys, tokens, passwords, real patient data, real recordings. `appsettings.Local.json` is git-ignored on purpose.
