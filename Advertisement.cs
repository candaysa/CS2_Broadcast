using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Commands;
using SwiftlyS2.Shared.Players;
using SwiftlyS2.Shared.Plugins;
using SwiftlyS2.Shared.Misc;

public static class ColorCodes
{
    public const string DEFAULT = "\x01";
    public const string RED = "\x02";
    public const string LIGHTPURPLE = "\x03";
    public const string GREEN = "\x04";
    public const string LIME = "\x05";
    public const string LIGHTGREEN = "\x06";
    public const string LIGHTRED = "\x07";
    public const string GRAY = "\x08";
    public const string LIGHTOLIVE = "\x09";
    public const string OLIVE = "\x0A";
    public const string LIGHTBLUE = "\x0B";
    public const string BLUE = "\x0C";
    public const string PURPLE = "\x0E";
    public const string GRAYBLUE = "\x0F";
}

public class User
{
    public bool HtmlPrint { get; set; }
    public string Message { get; set; } = string.Empty;
    public int PrintTime { get; set; }
}

[PluginMetadata(
    Id = "CS2_Broadcast",
    Version = "2.0.0",
    Name = "CS2 Broadcast",
    Author = "CanDaysa",
    Description = "Server broadcast system"
)]
public sealed class CS2BroadcastPlugin(ISwiftlyCore core) : BasePlugin(core)
{
    public static new ISwiftlyCore Core { get; private set; } = null!;
    internal static bool DebugEnabled { get; private set; }

    private readonly Dictionary<int, User> _users = new();
    private readonly List<CancellationTokenSource> _timerTokens = new();
    private CancellationTokenSource? _welcomeToken;
    private readonly HashSet<int> _welcomedSlots = new();
    private readonly Dictionary<int, DateTime> _welcomePending = new();

    private bool IsDebug => _config?.DebugLog ?? false;

    private void LogDebug(string message)
    {
        if (IsDebug)
            Console.WriteLine(message);
    }

    private BroadcastConfig _config = null!;

    public CS2BroadcastPlugin() : this(null!)
    {
    }

    public override void Load(bool hotReload)
    {
        Console.WriteLine("[CS2_Broadcast] ============= PLUGIN LOADING =============");
        
        Core = base.Core;
        
        Console.WriteLine("[CS2_Broadcast] Loading configuration...");
        LoadConfiguration();
        
        Console.WriteLine("[CS2_Broadcast] Starting timers...");
        StartTimers();

        StartWelcomeWatcher();

        if (hotReload)
        {
            var players = Core.PlayerManager.GetAllPlayers().Where(p => !p.IsFakeClient && p.IsValid);
            foreach (var player in players)
            {
                _users[player.Slot] = new User();
            }
        }

        Console.WriteLine("[CS2_Broadcast] ============= PLUGIN LOADED SUCCESSFULLY =============");
    }

    public override void Unload()
    {
        _welcomeToken?.Cancel();
        _welcomeToken = null;
        foreach (var token in _timerTokens)
        {
            token.Cancel();
        }
        _timerTokens.Clear();
        Console.WriteLine("[CS2_Broadcast] Plugin unloaded");
    }

    private void StartWelcomeWatcher()
    {
        _welcomeToken?.Cancel();
        _welcomeToken = Core.Scheduler.RepeatBySeconds(2, () =>
        {
            try
            {
                if (_config?.WelcomeMessage == null)
                    return;

                var players = Core.PlayerManager.GetAllPlayers()
                    .Where(p => p != null && p.IsValid && !p.IsFakeClient)
                    .ToList();

                // Queue newcomers with a due time to keep delivery on the main thread
                foreach (var p in players)
                {
                    if (_welcomedSlots.Contains(p.Slot))
                        continue;

                    if (_welcomePending.ContainsKey(p.Slot))
                        continue;

                    var delaySeconds = _config.WelcomeMessage.DisplayDelay <= 0 ? 1 : _config.WelcomeMessage.DisplayDelay;
                    _welcomePending[p.Slot] = DateTime.UtcNow.AddSeconds(delaySeconds);
                }

                // Deliver welcomes whose delay has elapsed
                var dueSlots = _welcomePending
                    .Where(kvp => kvp.Value <= DateTime.UtcNow)
                    .Select(kvp => kvp.Key)
                    .ToList();

                foreach (var slot in dueSlots)
                {
                    _welcomePending.Remove(slot);

                    var player = players.FirstOrDefault(p => p.Slot == slot && p.IsValid && !p.IsFakeClient);
                    if (player == null)
                        continue;

                    SendWelcome(player);
                    _welcomedSlots.Add(slot);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CS2_Broadcast] Welcome watcher error: {ex.Message}");
            }
        });
    }

    private void SendWelcome(IPlayer player)
    {
        try
        {
            if (player == null || !player.IsValid || player.IsFakeClient)
                return;

            if (_config?.WelcomeMessage == null)
                return;

            var wm = _config.WelcomeMessage;
            var msg = ReplaceMessageTags(ApplyTag(wm.Message));

            switch (wm.MessageType)
            {
                case MessageDisplayType.Chat:
                    player.SendChat(msg);
                    break;
                case MessageDisplayType.Center:
                case MessageDisplayType.CenterHtml:
                    player.SendCenter(msg);
                    break;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CS2_Broadcast] Failed to send welcome message: {ex.Message}");
        }
    }

    private void ShowAd(BroadcastAd ad)
    {
        var messages = ad.NextMessages;
        
        if (messages == null || messages.Count == 0)
        {
            Console.WriteLine("[CS2_Broadcast] No messages in ad block.");
            return;
        }

        LogDebug($"[CS2_Broadcast] Showing ad with {messages.Count} message types.");

        foreach (var (type, message) in messages)
        {
            if (string.IsNullOrWhiteSpace(message))
                continue;

            var processedMessage = ReplaceMessageTags(ApplyTag(message));
            Console.WriteLine($"[CS2_Broadcast] Sending {type}: {processedMessage}");

            switch (type.ToLower())
            {
                case "chat":
                    SendMessageToAll(processedMessage, MessageDisplayType.Chat);
                    break;
                case "center":
                    SendMessageToAll(processedMessage, MessageDisplayType.Center);
                    break;
                default:
                    Console.WriteLine($"[CS2_Broadcast] Unknown message type: {type}");
                    break;
            }
        }
    }

    private void StartTimers()
    {
        LogDebug($"[CS2_Broadcast] StartTimers called. Ads count: {_config.Ads.Count}");
        
        if (_config.Ads.Count == 0)
        {
            return;
        }

        int currentAdIndex = 0;
        var interval = (int)_config.AdInterval;
        
        LogDebug($"[CS2_Broadcast] Timer starting: interval={interval}s, ads={_config.Ads.Count}");

        var token = Core.Scheduler.RepeatBySeconds(interval, () =>
        {
            LogDebug($"[CS2_Broadcast] Timer fired! Showing ad {currentAdIndex % _config.Ads.Count}");
            if (_config.Ads.Count > 0)
            {
                ShowAd(_config.Ads[currentAdIndex % _config.Ads.Count]);
                currentAdIndex++;
            }
        });

        _timerTokens.Add(token);
        Console.WriteLine("[CS2_Broadcast] Timer registered successfully");
    }

    [Command("broadcast_reload")]
    public void CmdReloadConfig(ICommandContext context)
    {
        LoadConfiguration();

        foreach (var token in _timerTokens)
        {
            token.Cancel();
        }
        _timerTokens.Clear();
        StartTimers();

        context.Reply("[CS2_Broadcast] Configuration reloaded successfully!");
    }

    private void SendMessageToAll(string message, MessageDisplayType type)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            Console.WriteLine("[CS2_Broadcast] SendMessageToAll: Message is empty or null.");
            return;
        }

        var allPlayers = Core.PlayerManager.GetAllPlayers().ToList();
        LogDebug($"[CS2_Broadcast] Total players from GetAllPlayers: {allPlayers.Count}");

        var players = allPlayers
            .Where(p => !p.IsFakeClient && p.IsValid)
            .ToList();

        LogDebug($"[CS2_Broadcast] Active players (after filter): {players.Count}");

        // Send message even if no players (reklam her zaman atılsın)
        foreach (var player in players)
        {
            try
            {
                switch (type)
                {
                    case MessageDisplayType.Chat:
                        LogDebug($"[CS2_Broadcast] Sending CHAT to slot {player.Slot}");
                        player.SendChat(message);
                        break;
                    case MessageDisplayType.Center:
                        LogDebug($"[CS2_Broadcast] Sending CENTER to slot {player.Slot}");
                        player.SendCenter(message);
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CS2_Broadcast] Error sending message to slot {player.Slot}: {ex.Message}");
            }
        }
    }

    private void SetHtmlPrintSettings(IPlayer player, string message)
    {
        if (!_users.ContainsKey(player.Slot))
            _users[player.Slot] = new User();

        var user = _users[player.Slot];
        user.HtmlPrint = true;
        user.PrintTime = 0;
        user.Message = message;
    }

    private string ReplaceMessageTags(string message)
    {
        try
        {
            var playerCount = Core.PlayerManager.GetAllPlayers().Count(p => !p.IsFakeClient && p.IsValid);

            var replacedMessage = message
                .Replace("{TIME}", DateTime.Now.ToString("HH:mm:ss"))
                .Replace("{DATE}", DateTime.Now.ToString("dd.MM.yyyy"))
                .Replace("{SERVERNAME}", "Counter-Strike 2")
                .Replace("{PLAYERS}", playerCount.ToString())
                .Replace("{MAXPLAYERS}", "32")
                // Color codes using Helper.ChatColors
                .Replace("{DEFAULT}", Helper.ChatColors.Default)
                .Replace("{RED}", Helper.ChatColors.Red)
                .Replace("{LIGHTPURPLE}", Helper.ChatColors.Purple)
                .Replace("{GREEN}", Helper.ChatColors.Green)
                .Replace("{LIME}", Helper.ChatColors.Green)
                .Replace("{LIGHTGREEN}", Helper.ChatColors.Green)
                .Replace("{LIGHTRED}", Helper.ChatColors.LightRed)
                .Replace("{GRAY}", Helper.ChatColors.Grey)
                .Replace("{GREY}", Helper.ChatColors.Grey)
                .Replace("{LIGHTOLIVE}", Helper.ChatColors.Gold)
                .Replace("{OLIVE}", Helper.ChatColors.Olive)
                .Replace("{LIGHTBLUE}", Helper.ChatColors.LightBlue)
                .Replace("{BLUE}", Helper.ChatColors.Blue)
                .Replace("{PURPLE}", Helper.ChatColors.Purple)
                .Replace("{GRAYBLUE}", Helper.ChatColors.Blue)
                .Replace("{WHITE}", Helper.ChatColors.White)
                .Replace("{ORANGE}", Helper.ChatColors.Orange)
                .Replace("{YELLOW}", Helper.ChatColors.Yellow)
                .Replace("\n", "\u2029");

            return replacedMessage;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CS2_Broadcast] Error replacing message tags: {ex.Message}");
            return message;
        }
    }

    private string ApplyTag(string message)
    {
        if (!(_config?.EnableTag ?? true))
            return message;

        var tag = _config?.Tag;
        if (string.IsNullOrWhiteSpace(tag))
            return message;

        tag = tag.Trim();
        if (string.IsNullOrEmpty(tag))
            return message;

        var tagColor = _config?.TagColor;
        var colorCode = GetColorCode(tagColor);

        if (!string.IsNullOrEmpty(colorCode))
            return $"{colorCode}{tag}{ColorCodes.DEFAULT} {message}";

        return $"{tag} {message}";
    }

    private string GetColorCode(string? colorName)
    {
        return colorName?.ToUpperInvariant() switch
        {
            "RED" => Helper.ChatColors.Red,
            "LIGHTPURPLE" => Helper.ChatColors.Purple,
            "GREEN" => Helper.ChatColors.Green,
            "LIME" => Helper.ChatColors.Green,
            "LIGHTGREEN" => Helper.ChatColors.Green,
            "LIGHTRED" => Helper.ChatColors.LightRed,
            "GRAY" => Helper.ChatColors.Grey,
            "GREY" => Helper.ChatColors.Grey,
            "LIGHTOLIVE" => Helper.ChatColors.Gold,
            "OLIVE" => Helper.ChatColors.Olive,
            "LIGHTBLUE" => Helper.ChatColors.LightBlue,
            "BLUE" => Helper.ChatColors.Blue,
            "PURPLE" => Helper.ChatColors.Purple,
            "GRAYBLUE" => Helper.ChatColors.Blue,
            "WHITE" => Helper.ChatColors.White,
            "ORANGE" => Helper.ChatColors.Orange,
            "YELLOW" => Helper.ChatColors.Yellow,
            "DEFAULT" => Helper.ChatColors.Default,
            _ => string.Empty
        };
    }

    private void LoadConfiguration()
    {
        const string ConfigFileName = "config.jsonc";
        const string ConfigSection = "CS2_Broadcast";
        const int CurrentConfigVersion = 3;

        try
        {
            var configPath = Core.Configuration.GetConfigPath(ConfigFileName);

            if (!File.Exists(configPath) || new FileInfo(configPath).Length == 0)
            {
                CreateDefaultConfigFile(configPath, overwrite: true);
            }

            Core.Configuration
                .InitializeJsonWithModel<BroadcastConfig>(ConfigFileName, ConfigSection)
                .Configure(cfg => cfg.AddJsonFile(configPath, optional: false, reloadOnChange: false));

            _config = Core.Configuration.Manager.GetSection(ConfigSection).Get<BroadcastConfig>() ?? new();
            DebugEnabled = _config.DebugLog;

            if (string.IsNullOrWhiteSpace(_config.Tag))
                _config.Tag = "[CS_Broadcast]";
            if (string.IsNullOrWhiteSpace(_config.TagColor))
                _config.TagColor = "BLUE";

            // Fallback: populate MessageGroups from raw JSON (ConfigurationBinder ignores JsonConverter)
            PopulateMessageGroupsFromJson(configPath);

            if (_config.PrintToCenterHtml == null) _config.PrintToCenterHtml = true;
            if (_config.HtmlCenterDuration == null) _config.HtmlCenterDuration = 5000;
            if (_config.ShowHtmlWhenDead == null) _config.ShowHtmlWhenDead = false;
            if (_config.AdInterval <= 0) _config.AdInterval = 30;

            // Initialize MessageGroups from Messages1-5 properties
            foreach (var ad in _config.Ads)
            {
                ad.Initialize();
            }

            Console.WriteLine($"[CS2_Broadcast] Config loaded: AdInterval={_config.AdInterval}s, Ads={_config.Ads.Count}, Version={_config.ConfigVersion}");

            bool legacyAds = _config.Ads.Any(ad => ad.MessagesLegacy != null && ad.MessagesLegacy.Count > 0);
            bool missingGroups = _config.Ads.Any(ad => ad.MessageGroups == null || ad.MessageGroups.Count == 0);

            if (_config.ConfigVersion < CurrentConfigVersion || _config.Ads.Count == 0 || legacyAds || missingGroups)
            {
                Console.WriteLine("[CS2_Broadcast] Outdated or empty config detected. Regenerating default config.");
                CreateDefaultConfigFile(configPath, overwrite: true);

                Core.Configuration
                    .InitializeJsonWithModel<BroadcastConfig>(ConfigFileName, ConfigSection)
                    .Configure(cfg => cfg.AddJsonFile(configPath, optional: false, reloadOnChange: false));

                _config = Core.Configuration.Manager.GetSection(ConfigSection).Get<BroadcastConfig>() ?? CreateDefaultConfig();
                DebugEnabled = _config.DebugLog;
                if (string.IsNullOrWhiteSpace(_config.Tag))
                    _config.Tag = "[CS_Broadcast]";
                if (string.IsNullOrWhiteSpace(_config.TagColor))
                    _config.TagColor = "BLUE";
                PopulateMessageGroupsFromJson(configPath);
                
                // Re-initialize after reload
                foreach (var ad in _config.Ads)
                {
                    ad.Initialize();
                }
            }

            Console.WriteLine("[CS2_Broadcast] Configuration loaded successfully");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CS2_Broadcast] Failed to load configuration: {ex.Message}");

            // Overwrite the broken config on disk so next load uses a valid file
            try
            {
                var configPath = Core.Configuration.GetConfigPath(ConfigFileName);
                CreateDefaultConfigFile(configPath, overwrite: true);
                Console.WriteLine($"[CS2_Broadcast] Regenerated default config at {configPath}");
            }
            catch (Exception writeEx)
            {
                Console.WriteLine($"[CS2_Broadcast] Failed to regenerate config file: {writeEx.Message}");
            }

            _config = CreateDefaultConfig();
            DebugEnabled = _config.DebugLog;
            if (string.IsNullOrWhiteSpace(_config.Tag))
                _config.Tag = "[CS_Broadcast]";
            if (string.IsNullOrWhiteSpace(_config.TagColor))
                _config.TagColor = "BLUE";
            PopulateMessageGroupsFromJson(Core.Configuration.GetConfigPath(ConfigFileName));
            foreach (var ad in _config.Ads)
            {
                ad.Initialize();
            }
        }
    }

    /// <summary>
    /// ConfigurationBinder does not use our JsonConverter, so we re-read the JSON document
    /// and manually hydrate MessageGroups from all properties named Messages* (Messages1, Messages2, ...).
    /// This parser skips comments and tolerates trailing commas.
    /// </summary>
    private void PopulateMessageGroupsFromJson(string configPath)
    {
        try
        {
            if (!File.Exists(configPath)) return;

            var json = File.ReadAllText(configPath);
            var options = new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            };

            using var doc = JsonDocument.Parse(json, options);
            if (!doc.RootElement.TryGetProperty("CS2_Broadcast", out var section)) return;
            if (!section.TryGetProperty("Ads", out var adsElement) || adsElement.ValueKind != JsonValueKind.Array) return;

            int index = 0;
            foreach (var adElement in adsElement.EnumerateArray())
            {
                if (index >= _config.Ads.Count) break;
                var ad = _config.Ads[index];
                ad.MessageGroups ??= new(StringComparer.OrdinalIgnoreCase);

                foreach (var prop in adElement.EnumerateObject())
                {
                    if (!prop.Name.StartsWith("Messages", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (prop.Value.ValueKind != JsonValueKind.Object)
                        continue;

                    var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var msgProp in prop.Value.EnumerateObject())
                    {
                        if (msgProp.Value.ValueKind == JsonValueKind.String)
                            dict[msgProp.Name] = msgProp.Value.GetString() ?? string.Empty;
                    }

                    ad.MessageGroups[prop.Name] = dict;
                    LogDebug($"[CS2_Broadcast] (JsonDoc) Loaded {prop.Name} with {dict.Count} items for ad {index}");
                }

                index++;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CS2_Broadcast] Failed to populate MessageGroups from JSON: {ex.Message}");
        }
    }

    private void CreateDefaultConfigFile(string filePath, bool overwrite = false)
    {
        try
        {
            if (File.Exists(filePath) && !overwrite) return;

                        var configContent = @"{
    ""CS2_Broadcast"": {
        ""Tag"": ""[CS_Broadcast]"",
        ""EnableTag"": true,
        ""TagColor"": ""BLUE"",
        ""DebugLog"": false,
        ""ConfigVersion"": 3,
        ""PrintToCenterHtml"": true,
        ""HtmlCenterDuration"": 5000,
        ""ShowHtmlWhenDead"": false,
        ""AdInterval"": 30,
        ""WelcomeMessage"": {
            ""MessageType"": ""Chat"",
            ""Message"": ""Welcome to our server!"",
            ""DisplayDelay"": 2
        },
        ""Ads"": [
            {
                ""Messages1"": {
                    ""Chat"": ""{RED}This plugin{DEFAULT} created by CanDaysa"",
                    ""Center"": ""{BLUE}CS2_Broadcast{DEFAULT} Plugin v2.0.0""
                },
                ""Messages2"": {
                    ""Chat"": ""{GREEN}Players:{DEFAULT} {PLAYERS}/{MAXPLAYERS} | {LIGHTBLUE}Time:{DEFAULT} {TIME}"",
                    ""Center"": ""{LIME}Server Status{DEFAULT}""
                },
                ""Messages3"": {
                    ""Chat"": ""{LIGHTGREEN}Remember to invite{DEFAULT} friends!"",
                    ""Center"": ""{PURPLE}Bring your squad{DEFAULT}""
                },
                ""Messages4"": {
                    ""Chat"": ""{LIGHTRED}Have fun{DEFAULT} and follow {RED}server rules{DEFAULT}!"",
                    ""Center"": ""{LIGHTRED}Follow the Rules{DEFAULT}""
                },
                ""Messages5"": {
                    ""Chat"": ""{GRAY}Report{DEFAULT} issues to {LIGHTPURPLE}admins{DEFAULT}"",
                    ""Center"": ""{OLIVE}Need Help?{DEFAULT}""
                }
            }
        ]
    }
}";
            Directory.CreateDirectory(Path.GetDirectoryName(filePath) ?? "");
            File.WriteAllText(filePath, configContent);
            Console.WriteLine($"[CS2_Broadcast] Created default config file at {filePath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[CS2_Broadcast] Failed to create default config file: {ex.Message}");
        }
    }

    private BroadcastConfig CreateDefaultConfig()
    {
        return new()
        {
            Tag = "[CS_Broadcast]",
            DebugLog = false,
            EnableTag = true,
            TagColor = "BLUE",
            ConfigVersion = 3,
            PrintToCenterHtml = true,
            HtmlCenterDuration = 5000,
            ShowHtmlWhenDead = false,
            WelcomeMessage = new()
            {
                MessageType = MessageDisplayType.Chat,
                Message = "Welcome to our server!",
                DisplayDelay = 2
            },
            AdInterval = 30,
            Ads = new()
            {
                new()
                {
                    MessageGroups = new()
                    {
                        ["Messages1"] = new()
                        {
                            ["Chat"] = "This plugin created by CanDaysa"
                        },
                        ["Messages2"] = new()
                        {
                            ["Chat"] = "Players: {PLAYERS}/{MAXPLAYERS} | Time: {TIME}"
                        },
                        ["Messages3"] = new()
                        {
                            ["Chat"] = "Remember to invite friends!"
                        },
                        ["Messages4"] = new()
                        {
                            ["Chat"] = "Have fun and follow server rules!"
                        },
                        ["Messages5"] = new()
                        {
                            ["Chat"] = "Report issues to admins"
                        }
                    }
                }
            }
        };
    }
}

public class BroadcastConfig
{
    public string? Tag { get; set; }
    public bool DebugLog { get; set; } = false;
    public bool EnableTag { get; set; } = true;
    public string? TagColor { get; set; }
    public int ConfigVersion { get; set; } = 3;
    public bool? PrintToCenterHtml { get; set; }
    public float? HtmlCenterDuration { get; set; }
    public bool? ShowHtmlWhenDead { get; set; }
    public WelcomeMessage? WelcomeMessage { get; set; }
    public float AdInterval { get; set; } = 30;
    public List<BroadcastAd> Ads { get; set; } = new();
}

public enum MessageDisplayType
{
    Chat = 0,
    Center = 1,
    CenterHtml = 2
}

public class WelcomeMessage
{
    public MessageDisplayType MessageType { get; set; }
    public required string Message { get; set; }
    public float DisplayDelay { get; set; } = 2;
}

public class BroadcastAdConverter : System.Text.Json.Serialization.JsonConverter<BroadcastAd>
{
    public override BroadcastAd Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var ad = new BroadcastAd();
        
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("Expected object");
        
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
                break;
            
            if (reader.TokenType != JsonTokenType.PropertyName)
                continue;
            
            string propertyName = reader.GetString() ?? "";
            reader.Read();
            
            if (propertyName.Equals("Messages", StringComparison.OrdinalIgnoreCase) && propertyName == "Messages")
            {
                ad.MessagesLegacy = System.Text.Json.JsonSerializer.Deserialize<List<Dictionary<string, string>>>(ref reader, options);
            }
            else if (propertyName.StartsWith("Messages", StringComparison.OrdinalIgnoreCase))
            {
                var messages = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(ref reader, options);
                if (messages != null)
                {
                    ad.MessageGroups[propertyName] = messages;
                    if (CS2BroadcastPlugin.DebugEnabled)
                        Console.WriteLine($"[CS2_Broadcast] Loaded {propertyName} with {messages.Count} items");
                }
            }
        }
        
        return ad;
    }

    public override void Write(Utf8JsonWriter writer, BroadcastAd value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        
        if (value.MessagesLegacy != null)
        {
            writer.WritePropertyName("Messages");
            System.Text.Json.JsonSerializer.Serialize(writer, value.MessagesLegacy, options);
        }
        
        foreach (var (key, messages) in value.MessageGroups)
        {
            writer.WritePropertyName(key);
            System.Text.Json.JsonSerializer.Serialize(writer, messages, options);
        }
        
        writer.WriteEndObject();
    }
}

[JsonConverter(typeof(BroadcastAdConverter))]
public class BroadcastAd
{
    [JsonPropertyName("Messages")]
    public List<Dictionary<string, string>>? MessagesLegacy { get; set; }
    
    public Dictionary<string, Dictionary<string, string>> MessageGroups { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    private int _currentMessageIndex;
    private List<string>? _orderedKeys;

    public void Initialize()
    {
        // JSON converter already populated MessageGroups - DO NOT CLEAR!
        if (CS2BroadcastPlugin.DebugEnabled)
        {
            Console.WriteLine($"[CS2_Broadcast] BroadcastAd initialized with {MessageGroups.Count} message groups");
            foreach (var key in MessageGroups.Keys)
            {
                Console.WriteLine($"[CS2_Broadcast] - Group: {key} with {MessageGroups[key].Count} messages");
            }
        }
    }

    [JsonIgnore]
    public Dictionary<string, string> NextMessages
    {
        get
        {
            if (MessageGroups.Count == 0 && MessagesLegacy != null && MessagesLegacy.Count > 0)
                return MessagesLegacy[_currentMessageIndex++ % MessagesLegacy.Count];

            if (MessageGroups.Count == 0)
            {
                Console.WriteLine("[CS2_Broadcast] WARNING: MessageGroups is empty!");
                return new();
            }

            _orderedKeys ??= MessageGroups.Keys.OrderBy(k => k).ToList();

            var key = _orderedKeys[_currentMessageIndex++ % _orderedKeys.Count];
            return MessageGroups[key];
        }
    }
}
