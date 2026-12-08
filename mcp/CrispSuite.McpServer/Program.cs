using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CrispSuite.McpServer;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly string SuiteDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispSuite");
    private static readonly string PluginsDir = Path.Combine(SuiteDir, "plugins");
    private static readonly string ActivePluginsPath = Path.Combine(SuiteDir, "active-plugins.json");
    private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static readonly string[] KnownApps = ["CrispLauncher", "CrispRun", "CrispDock", "CrispShot"];
    private static readonly HashSet<string> AllowedTargets = new(StringComparer.OrdinalIgnoreCase) { "CrispLauncher", "CrispRun", "CrispDock", "CrispShot" };
    private static readonly HashSet<string> AllowedEntryTypes = new(StringComparer.OrdinalIgnoreCase) { "command", "workflow", "preset", "theme", "action" };

    public static async Task<int> Main()
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = new UTF8Encoding(false);
        Log("CrispSuite.McpServer starting (stdio JSON-RPC 2.0)");

        while (true)
        {
            var msg = await ReadMessageAsync(Console.In);
            if (msg is null) break;
            if (string.IsNullOrWhiteSpace(msg)) continue;

            JsonNode? root;
            try
            {
                root = JsonNode.Parse(msg);
            }
            catch (Exception ex)
            {
                Log("Invalid JSON: " + ex.Message);
                continue;
            }

            if (root is not JsonObject obj) continue;

            // Batch not required; handle single messages.
            var method = obj["method"]?.GetValue<string>();
            var idNode = obj["id"];

            if (string.IsNullOrWhiteSpace(method))
            {
                // Response from client or invalid; ignore.
                continue;
            }

            try
            {
                if (IsNotification(idNode))
                {
                    await HandleNotificationAsync(method!, obj);
                }
                else
                {
                    await HandleRequestAsync(idNode!, method!, obj);
                }
            }
            catch (Exception ex)
            {
                Log("Error handling " + method + ": " + ex);
                if (!IsNotification(idNode))
                {
                    WriteError(idNode!, -32603, "Internal error: " + ex.Message);
                }
            }
        }

        Log("CrispSuite.McpServer exiting");
        return 0;
    }

    private static bool IsNotification(JsonNode? idNode) => idNode is null;

    private static async Task HandleNotificationAsync(string method, JsonObject _)
    {
        switch (method)
        {
            case "notifications/initialized":
            case "initialized":
                Log("Client initialized.");
                break;
            case "exit":
                Environment.Exit(0);
                break;
            default:
                Log("Ignoring notification: " + method);
                break;
        }
        await Task.CompletedTask;
    }

    private static async Task HandleRequestAsync(JsonNode id, string method, JsonObject req)
    {
        switch (method)
        {
            case "initialize":
                HandleInitialize(id, req);
                break;
            case "ping":
                WriteResult(id, new JsonObject());
                break;
            case "tools/list":
                HandleToolsList(id);
                break;
            case "tools/call":
                await HandleToolsCallAsync(id, req);
                break;
            case "resources/list":
                WriteResult(id, new JsonObject { ["resources"] = new JsonArray() });
                break;
            case "prompts/list":
                WriteResult(id, new JsonObject { ["prompts"] = new JsonArray() });
                break;
            case "shutdown":
                WriteResult(id, new JsonObject());
                break;
            default:
                WriteError(id, -32601, "Method not found: " + method);
                break;
        }
    }

    private static void HandleInitialize(JsonNode id, JsonObject req)
    {
        var protocolVersion = req["params"]?["protocolVersion"]?.GetValue<string>() ?? "2024-11-05";
        var result = new JsonObject
        {
            ["protocolVersion"] = protocolVersion,
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject
                {
                    ["listChanged"] = false
                }
            },
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "crispsuite-mcp",
                ["version"] = "1.0.0"
            },
            ["instructions"] = "CrispSuite MCP server. Tools: crispsuite_status, crispsuite_list_plugins, crispsuite_create_or_update_plugin, crispshot_capture, crispdock_add_files, crisprun_trigger. Use crispsuite_create_or_update_plugin to create/register plugins for CrispLauncher/CrispRun/CrispDock/CrispShot."
        };
        WriteResult(id, result);
    }

    private static void HandleToolsList(JsonNode id)
    {
        var tools = new JsonArray
        {
            ToolDef(
                "crispsuite_status",
                "Prueft Status aller CrispSuite-Apps (CrispLauncher, CrispRun, CrispDock, CrispShot): laufende Prozesse, RAM (WorkingSet/Private) in MB und Installationspfade.",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject(),
                    ["additionalProperties"] = false
                }
            ),
            ToolDef(
                "crispsuite_list_plugins",
                "Liest %AppData%\\CrispSuite\\active-plugins.json und listet installierte/aktive Plugins inkl. targetApp, enabled, triggerPrefix und Dateipfaden.",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject(),
                    ["additionalProperties"] = false
                }
            ),
            ToolDef(
                "crispsuite_create_or_update_plugin",
                "Erstellt oder aktualisiert ein CrispSuite-Plugin (plugin.json + optional Skript) und registriert es in %AppData%\\CrispSuite\\active-plugins.json (enabled=true).",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["id"] = new JsonObject { ["type"] = "string", ["description"] = "Stabile Plugin-ID (lowercase, z.B. crisprun-my-plugin)." },
                        ["name"] = new JsonObject { ["type"] = "string", ["description"] = "Anzeigename des Plugins." },
                        ["targetApp"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("CrispLauncher", "CrispRun", "CrispDock", "CrispShot"), ["description"] = "Ziel-App." },
                        ["version"] = new JsonObject { ["type"] = "string", ["description"] = "Version, z.B. 1.0.0." },
                        ["author"] = new JsonObject { ["type"] = "string", ["description"] = "Autor, default silasnetwin." },
                        ["category"] = new JsonObject { ["type"] = "string", ["description"] = "Kategorie." },
                        ["description"] = new JsonObject { ["type"] = "string", ["description"] = "Kurzbeschreibung." },
                        ["entryType"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("command", "workflow", "preset", "theme", "action"), ["description"] = "Plugin-Typ." },
                        ["triggerPrefix"] = new JsonObject { ["type"] = "string", ["description"] = "Trigger/Prefix (optional)." },
                        ["scriptOrPayload"] = new JsonObject { ["type"] = "string", ["description"] = "JSON-String Payload oder Skriptinhalt/Referenz." },
                        ["scriptFileName"] = new JsonObject { ["type"] = "string", ["description"] = "Optionaler Dateiname fuer Skript (z.B. run.ps1)." },
                        ["scriptContent"] = new JsonObject { ["type"] = "string", ["description"] = "Optionaler Inhalt der Skriptdatei." },
                        ["enabled"] = new JsonObject { ["type"] = "boolean", ["description"] = "Default true." }
                    },
                    ["required"] = new JsonArray("id", "name", "targetApp", "category", "description", "entryType"),
                    ["additionalProperties"] = true
                }
            ),
            ToolDef(
                "crispshot_capture",
                "Startet CrispShot Capture (oder triggert laufende Instanz) mit optionalem Modus. Gibt Status/Ausgabe zurueck.",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["mode"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("region", "fullscreen", "ocr"), ["description"] = "Capture-Modus (default: region)." },
                        ["outDir"] = new JsonObject { ["type"] = "string", ["description"] = "Optionaler Ausgabeordner-Hinweis." }
                    },
                    ["additionalProperties"] = false
                }
            ),
            ToolDef(
                "crispdock_add_files",
                "Uebergibt Dateipfade an CrispDock, um sie ins Shelf zu legen (CLI-Argumente; optional Named Pipe).",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["files"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "string" },
                            ["description"] = "Liste absoluter Dateipfade."
                        }
                    },
                    ["required"] = new JsonArray("files"),
                    ["additionalProperties"] = false
                }
            ),
            ToolDef(
                "crisprun_trigger",
                "Oeffnet CrispRun oder fuehrt einen Query/Plugin-Trigger aus.",
                new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Optionaler Query/Trigger-Text fuer CrispRun." }
                    },
                    ["additionalProperties"] = false
                }
            )
        };

        WriteResult(id, new JsonObject { ["tools"] = tools });
    }

    private static JsonObject ToolDef(string name, string description, JsonObject inputSchema)
    {
        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = inputSchema
        };
    }

    private static async Task HandleToolsCallAsync(JsonNode id, JsonObject req)
    {
        var paramsObj = req["params"] as JsonObject;
        var toolName = paramsObj?["name"]?.GetValue<string>() ?? "";
        var args = paramsObj?["arguments"] as JsonObject ?? new JsonObject();

        try
        {
            object result = toolName switch
            {
                "crispsuite_status" => ToolStatus(),
                "crispsuite_list_plugins" => ToolListPlugins(),
                "crispsuite_create_or_update_plugin" => ToolCreateOrUpdatePlugin(args),
                "crispshot_capture" => await ToolCrispShotCaptureAsync(args),
                "crispdock_add_files" => await ToolCrispDockAddFilesAsync(args),
                "crisprun_trigger" => await ToolCrispRunTriggerAsync(args),
                _ => throw new InvalidOperationException("Unknown tool: " + toolName)
            };

            var text = JsonSerializer.Serialize(result, JsonOpts);
            WriteResult(id, new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = text }
                },
                ["isError"] = false
            });
        }
        catch (Exception ex)
        {
            var err = new { ok = false, error = ex.Message, tool = toolName };
            WriteResult(id, new JsonObject
            {
                ["content"] = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = JsonSerializer.Serialize(err, JsonOpts) }
                },
                ["isError"] = true
            });
        }
    }

    private static object ToolStatus()
    {
        var apps = new List<object>();
        foreach (var app in KnownApps)
        {
            var installDir = Path.Combine(UserProfile, app);
            var exePath = Path.Combine(installDir, app + ".exe");
            var processes = new List<object>();
            long workingSet = 0;
            long priv = 0;
            try
            {
                foreach (var p in Process.GetProcessesByName(app))
                {
                    try
                    {
                        p.Refresh();
                        workingSet += p.WorkingSet64;
                        priv += p.PrivateMemorySize64;
                        processes.Add(new
                        {
                            pid = p.Id,
                            name = p.ProcessName,
                            workingSetMb = Math.Round(p.WorkingSet64 / 1024.0 / 1024.0, 2),
                            privateMb = Math.Round(p.PrivateMemorySize64 / 1024.0 / 1024.0, 2),
                            startTime = SafeStartTime(p)
                        });
                    }
                    catch { /* process may exit mid-read */ }
                    finally { p.Dispose(); }
                }
            }
            catch { }

            apps.Add(new
            {
                name = app,
                running = processes.Count > 0,
                processCount = processes.Count,
                workingSetMb = Math.Round(workingSet / 1024.0 / 1024.0, 2),
                privateMb = Math.Round(priv / 1024.0 / 1024.0, 2),
                installDir,
                exePath,
                exeExists = File.Exists(exePath),
                processes
            });
        }

        return new
        {
            ok = true,
            server = "crispsuite-mcp",
            version = "1.0.0",
            timestamp = DateTimeOffset.Now.ToString("o"),
            suiteDir = SuiteDir,
            apps
        };
    }

    private static string? SafeStartTime(Process p)
    {
        try { return p.StartTime.ToString("o"); } catch { return null; }
    }

    private static object ToolListPlugins()
    {
        var result = new List<object>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (File.Exists(ActivePluginsPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(ActivePluginsPath));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        var obj = JsonElementToDict(el);
                        var id = obj.TryGetValue("id", out var idv) ? idv?.ToString() ?? "" : "";
                        if (!string.IsNullOrWhiteSpace(id)) seen.Add(id);
                        var pluginDir = string.IsNullOrWhiteSpace(id) ? null : Path.Combine(PluginsDir, id);
                        obj["pluginDir"] = pluginDir;
                        obj["manifestPath"] = pluginDir is null ? null : Path.Combine(pluginDir, "plugin.json");
                        obj["manifestExists"] = pluginDir is not null && File.Exists(Path.Combine(pluginDir, "plugin.json"));
                        result.Add(obj);
                    }
                }
            }
            catch (Exception ex)
            {
                return new { ok = false, error = "Failed to read active-plugins.json: " + ex.Message, activePluginsPath = ActivePluginsPath };
            }
        }

        // Also include installed plugin folders not in active list
        if (Directory.Exists(PluginsDir))
        {
            foreach (var dir in Directory.GetDirectories(PluginsDir))
            {
                var id = Path.GetFileName(dir);
                if (seen.Contains(id)) continue;
                var manifestPath = Path.Combine(dir, "plugin.json");
                if (!File.Exists(manifestPath)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                    var obj = JsonElementToDict(doc.RootElement);
                    obj["pluginDir"] = dir;
                    obj["manifestPath"] = manifestPath;
                    obj["manifestExists"] = true;
                    obj["_source"] = "plugins-dir-only";
                    result.Add(obj);
                }
                catch { }
            }
        }

        return new
        {
            ok = true,
            activePluginsPath = ActivePluginsPath,
            activePluginsExists = File.Exists(ActivePluginsPath),
            pluginsDir = PluginsDir,
            count = result.Count,
            plugins = result
        };
    }

    private static Dictionary<string, object?> JsonElementToDict(JsonElement el)
    {
        var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (el.ValueKind != JsonValueKind.Object) return dict;
        foreach (var prop in el.EnumerateObject())
        {
            dict[prop.Name] = prop.Value.ValueKind switch
            {
                JsonValueKind.String => prop.Value.GetString(),
                JsonValueKind.Number => prop.Value.TryGetInt64(out var l) ? l : prop.Value.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => prop.Value.GetRawText()
            };
        }
        return dict;
    }

    private static object ToolCreateOrUpdatePlugin(JsonObject args)
    {
        string Get(string key) => args[key]?.GetValue<string>()?.Trim() ?? "";
        bool GetBool(string key, bool def)
        {
            var node = args[key];
            if (node is null) return def;
            if (node is JsonValue v)
            {
                if (v.TryGetValue<bool>(out var b)) return b;
                if (v.TryGetValue<string>(out var s) && bool.TryParse(s, out var bs)) return bs;
            }
            return def;
        }

        var id = Get("id").ToLowerInvariant();
        var name = Get("name");
        var targetApp = Get("targetApp");
        var category = Get("category");
        var description = Get("description");
        var entryType = string.IsNullOrWhiteSpace(Get("entryType")) ? "command" : Get("entryType");
        var triggerPrefix = Get("triggerPrefix");
        var scriptOrPayload = Get("scriptOrPayload");
        var scriptFileName = Get("scriptFileName");
        var scriptContent = args["scriptContent"]?.GetValue<string>() ?? "";
        var version = string.IsNullOrWhiteSpace(Get("version")) ? "1.0.0" : Get("version");
        var author = string.IsNullOrWhiteSpace(Get("author")) ? "silasnetwin" : Get("author");
        var enabled = GetBool("enabled", true);

        // Validation (aligned with marketplace/schema/plugin.schema.json)
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(id)) errors.Add("id is required");
        if (!string.IsNullOrWhiteSpace(id) && !Regex.IsMatch(id, "^[a-z0-9._-]+$")) errors.Add("id must match ^[a-z0-9._-]+$");
        if (string.IsNullOrWhiteSpace(name)) errors.Add("name is required");
        if (string.IsNullOrWhiteSpace(targetApp)) errors.Add("targetApp is required");
        if (!string.IsNullOrWhiteSpace(targetApp) && !AllowedTargets.Contains(targetApp)) errors.Add("targetApp must be one of: CrispLauncher, CrispRun, CrispDock, CrispShot");
        if (string.IsNullOrWhiteSpace(category)) errors.Add("category is required");
        if (string.IsNullOrWhiteSpace(description)) errors.Add("description is required");
        if (string.IsNullOrWhiteSpace(entryType)) errors.Add("entryType is required");
        if (!string.IsNullOrWhiteSpace(entryType) && !AllowedEntryTypes.Contains(entryType)) errors.Add("entryType must be one of: command, workflow, preset, theme, action");
        if (!string.IsNullOrWhiteSpace(scriptFileName))
        {
            var safeName = Path.GetFileName(scriptFileName);
            if (!string.Equals(safeName, scriptFileName, StringComparison.Ordinal))
                errors.Add("scriptFileName must be a plain file name (no path)");
            if (scriptFileName.Contains("..", StringComparison.Ordinal)) errors.Add("scriptFileName must not contain '..'");
        }
        if (errors.Count > 0)
        {
            return new { ok = false, errors, schema = "marketplace/schema/plugin.schema.json" };
        }

        // Normalize targetApp/entryType casing to canonical
        targetApp = AllowedTargets.First(t => t.Equals(targetApp, StringComparison.OrdinalIgnoreCase));
        entryType = AllowedEntryTypes.First(t => t.Equals(entryType, StringComparison.OrdinalIgnoreCase));

        Directory.CreateDirectory(SuiteDir);
        Directory.CreateDirectory(PluginsDir);
        var pluginDir = Path.Combine(PluginsDir, id);
        Directory.CreateDirectory(pluginDir);

        // Write optional script file
        string? scriptPath = null;
        if (!string.IsNullOrWhiteSpace(scriptFileName))
        {
            scriptPath = Path.Combine(pluginDir, Path.GetFileName(scriptFileName));
            File.WriteAllText(scriptPath, scriptContent ?? "", new UTF8Encoding(false));
        }

        // Build manifest (compatible with CrispLauncher.PluginService)
        var manifest = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["name"] = name,
            ["targetApp"] = targetApp,
            ["version"] = version,
            ["author"] = author,
            ["category"] = category,
            ["description"] = description,
            ["entryType"] = entryType,
            ["triggerPrefix"] = triggerPrefix,
            ["scriptOrPayload"] = scriptOrPayload,
            ["enabled"] = enabled
        };
        var manifestPath = Path.Combine(pluginDir, "plugin.json");
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions(JsonOpts) { WriteIndented = true }));

        // Upsert into active-plugins.json
        var activeList = LoadActivePlugins();
        var idx = activeList.FindIndex(p => string.Equals(GetDictString(p, "id"), id, StringComparison.OrdinalIgnoreCase));
        var activeEntry = new Dictionary<string, object?>(manifest);
        activeEntry["enabled"] = true; // task: register/update as enabled:true
        if (idx >= 0) activeList[idx] = activeEntry; else activeList.Add(activeEntry);
        SaveActivePlugins(activeList);

        // Also update installed-plugins.json if it exists (keeps CrispLauncher in sync on next load too)
        UpsertInstalledPlugin(activeEntry);

        return new
        {
            ok = true,
            action = idx >= 0 ? "updated" : "created",
            plugin = activeEntry,
            paths = new
            {
                pluginDir,
                manifestPath,
                scriptPath,
                activePluginsPath = ActivePluginsPath
            }
        };
    }

    private static List<Dictionary<string, object?>> LoadActivePlugins()
    {
        try
        {
            if (!File.Exists(ActivePluginsPath)) return new List<Dictionary<string, object?>>();
            var json = File.ReadAllText(ActivePluginsPath);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<Dictionary<string, object?>>();
            var list = new List<Dictionary<string, object?>>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Object)
                    list.Add(JsonElementToDict(el));
            }
            return list;
        }
        catch
        {
            return new List<Dictionary<string, object?>>();
        }
    }

    private static void SaveActivePlugins(List<Dictionary<string, object?>> list)
    {
        Directory.CreateDirectory(SuiteDir);
        File.WriteAllText(ActivePluginsPath, JsonSerializer.Serialize(list, new JsonSerializerOptions(JsonOpts) { WriteIndented = true }));
    }

    private static string GetDictString(Dictionary<string, object?> dict, string key)
    {
        return dict.TryGetValue(key, out var v) ? v?.ToString() ?? "" : "";
    }

    private static void UpsertInstalledPlugin(Dictionary<string, object?> entry)
    {
        try
        {
            var installedPath = Path.Combine(SuiteDir, "installed-plugins.json");
            var list = new List<Dictionary<string, object?>>();
            if (File.Exists(installedPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(installedPath));
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                        if (el.ValueKind == JsonValueKind.Object) list.Add(JsonElementToDict(el));
                }
            }
            var id = GetDictString(entry, "id");
            var idx = list.FindIndex(p => string.Equals(GetDictString(p, "id"), id, StringComparison.OrdinalIgnoreCase));
            var installedEntry = new Dictionary<string, object?>(entry);
            installedEntry["isInstalled"] = true;
            installedEntry["isEnabled"] = true;
            if (idx >= 0) list[idx] = installedEntry; else list.Add(installedEntry);
            File.WriteAllText(installedPath, JsonSerializer.Serialize(list, new JsonSerializerOptions(JsonOpts) { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Log("Could not update installed-plugins.json: " + ex.Message);
        }
    }

    private static async Task<object> ToolCrispShotCaptureAsync(JsonObject args)
    {
        var mode = (args["mode"]?.GetValue<string>() ?? "region").Trim().ToLowerInvariant();
        if (mode is not ("region" or "fullscreen" or "ocr")) mode = "region";
        var outDir = args["outDir"]?.GetValue<string>()?.Trim();

        var exe = Path.Combine(UserProfile, "CrispShot", "CrispShot.exe");
        if (!File.Exists(exe))
        {
            return new { ok = false, error = "CrispShot.exe not found", expectedPath = exe };
        }

        var argList = new List<string>();
        // Best-effort CLI: support common patterns. CrispShot may ignore unknown args harmlessly.
        argList.Add("--capture");
        argList.Add(mode);
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            argList.Add("--out");
            argList.Add(outDir!);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? UserProfile
            };
            foreach (var a in argList) psi.ArgumentList.Add(a);

            var p = Process.Start(psi);
            return new
            {
                ok = true,
                action = "started",
                mode,
                exe,
                args = argList.ToArray(),
                pid = p?.Id,
                note = "CrispShot wurde gestartet/getriggert. Falls eine laufende Instanz Single-Instance nutzt, wird der Befehl je nach CrispShot-Implementierung verarbeitet."
            };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = ex.Message, exe, mode };
        }
    }

    private static async Task<object> ToolCrispDockAddFilesAsync(JsonObject args)
    {
        var filesNode = args["files"] as JsonArray;
        if (filesNode is null || filesNode.Count == 0)
            return new { ok = false, error = "files[] is required and must not be empty" };

        var files = new List<string>();
        foreach (var item in filesNode)
        {
            var p = item?.GetValue<string>()?.Trim();
            if (!string.IsNullOrWhiteSpace(p)) files.Add(p);
        }
        if (files.Count == 0) return new { ok = false, error = "No valid file paths provided" };

        // Resolve and keep existing ones (but still pass through; dock may handle missing)
        var normalized = files.Select(f => Path.GetFullPath(Environment.ExpandEnvironmentVariables(f))).ToList();
        var existing = normalized.Where(File.Exists).ToList();
        var missing = normalized.Where(f => !File.Exists(f)).ToList();

        var exe = Path.Combine(UserProfile, "CrispDock", "CrispDock.exe");
        var pipeResult = await TrySendToCrispDockPipeAsync(normalized);

        if (pipeResult.sent)
        {
            return new
            {
                ok = true,
                method = "named-pipe",
                pipe = pipeResult.pipeName,
                files = normalized,
                existingCount = existing.Count,
                missingCount = missing.Count,
                missing
            };
        }

        if (!File.Exists(exe))
        {
            return new { ok = false, error = "CrispDock.exe not found and named pipe unavailable", expectedPath = exe, pipeAttempted = pipeResult.pipeName, pipeError = pipeResult.error };
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? UserProfile
            };
            foreach (var f in normalized) psi.ArgumentList.Add(f);
            var p = Process.Start(psi);
            return new
            {
                ok = true,
                method = "cli-args",
                exe,
                pid = p?.Id,
                files = normalized,
                existingCount = existing.Count,
                missingCount = missing.Count,
                missing,
                pipeAttempted = pipeResult.pipeName,
                pipeError = pipeResult.error
            };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = ex.Message, exe, files = normalized, pipeAttempted = pipeResult.pipeName, pipeError = pipeResult.error };
        }
    }

    private static async Task<(bool sent, string pipeName, string? error)> TrySendToCrispDockPipeAsync(List<string> files)
    {
        // Best-effort named pipe. We try a few likely names.
        string[] pipeNames = ["CrispDock.Shelf", "CrispDock", "crispsuite-crispdock"];
        foreach (var name in pipeNames)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.Asynchronous);
                var connectTask = client.ConnectAsync(250);
                await connectTask;
                if (!client.IsConnected) continue;
                var payload = JsonSerializer.Serialize(new { type = "add-files", files }, JsonOpts) + "\n";
                var bytes = Encoding.UTF8.GetBytes(payload);
                await client.WriteAsync(bytes, 0, bytes.Length);
                await client.FlushAsync();
                return (true, name, null);
            }
            catch (Exception ex)
            {
                // try next name; remember last error
                if (name == pipeNames[^1]) return (false, name, ex.Message);
            }
        }
        return (false, pipeNames[^1], "no pipe");
    }

    private static async Task<object> ToolCrispRunTriggerAsync(JsonObject args)
    {
        var query = args["query"]?.GetValue<string>() ?? "";
        var exe = Path.Combine(UserProfile, "CrispRun", "CrispRun.exe");
        if (!File.Exists(exe))
        {
            return new { ok = false, error = "CrispRun.exe not found", expectedPath = exe };
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? UserProfile
            };

            // Best-effort: pass query as --query / --run / plain arg depending on app support.
            // We also try named pipe style is not known; safest is to just start with args.
            var usedArgs = new List<string>();
            if (!string.IsNullOrWhiteSpace(query))
            {
                // Common patterns; pass a few-friendly form. Use --query as primary.
                psi.ArgumentList.Add("--query");
                psi.ArgumentList.Add(query);
                usedArgs.Add("--query");
                usedArgs.Add(query);
            }

            var p = Process.Start(psi);
            return new
            {
                ok = true,
                action = string.IsNullOrWhiteSpace(query) ? "opened" : "triggered",
                exe,
                pid = p?.Id,
                query,
                args = usedArgs.ToArray(),
                note = "CrispRun wurde gestartet. Falls CrispRun bereits laeuft und Single-Instance verwendet, haengt die Query-Uebergabe von der CrispRun-CLI-Implementierung ab."
            };
        }
        catch (Exception ex)
        {
            return new { ok = false, error = ex.Message, exe, query };
        }
    }

    // -------------------- JSON-RPC stdio framing --------------------

    private static async Task<string?> ReadMessageAsync(TextReader reader)
    {
        // Supports: (1) LSP-style Content-Length headers + blank line + body
        //           (2) newline-delimited JSON
        string? line;
        int contentLength = -1;

        // Read first non-empty line or header block
        while (true)
        {
            line = await reader.ReadLineAsync();
            if (line is null) return null;
            if (line.Length == 0) continue; // skip empty separator lines

            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                contentLength = ParseContentLength(line);
                // read remaining headers
                while (true)
                {
                    var h = await reader.ReadLineAsync();
                    if (h is null) return null;
                    if (h.Length == 0) break; // end of headers
                    if (h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        contentLength = ParseContentLength(h);
                }
                if (contentLength < 0) return null;
                return await ReadExactAsync(reader, contentLength);
            }

            // Plain JSON line
            return line;
        }
    }

    private static int ParseContentLength(string headerLine)
    {
        var parts = headerLine.Split(':', 2);
        if (parts.Length != 2) return -1;
        return int.TryParse(parts[1].Trim(), out var n) ? n : -1;
    }

    private static async Task<string?> ReadExactAsync(TextReader reader, int length)
    {
        var buffer = new char[length];
        int read = 0;
        while (read < length)
        {
            var n = await reader.ReadAsync(buffer, read, length - read);
            if (n <= 0) break;
            read += n;
        }
        if (read == 0) return null;
        return new string(buffer, 0, read);
    }

    private static void WriteResult(JsonNode id, JsonObject result)
    {
        var msg = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.DeepClone(),
            ["result"] = result
        };
        WriteMessage(msg);
    }

    private static void WriteError(JsonNode id, int code, string message)
    {
        var msg = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        };
        WriteMessage(msg);
    }

    private static readonly object WriteLock = new();

    private static void WriteMessage(JsonObject msg)
    {
        var json = msg.ToJsonString(JsonOpts);
        lock (WriteLock)
        {
            Console.Out.Write(json);
            Console.Out.Write("\n");
            Console.Out.Flush();
        }
    }

    private static void Log(string message)
    {
        try
        {
            Console.Error.WriteLine("[crispsuite-mcp] " + message);
            Console.Error.Flush();
        }
        catch { }
    }
}
