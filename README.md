# CS2_Broadcast

A feature-rich broadcast and welcome message system plugin for Counter-Strike 2 servers running on SwiftlyS2.

## 👤 Author
**CanDaysa**

## 📋 Features

### 🎯 Core Features
- **Automated Broadcast System**: Cycle through multiple advertisement messages at configurable intervals
- **Welcome Messages**: Greet new players with customizable messages and delays
- **Tag System**: Add colored prefixes to all messages with customizable colors
- **Multiple Message Groups**: Support for multiple message groups per ad (Messages1, Messages2, etc.)
- **Flexible Message Types**: 
  - Chat messages
  - Center screen messages
- **Color Support**: Full support for CS2 chat colors using Helper.ChatColors
- **Debug Mode**: Optional debug logging to control console output verbosity

### 🎨 Customization
- **Configurable Tags**: Enable/disable tags and customize tag text and color
- **Dynamic Placeholders**:
  - `{TIME}` - Current server time (HH:mm:ss)
  - `{DATE}` - Current date (dd.MM.yyyy)
  - `{PLAYERS}` - Current player count
  - `{MAXPLAYERS}` - Maximum players
  - `{SERVERNAME}` - Server name
- **Color Tags**: Support for all CS2 color codes:
  - `{DEFAULT}`, `{RED}`, `{BLUE}`, `{GREEN}`, `{YELLOW}`, `{ORANGE}`
  - `{PURPLE}`, `{LIGHTBLUE}`, `{LIME}`, `{LIGHTGREEN}`, `{LIGHTRED}`
  - `{GRAY}`, `{GREY}`, `{OLIVE}`, `{LIGHTOLIVE}`, `{GRAYBLUE}`
  - `{WHITE}`, `{LIGHTPURPLE}`

### ⚙️ Configuration Options
- **AdInterval**: Time between broadcasts (default: 30 seconds)
- **Tag**: Custom tag text (default: [CS_Broadcast])
- **EnableTag**: Toggle tag display on/off
- **TagColor**: Customize tag color (default: BLUE)
- **DebugLog**: Enable/disable verbose debug logging
- **WelcomeMessage**: Configure welcome message type, content, and delay
- **ConfigVersion**: Automatic config migration support

## 📦 Installation

1. Download the latest release from the `Release` folder
2. Copy `CS2_Broadcast.dll` and `CS2_Broadcast.deps.json` to your SwiftlyS2 plugins folder
3. Copy `config.jsonc` to your SwiftlyS2 configuration folder
4. Restart your server or reload plugins

## 🔧 Configuration

The plugin uses a `config.jsonc` file for all settings. The configuration file is automatically created on first load with default values.

### Configuration File Location
`csgo/addons/swiftly/configs/plugins/CS2_Broadcast/config.jsonc`

### Example Configuration

```jsonc
{
  "CS2_Broadcast": {
    "Tag": "[CS_Broadcast]",
    "EnableTag": true,
    "TagColor": "BLUE",
    "DebugLog": false,
    "ConfigVersion": 3,
    "PrintToCenterHtml": true,
    "HtmlCenterDuration": 5000,
    "ShowHtmlWhenDead": false,
    "AdInterval": 30,
    "WelcomeMessage": {
      "MessageType": "Chat",
      "Message": "Welcome to our server!",
      "DisplayDelay": 2
    },
    "Ads": [
      {
        "Messages1": {
          "Chat": "{RED}This plugin{DEFAULT} created by CanDaysa"
        },
        "Messages2": {
          "Chat": "{GREEN}Players:{DEFAULT} {PLAYERS}/{MAXPLAYERS} | {LIGHTBLUE}Time:{DEFAULT} {TIME}"
        },
        "Messages3": {
          "Chat": "{LIGHTGREEN}Remember to invite{DEFAULT} friends!"
        },
        "Messages4": {
          "Chat": "{LIGHTRED}Have fun{DEFAULT} and follow {RED}server rules{DEFAULT}!"
        },
        "Messages5": {
          "Chat": "{GRAY}Report{DEFAULT} issues to {LIGHTPURPLE}admins{DEFAULT}"
        }
      }
    ]
  }
}
```

Build command:
```bash
dotnet build Advertisement.csproj
```

## 📝 License

This project is open source. Feel free to use and modify.

## 🐛 Bug Reports & Feature Requests

If you encounter any issues or have feature requests, please report them through appropriate channels.

## 🙏 Credits

- Plugin created by **CanDaysa**
- Built for SwiftlyS2 CS2 server framework
- Utilizes Helper.ChatColors for color support

---

**Note**: This plugin requires SwiftlyS2 to be installed on your Counter-Strike 2 server.
