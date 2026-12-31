# Flash MCP

Give your coding agent a local filename index on Windows. Flash exposes seven read-only MCP tools over stdio. The search kernel is written in [Blood](main.blood). The indexer and MCP transport use C#.

[Download Flash MCP for Windows x64](https://github.com/Wandory/flash-search/releases/latest/download/FlashMCP-Win64.zip) · [Инструкция на русском](README.ru.md)

## Quick start

Extract the ZIP to a permanent directory. Keep FlashMcp.exe and FlashCore.dll together. The binaries are unsigned and require Windows x64 with .NET Framework 4.8.

Open PowerShell there. Pick only the folders you want your agents to search. Replace these examples with real paths.

```powershell
.\FlashMcp.exe --index "D:\Projects" "C:\Tools"
```

Register the server with your client and start a new session.

**Codex CLI**

```powershell
codex mcp add flash -- "$PWD\FlashMcp.exe"
```

**Claude Code**

```powershell
claude mcp add --transport stdio --scope user flash -- "$PWD\FlashMcp.exe"
```

For another MCP client, choose stdio and set the command to the absolute path of FlashMcp.exe with no arguments.

> Use only Flash MCP. Check index_status, then find package.json files outside node_modules. Return up to five full paths.

## Keeping the index fresh

The first tool call loads the saved index. A background worker checks directory timestamps after loading, then every 30 minutes while active. It also batches Windows notifications for creates, deletes and renames about every 750 ms. Searches use the latest published results without waiting for a scan. Changes may take longer during heavy activity. Check `index_status` for `checking`, `watching` or `degraded` and the last completed check. If watching is unavailable, the fallback interval is five minutes.

Live updates stay in memory. Run `.\FlashMcp.exe --refresh` to rebuild the on-disk snapshot after large changes. Running `--index` again replaces the list of roots. Both commands are local only.

## Tools

| Tool | Example arguments |
| --- | --- |
| `index_status` | `{}` |
| `search_files` | `{"query":"config","extension":"json","exclude":["node_modules"]}` |
| `search_folders` | `{"query":"assets"}` |
| `find_apps` | `{"query":"Blender"}` |
| `find_projects` | `{"query":"package.json","directory":"D:\\Projects"}` |
| `recent_files` | `{"extension":"psd","limit":5}` |
| `file_info` | `{"path":"D:\\Projects\\demo\\package.json"}` |

All search terms must occur in the name, ignoring case. Search tools return 20 results by default, up to 100. Project detection uses marker files. Recent-file sorting checks at most 5,000 candidates. Narrow the directory or extension if the response says `incomplete`.

## Privacy

The compressed snapshot at `%LOCALAPPDATA%\FlashMCP\catalog.gz` contains filenames and paths in plaintext after decompression. Never upload it. Each client can query all indexed folders, even outside the current project, and may send results to its model. The MCP tools expose paths and metadata only. They cannot read document contents, launch programs or change files.

Each active process creates temporary memory-mapped blocks and releases them after roughly three idle minutes. The first request after a pause takes longer. Set FLASH_MCP_HOME for both the indexer and server to use a separate cache folder.

## Build and test

Install [Blood 0.0.28](https://github.com/anomalyco/blood/releases/tag/v0.0.28) on PATH. The build uses the Windows .NET Framework C# compiler.

```powershell
.\build.cmd
.\test.cmd million
python test_mcp.py
```

The benchmark uses a million synthetic names. The Python integration test creates an isolated index, exercises all seven tools, then checks a refresh. Blood runtime notices are in [third-party/blood](third-party/blood).
