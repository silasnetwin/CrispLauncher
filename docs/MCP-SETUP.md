# CrispSuite MCP Server Setup

Der `CrispSuite.McpServer` stellt Coding-Agents (OpenCode, Claude Code, Codex) per **stdio JSON-RPC 2.0 (MCP)** Tools für CrispLauncher, CrispRun, CrispDock und CrispShot bereit.

## Binary

- Projekt: `mcp/CrispSuite.McpServer/CrispSuite.McpServer.csproj`
- Empfohlene installierte EXE: `C:\Users\silas\CrispLauncher\mcp\CrispSuite.McpServer.exe`

### Build / Publish (Single-File)

```powershell
dotnet publish mcp/CrispSuite.McpServer/CrispSuite.McpServer.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o C:\Users\silas\CrispLauncher\mcp
```

## Verfügbare MCP-Tools

- `crispsuite_status` – Prozess-/RAM-/Installationsstatus für alle 4 Apps
- `crispsuite_list_plugins` – liest `%AppData%\CrispSuite\active-plugins.json`
- `crispsuite_create_or_update_plugin` – erstellt/aktualisiert Plugin + registriert in `active-plugins.json`
- `crispshot_capture` – triggert CrispShot (`region` | `fullscreen` | `ocr`)
- `crispdock_add_files` – übergibt Dateipfade an CrispDock (CLI/Named Pipe)
- `crisprun_trigger` – öffnet CrispRun oder führt Query/Trigger aus

## OpenCode (`opencode.json`)

Copy-Paste in deine OpenCode-Konfiguration (z. B. global oder projektbezogen als `opencode.json`):

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "crispsuite": {
      "type": "local",
      "command": [
        "C:\\Users\\silas\\CrispLauncher\\mcp\\CrispSuite.McpServer.exe"
      ],
      "enabled": true
    }
  }
}
```

## Claude Code (`.mcp.json`)

Copy-Paste als `.mcp.json` im Projekt (oder in deiner Claude-Code-Konfiguration):

```json
{
  "mcpServers": {
    "crispsuite": {
      "type": "stdio",
      "command": "C:\\Users\\silas\\CrispLauncher\\mcp\\CrispSuite.McpServer.exe",
      "args": []
    }
  }
}
```

## Hinweis für Codex / andere MCP-Clients

- Transport: `stdio`
- Command: `C:\Users\silas\CrispLauncher\mcp\CrispSuite.McpServer.exe`
- Keine Argumente nötig
- Protokoll: MCP JSON-RPC 2.0 (`initialize`, `notifications/initialized`, `tools/list`, `tools/call`)

## Smoke-Test (manuell)

Der Server spricht JSON-RPC über stdio. Beispiel (PowerShell, Zeilenweise JSON):

```powershell
'{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"manual","version":"1.0"}}}
{"jsonrpc":"2.0","method":"notifications/initialized","params":{}}
{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}
{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"crispsuite_status","arguments":{}}}' | C:\Users\silas\CrispLauncher\mcp\CrispSuite.McpServer.exe
```
