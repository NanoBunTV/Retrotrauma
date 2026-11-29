using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Retrotrauma.Common;

namespace Retrotrauma;

/// <summary>
/// Every player-facing option, shown in Barotrauma's own settings menu through the plugin
/// settings service and saved in the plugin's save folder. All of them are local: nothing
/// here is synced in multiplayer, as the console only runs on the player's machine.
/// </summary>
internal static class RetroSettings
{
    public static readonly ISettingsService Service = PluginServiceProvider.GetService<ISettingsService>();

    public static ChoiceSetting Palette = null!;
    public static BooleanSetting ColorCorrection = null!;
    public static FloatSetting HeightFraction = null!;
    public static BooleanSetting SnapToIntegerScale = null!;
    public static BooleanSetting ShowBorder = null!;
    public static FloatSetting BackgroundDim = null!;
    public static BooleanSetting EnableAudio = null!;
    public static FloatSetting Volume = null!;
    public static BooleanSetting BootAnimation = null!;

    public static KeySetting KeyUp = null!;
    public static KeySetting KeyDown = null!;
    public static KeySetting KeyLeft = null!;
    public static KeySetting KeyRight = null!;
    public static KeySetting KeyA = null!;
    public static KeySetting KeyB = null!;
    public static KeySetting KeyStart = null!;
    public static KeySetting KeySelect = null!;
    public static KeySetting KeyReset = null!;
    public static KeySetting KeyClose = null!;

    /// <summary>File name of the last ROM played, so it boots straight away next time. Hidden.</summary>
    public static StringSetting LastRom = null!;

    /// <summary>The folder players put ROMs in, inside Barotrauma's user data.</summary>
    public static string RomFolder
    {
        get
        {
            string folder = System.IO.Path.Combine(Service.SaveFolder, RomLibrary.FolderName);
            try { System.IO.Directory.CreateDirectory(folder); } catch (Exception) { /* reported when listing */ }
            return folder;
        }
    }

    public static void Register()
    {
        Palette = Add(new ChoiceSetting("palette".ToIdentifier(), nameof(DmgPalette.DmgGreen), "Original Game Boy colours",
            new[]
            {
                (nameof(DmgPalette.DmgGreen), "DMG green"),
                (nameof(DmgPalette.PocketGrey), "Pocket grey"),
                (nameof(DmgPalette.Monochrome), "Monochrome"),
                (nameof(DmgPalette.GbcColourise), "Game Boy Color colourise"),
            })
        {
            ToolTip = "How original (non-colour) Game Boy games are coloured. \"Game Boy Color colourise\" uses the " +
                      "colours a Game Boy Color picks for that game. Colour games always use their own colours."
        });

        ColorCorrection = Add(new BooleanSetting("colorcorrection".ToIdentifier(), true, "Game Boy Color screen correction")
        {
            ToolTip = "Softens colours to look like the real Game Boy Color screen. Off shows the raw, more saturated colours."
        });

        HeightFraction = Add(new FloatSetting("heightfraction".ToIdentifier(), 0.85f, "Console size")
        {
            Range = new Vector2(0.3f, 1.0f),
            StepValue = 0.05f,
            UseSlider = true,
            LabelFunc = v => $"{MathF.Round(v * 100)}% of screen height",
            ToolTip = "Height of the Game Boy on screen."
        });

        SnapToIntegerScale = Add(new BooleanSetting("snaptointegerscale".ToIdentifier(), false, "Whole-number pixel scale")
        {
            ToolTip = "Rounds the console down to a whole-number scale: perfectly even pixels, slightly smaller."
        });

        ShowBorder = Add(new BooleanSetting("showborder".ToIdentifier(), true, "Show the Game Boy shell")
        {
            ToolTip = "Off draws just the 160x144 screen."
        });

        BackgroundDim = Add(new FloatSetting("backgrounddim".ToIdentifier(), 0.35f, "Background dimming")
        {
            Range = new Vector2(0f, 1f),
            StepValue = 0.05f,
            UseSlider = true,
            LabelFunc = v => $"{MathF.Round(v * 100)}%",
            ToolTip = "How far the world behind the console is darkened while you play."
        });

        EnableAudio = Add(new BooleanSetting("enableaudio".ToIdentifier(), true, "Game Boy sound"));

        Volume = Add(new FloatSetting("volume".ToIdentifier(), 0.5f, "Game Boy volume")
        {
            Range = new Vector2(0f, 1f),
            StepValue = 0.05f,
            UseSlider = true,
            LabelFunc = v => $"{MathF.Round(v * 100)}%",
            ToolTip = "Also follows Barotrauma's sound effects volume."
        });

        BootAnimation = Add(new BooleanSetting("bootanimation".ToIdentifier(), true, "Boot animation")
        {
            ToolTip = "Show the start-up logo and chime when a cartridge is switched on or reset. Off goes straight to the game."
        });

        KeyUp = Add(new KeySetting("key_up".ToIdentifier(), "Up,W", "D-pad up"));
        KeyDown = Add(new KeySetting("key_down".ToIdentifier(), "Down,S", "D-pad down"));
        KeyLeft = Add(new KeySetting("key_left".ToIdentifier(), "Left,A", "D-pad left"));
        KeyRight = Add(new KeySetting("key_right".ToIdentifier(), "Right,D", "D-pad right"));
        KeyA = Add(new KeySetting("key_a".ToIdentifier(), "Space", "A button"));
        KeyB = Add(new KeySetting("key_b".ToIdentifier(), "LeftControl,LeftShift", "B button"));
        KeyStart = Add(new KeySetting("key_start".ToIdentifier(), "Enter", "Start"));
        KeySelect = Add(new KeySetting("key_select".ToIdentifier(), "RightShift", "Select"));
        KeyReset = Add(new KeySetting("key_reset".ToIdentifier(), "OemCloseBrackets", "Reset (power-cycle)"));
        KeyClose = Add(new KeySetting("key_close".ToIdentifier(), "Escape", "Close the console"));

        LastRom = new StringSetting("lastrom".ToIdentifier(), "", "Last ROM")
        {
            ShowInUI = false,
            SyncMode = SettingSyncMode.NoSync
        };
        Service.RegisterSetting(LastRom);

        try
        {
            Service.Load();
        }
        catch (Exception e)
        {
            Plugin.LogError($"Could not load settings, using defaults: {e.Message}");
        }
    }

    private static T Add<T>(T setting) where T : ISetting
    {
        // SyncMode is left at its default, NoSync: every setting here is the player's own.
        setting.ShowInUI = true;
        Service.RegisterSetting(setting);
        return setting;
    }

    public static DmgPalette CurrentPalette =>
        Enum.TryParse(Palette.Value, out DmgPalette p) ? p : DmgPalette.DmgGreen;

    public static void SaveQuietly()
    {
        try { Service.Save(); }
        catch (Exception e) { Plugin.LogError($"Could not save settings: {e.Message}"); }
    }

    /// <summary>One line describing the layout, shown under the console.</summary>
    public static string ControlsSummary()
    {
        return $"D-pad: {KeyUp.Describe()} / {KeyLeft.Describe()} / {KeyDown.Describe()} / {KeyRight.Describe()}     " +
               $"A: {KeyA.Describe()}   B: {KeyB.Describe()}   Start: {KeyStart.Describe()}   Select: {KeySelect.Describe()}     " +
               $"Reset: {KeyReset.Describe()}   Close: {KeyClose.Describe()}";
    }
}

/// <summary>A setting chosen from a fixed list, shown as a dropdown.</summary>
internal sealed class ChoiceSetting : BaseSetting<string>
{
    public LocalizedString Label { get; set; }
    public LocalizedString? ToolTip { get; set; }
    public IReadOnlyList<(string Value, string Label)> Options { get; }

    public ChoiceSetting(Identifier identifier, string defaultValue, LocalizedString label, IReadOnlyList<(string, string)> options)
        : base(identifier, defaultValue)
    {
        Label = label;
        Options = options;
    }

    public override void Load(XElement element)
    {
        string value = element.GetAttributeString("value", DefaultValue);
        Value = Options.Any(o => o.Value == value) ? value : DefaultValue;
    }

    public override void Save(XElement element) => element.SetAttributeValue("value", Value);

    public override void WriteMessage(IWriteMessage writeMessage) => writeMessage.WriteString(Value);

    public override void ReadMessage(IReadMessage readMessage) => Value = readMessage.ReadString();

    public override void CreateUI()
    {
        MainUI = new GUIFrame(new RectTransform(new Vector2(1.0f, 0.12f), null), style: null);
        var vertical = new GUILayoutGroup(new RectTransform(Vector2.One, MainUI.RectTransform), isHorizontal: false);
        new GUITextBlock(new RectTransform(new Vector2(1.0f, 0.4f), vertical.RectTransform), Label);

        var dropdown = new GUIDropDown(new RectTransform(new Vector2(1.0f, 0.6f), vertical.RectTransform),
            elementCount: Options.Count);
        foreach (var option in Options) dropdown.AddItem(option.Label, option.Value);
        dropdown.SelectItem(PendingValue);
        if (ToolTip != null) dropdown.ToolTip = ToolTip;

        dropdown.OnSelected = (component, data) =>
        {
            if (data is string value) PendingValue = value;
            return true;
        };
        dropdown.OnAddedToGUIUpdateList = component =>
        {
            component.Enabled = CanClientEdit;
            if (!Equals(dropdown.SelectedData, PendingValue)) dropdown.SelectItem(PendingValue);
        };
    }
}

/// <summary>
/// One Game Boy button bound to one or more keys, written as comma-separated key names
/// (for example "Up,W"). Shown as a text box; anything that does not parse falls back to
/// the default, so a typo can never leave a button unpressable.
/// </summary>
internal sealed class KeySetting : StringSetting
{
    private string _parsedFrom = "\0";
    private Keys[] _keys = Array.Empty<Keys>();

    public KeySetting(Identifier identifier, string defaultValue, LocalizedString label) : base(identifier, defaultValue, label)
    {
        MaxSize = 64;
        ToolTip = $"Comma-separated key names, for example \"{defaultValue}\". Default: {defaultValue}. " +
                  "Names are MonoGame's (Up, W, Space, LeftControl, Enter, RightShift, OemCloseBrackets...).";
    }

    public Keys[] Keys
    {
        get
        {
            if (_parsedFrom != Value)
            {
                _parsedFrom = Value;
                _keys = Parse(Value);
                if (_keys.Length == 0) _keys = Parse(DefaultValue);
            }
            return _keys;
        }
    }

    public bool IsDown(KeyboardState state)
    {
        foreach (Keys key in Keys)
        {
            if (state.IsKeyDown(key)) return true;
        }
        return false;
    }

    public string Describe() => string.Join("/", Keys.Select(DescribeKey));

    private static Keys[] Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<Keys>();
        var result = new List<Keys>();
        foreach (string part in text.Split(','))
        {
            string name = part.Trim();
            if (name.Length == 0) continue;
            if (Enum.TryParse(name, ignoreCase: true, out Keys key) && key != Microsoft.Xna.Framework.Input.Keys.None) result.Add(key);
        }
        return result.ToArray();
    }

    private static string DescribeKey(Keys key)
    {
        switch (key)
        {
            case Microsoft.Xna.Framework.Input.Keys.LeftControl: return "L-Ctrl";
            case Microsoft.Xna.Framework.Input.Keys.RightControl: return "R-Ctrl";
            case Microsoft.Xna.Framework.Input.Keys.LeftShift: return "L-Shift";
            case Microsoft.Xna.Framework.Input.Keys.RightShift: return "R-Shift";
            case Microsoft.Xna.Framework.Input.Keys.LeftAlt: return "L-Alt";
            case Microsoft.Xna.Framework.Input.Keys.RightAlt: return "R-Alt";
            case Microsoft.Xna.Framework.Input.Keys.Escape: return "Esc";
            case Microsoft.Xna.Framework.Input.Keys.OemCloseBrackets: return "]";
            case Microsoft.Xna.Framework.Input.Keys.OemOpenBrackets: return "[";
            case Microsoft.Xna.Framework.Input.Keys.OemPipe: return "\\";
            case Microsoft.Xna.Framework.Input.Keys.OemTilde: return "~";
            default: return key.ToString();
        }
    }
}
